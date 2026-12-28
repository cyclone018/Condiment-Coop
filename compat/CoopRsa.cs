// Friend codes (Core/FriendIdentity.cs) use RSACryptoServiceProvider and SHA256. On the Quest .NET's crypto goes to
// Android's native crypto library, which our Mono host can't bind. These are the same algorithms in managed code:
// RSA (2048-bit, e = 65537, PKCS#1 v1.5 signatures with SHA-256) and SHA-256, so signatures match the PC's exactly.
// Randomness comes from /dev/urandom.
using System;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

public sealed class CoopRsa : IDisposable
{
    BigInteger n, e = 65537, d, p, q, dp, dq, qi;
    bool hasPrivate;
    readonly int bits;
    public bool PersistKeyInCsp { get; set; }

    public CoopRsa() : this(2048) { }
    public CoopRsa(int bits) { this.bits = bits; }

    int Size => (int)((n.GetBitLength() + 7) / 8);

    void Ensure() { if (n.IsZero) Generate(); }

    void Generate()
    {
        while (true)
        {
            p = Prime(bits / 2); q = Prime(bits - bits / 2);
            if (p == q) continue;
            if (p < q) (p, q) = (q, p);
            n = p * q;
            if (n.GetBitLength() != bits) continue;
            var phi = (p - 1) * (q - 1);
            if (BigInteger.GreatestCommonDivisor(e, phi) != 1) continue;
            d = Inverse(e, phi);
            dp = d % (p - 1); dq = d % (q - 1); qi = Inverse(q, p);
            hasPrivate = true;
            return;
        }
    }

    public RSAParameters ExportParameters(bool includePrivate)
    {
        Ensure();
        int size = Size, half = (size + 1) / 2;
        var r = new RSAParameters { Modulus = Bytes(n, size), Exponent = Bytes(e, 0) };
        if (includePrivate)
        {
            if (!hasPrivate) throw new CryptographicException("No private key.");
            r.D = Bytes(d, size); r.P = Bytes(p, half); r.Q = Bytes(q, half);
            r.DP = Bytes(dp, half); r.DQ = Bytes(dq, half); r.InverseQ = Bytes(qi, half);
        }
        return r;
    }

    public void ImportParameters(RSAParameters k)
    {
        n = Num(k.Modulus); e = Num(k.Exponent);
        hasPrivate = k.D != null;
        if (hasPrivate) { d = Num(k.D); p = Num(k.P); q = Num(k.Q); dp = Num(k.DP); dq = Num(k.DQ); qi = Num(k.InverseQ); }
    }

    public string ToXmlString(bool includePrivate)
    {
        var k = ExportParameters(includePrivate);
        var sb = new StringBuilder("<RSAKeyValue>");
        void Add(string tag, byte[] v) { if (v != null) sb.Append('<').Append(tag).Append('>').Append(Convert.ToBase64String(v)).Append("</").Append(tag).Append('>'); }
        Add("Modulus", k.Modulus); Add("Exponent", k.Exponent);
        if (includePrivate) { Add("P", k.P); Add("Q", k.Q); Add("DP", k.DP); Add("DQ", k.DQ); Add("InverseQ", k.InverseQ); Add("D", k.D); }
        return sb.Append("</RSAKeyValue>").ToString();
    }

    public void FromXmlString(string xml)
    {
        byte[] Get(string tag)
        {
            int a = xml.IndexOf("<" + tag + ">", StringComparison.Ordinal);
            if (a < 0) return null;
            a += tag.Length + 2;
            int b = xml.IndexOf("</" + tag + ">", a, StringComparison.Ordinal);
            return b < 0 ? null : Convert.FromBase64String(xml.Substring(a, b - a).Trim());
        }
        var k = new RSAParameters { Modulus = Get("Modulus"), Exponent = Get("Exponent"), P = Get("P"), Q = Get("Q"), DP = Get("DP"), DQ = Get("DQ"), InverseQ = Get("InverseQ"), D = Get("D") };
        if (k.Modulus == null || k.Exponent == null) throw new CryptographicException("Not an RSA key.");
        if (k.D == null) { k.P = k.Q = k.DP = k.DQ = k.InverseQ = null; }
        ImportParameters(k);
    }

    // DigestInfo prefix for SHA-256 (RFC 8017, 9.2)
    static readonly byte[] Sha256Info = { 0x30, 0x31, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20 };

    byte[] Encoded(byte[] data, string hash)
    {
        if (!string.Equals(hash, "SHA256", StringComparison.OrdinalIgnoreCase)) throw new CryptographicException("Only SHA256.");
        var h = CoopSha256.Hash(data);
        int k = Size, t = Sha256Info.Length + h.Length;
        if (k < t + 11) throw new CryptographicException("Key too short.");
        var em = new byte[k];
        em[1] = 1;
        for (int i = 2; i < k - t - 1; i++) em[i] = 0xff;
        Buffer.BlockCopy(Sha256Info, 0, em, k - t, Sha256Info.Length);
        Buffer.BlockCopy(h, 0, em, k - h.Length, h.Length);
        return em;
    }

    public byte[] SignData(byte[] data, object hash)
    {
        Ensure();
        if (!hasPrivate) throw new CryptographicException("No private key.");
        var m = Num(Encoded(data, hash?.ToString()));
        // CRT
        var m1 = BigInteger.ModPow(m % p, dp, p);
        var m2 = BigInteger.ModPow(m % q, dq, q);
        var h = (qi * ((m1 - m2) % p + p)) % p;
        var s = m2 + h * q;
        if (BigInteger.ModPow(s, e, n) != m) throw new CryptographicException("Signature check failed.");
        return Bytes(s, Size);
    }

    public bool VerifyData(byte[] data, object hash, byte[] signature)
    {
        if (n.IsZero || signature == null || signature.Length != Size) return false;
        var s = Num(signature);
        if (s >= n) return false;
        var em = Bytes(BigInteger.ModPow(s, e, n), Size);
        byte[] want;
        try { want = Encoded(data, hash?.ToString()); } catch { return false; }
        int diff = 0;
        for (int i = 0; i < em.Length; i++) diff |= em[i] ^ want[i];
        return diff == 0;
    }

    public void Dispose() { d = p = q = dp = dq = qi = BigInteger.Zero; hasPrivate = false; }

    static BigInteger Num(byte[] b) => new BigInteger(b, isUnsigned: true, isBigEndian: true);
    static byte[] Bytes(BigInteger v, int size)
    {
        var raw = v.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (size <= 0 || raw.Length == size) return raw;
        if (raw.Length > size) throw new CryptographicException("Number too large.");
        var r = new byte[size];
        Buffer.BlockCopy(raw, 0, r, size - raw.Length, raw.Length);
        return r;
    }

    static BigInteger Inverse(BigInteger a, BigInteger m)
    {
        BigInteger t = 0, nt = 1, r = m, nr = a % m;
        while (!nr.IsZero) { var qq = r / nr; (t, nt) = (nt, t - qq * nt); (r, nr) = (nr, r - qq * nr); }
        if (r != 1) throw new CryptographicException("Not invertible.");
        return t < 0 ? t + m : t;
    }

    internal static byte[] RandomBytes(int count)
    {
        var b = new byte[count];
        using var f = File.OpenRead("/dev/urandom");
        int got = 0;
        while (got < count) { int r = f.Read(b, got, count - got); if (r <= 0) throw new IOException("urandom"); got += r; }
        return b;
    }

    static readonly int[] small = { 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47, 53, 59, 61, 67, 71, 73, 79, 83, 89, 97 };

    static BigInteger Prime(int bits)
    {
        while (true)
        {
            var b = RandomBytes((bits + 7) / 8);
            int extra = b.Length * 8 - bits;
            b[0] &= (byte)(0xff >> extra);
            b[0] |= (byte)(0xc0 >> extra); // top two bits: the product has the full length
            b[^1] |= 1;
            var c = Num(b);
            bool divisible = false;
            foreach (var s in small) if (c % s == 0) { divisible = true; break; }
            if (!divisible && Probable(c, 40)) return c;
        }
    }

    static bool Probable(BigInteger c, int rounds)
    {
        var dd = c - 1; int r = 0;
        while (dd.IsEven) { dd >>= 1; r++; }
        int len = (int)((c.GetBitLength() + 7) / 8);
        for (int i = 0; i < rounds; i++)
        {
            BigInteger a;
            do { a = Num(RandomBytes(len)) % c; } while (a < 2 || a > c - 2);
            var x = BigInteger.ModPow(a, dd, c);
            if (x == 1 || x == c - 1) continue;
            bool composite = true;
            for (int j = 1; j < r; j++)
            {
                x = BigInteger.ModPow(x, 2, c);
                if (x == c - 1) { composite = false; break; }
            }
            if (composite) return false;
        }
        return true;
    }
}

/// SHA-256 (FIPS 180-4) in managed code, shaped like the parts of SHA256 the mod uses.
public sealed class CoopSha256 : IDisposable
{
    public static CoopSha256 Create() => new();
    public byte[] ComputeHash(byte[] data) => Hash(data);
    public byte[] ComputeHash(Stream stream) { var all = new MemoryStream(); stream.CopyTo(all); return Hash(all.ToArray()); }
    public byte[] ComputeHash(byte[] data, int offset, int count) { var part = new byte[count]; Buffer.BlockCopy(data, offset, part, 0, count); return Hash(part); }
    public void Dispose() { }

    static readonly uint[] K = {
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3,
        0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13,
        0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208,
        0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2 };

    static uint R(uint x, int n) => (x >> n) | (x << (32 - n));

    public static byte[] Hash(byte[] data)
    {
        uint[] h = { 0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19 };
        long len = data.LongLength;
        long total = ((len + 9 + 63) / 64) * 64;
        var msg = new byte[total];
        Buffer.BlockCopy(data, 0, msg, 0, data.Length);
        msg[len] = 0x80;
        ulong bitLen = (ulong)len * 8;
        for (int i = 0; i < 8; i++) msg[total - 1 - i] = (byte)(bitLen >> (8 * i));
        var w = new uint[64];
        for (long off = 0; off < total; off += 64)
        {
            for (int i = 0; i < 16; i++)
                w[i] = (uint)(msg[off + 4 * i] << 24 | msg[off + 4 * i + 1] << 16 | msg[off + 4 * i + 2] << 8 | msg[off + 4 * i + 3]);
            for (int i = 16; i < 64; i++)
            {
                uint s0 = R(w[i - 15], 7) ^ R(w[i - 15], 18) ^ (w[i - 15] >> 3);
                uint s1 = R(w[i - 2], 17) ^ R(w[i - 2], 19) ^ (w[i - 2] >> 10);
                w[i] = w[i - 16] + s0 + w[i - 7] + s1;
            }
            uint a = h[0], b = h[1], c = h[2], d = h[3], e = h[4], f = h[5], g = h[6], hh = h[7];
            for (int i = 0; i < 64; i++)
            {
                uint S1 = R(e, 6) ^ R(e, 11) ^ R(e, 25);
                uint ch = (e & f) ^ (~e & g);
                uint t1 = hh + S1 + ch + K[i] + w[i];
                uint S0 = R(a, 2) ^ R(a, 13) ^ R(a, 22);
                uint maj = (a & b) ^ (a & c) ^ (b & c);
                uint t2 = S0 + maj;
                hh = g; g = f; f = e; e = d + t1; d = c; c = b; b = a; a = t1 + t2;
            }
            h[0] += a; h[1] += b; h[2] += c; h[3] += d; h[4] += e; h[5] += f; h[6] += g; h[7] += hh;
        }
        var r = new byte[32];
        for (int i = 0; i < 8; i++) { r[4 * i] = (byte)(h[i] >> 24); r[4 * i + 1] = (byte)(h[i] >> 16); r[4 * i + 2] = (byte)(h[i] >> 8); r[4 * i + 3] = (byte)h[i]; }
        return r;
    }
}

/// HMAC-SHA256 (RFC 2104) in managed code: the parts of HMACSHA256 the mod uses.
public sealed class CoopHmacSha256 : IDisposable
{
    readonly byte[] inner = new byte[64], outer = new byte[64];
    readonly MemoryStream pending = new();
    public byte[] Hash { get; private set; }

    public CoopHmacSha256(byte[] key)
    {
        if (key.Length > 64) key = CoopSha256.Hash(key);
        for (int i = 0; i < 64; i++)
        {
            byte k = i < key.Length ? key[i] : (byte)0;
            inner[i] = (byte)(k ^ 0x36); outer[i] = (byte)(k ^ 0x5c);
        }
    }

    byte[] Finish(byte[] data, int offset, int count)
    {
        var first = new byte[64 + count];
        Buffer.BlockCopy(inner, 0, first, 0, 64);
        Buffer.BlockCopy(data, offset, first, 64, count);
        var mid = CoopSha256.Hash(first);
        var second = new byte[64 + 32];
        Buffer.BlockCopy(outer, 0, second, 0, 64);
        Buffer.BlockCopy(mid, 0, second, 64, 32);
        return Hash = CoopSha256.Hash(second);
    }

    public byte[] ComputeHash(byte[] data) => Finish(data, 0, data.Length);
    public byte[] ComputeHash(byte[] data, int offset, int count) => Finish(data, offset, count);

    public int TransformBlock(byte[] input, int offset, int count, byte[] output, int outputOffset)
    {
        pending.Write(input, offset, count);
        if (output != null && !ReferenceEquals(output, input) || output != null && outputOffset != offset) Buffer.BlockCopy(input, offset, output, outputOffset, count);
        return count;
    }

    public byte[] TransformFinalBlock(byte[] input, int offset, int count)
    {
        pending.Write(input, offset, count);
        var all = pending.ToArray();
        pending.SetLength(0);
        Finish(all, 0, all.Length);
        var copy = new byte[count];
        Buffer.BlockCopy(input, offset, copy, 0, count);
        return copy;
    }

    public void Dispose() => pending.Dispose();
}

/// RandomNumberGenerator's GetBytes from /dev/urandom.
public sealed class CoopRandom : IDisposable
{
    public static CoopRandom Create() => new();
    public void GetBytes(byte[] data) { var b = CoopRsa.RandomBytes(data.Length); Buffer.BlockCopy(b, 0, data, 0, b.Length); }
    public void Dispose() { }
}

/// AES (FIPS-197) encryption in managed code: what the mod uses of Aes (ECB, no padding, CreateEncryptor().TransformBlock),
/// on which SecureLink builds AES-CTR.
public sealed class CoopAes : IDisposable
{
    public static CoopAes Create() => new();
    public CipherMode Mode { get; set; } = CipherMode.CBC;
    public PaddingMode Padding { get; set; } = PaddingMode.PKCS7;
    byte[] key;
    public byte[] Key
    {
        get => (byte[])key?.Clone();
        set
        {
            if (value == null || value.Length is not (16 or 24 or 32)) throw new CryptographicException("AES keys are 16, 24 or 32 bytes.");
            key = (byte[])value.Clone();
        }
    }
    public int KeySize { get => key == null ? 256 : key.Length * 8; set => key ??= CoopRsa.RandomBytes(value / 8); }
    public CoopAesTransform CreateEncryptor()
    {
        if (Mode != CipherMode.ECB || Padding != PaddingMode.None) throw new CryptographicException("Only AES-ECB without padding on the Quest.");
        key ??= CoopRsa.RandomBytes(32);
        return new CoopAesTransform(key);
    }
    public void Dispose() { if (key != null) Array.Clear(key, 0, key.Length); }
}

public sealed class CoopAesTransform : IDisposable
{
    static readonly byte[] S = new byte[256];
    static readonly uint[] T0 = new uint[256], T1 = new uint[256], T2 = new uint[256], T3 = new uint[256];
    readonly uint[] rk;
    readonly int rounds;

    static CoopAesTransform()
    {
        // S-box from the multiplicative inverse in GF(2^8) and the affine map
        byte p = 1, q = 1;
        do
        {
            p = (byte)(p ^ (p << 1) ^ ((p & 0x80) != 0 ? 0x1B : 0));
            q ^= (byte)(q << 1); q ^= (byte)(q << 2); q ^= (byte)(q << 4);
            if ((q & 0x80) != 0) q ^= 0x09;
            byte x = (byte)(q ^ Rot(q, 1) ^ Rot(q, 2) ^ Rot(q, 3) ^ Rot(q, 4));
            S[p] = (byte)(x ^ 0x63);
        } while (p != 1);
        S[0] = 0x63;
        for (int i = 0; i < 256; i++)
        {
            uint s = S[i], s2 = Mul2(S[i]), s3 = s2 ^ s;
            T0[i] = s2 << 24 | s << 16 | s << 8 | s3;
            T1[i] = s3 << 24 | s2 << 16 | s << 8 | s;
            T2[i] = s << 24 | s3 << 16 | s2 << 8 | s;
            T3[i] = s << 24 | s << 16 | s3 << 8 | s2;
        }
    }
    static byte Rot(byte b, int n) => (byte)(b << n | b >> (8 - n));
    static uint Mul2(byte b) => (uint)((b << 1) ^ ((b & 0x80) != 0 ? 0x1B : 0)) & 0xff;
    static uint SubWord(uint w) => (uint)(S[w >> 24] << 24 | S[(w >> 16) & 0xff] << 16 | S[(w >> 8) & 0xff] << 8 | S[w & 0xff]);

    internal CoopAesTransform(byte[] key)
    {
        int nk = key.Length / 4;
        rounds = nk + 6;
        rk = new uint[4 * (rounds + 1)];
        for (int i = 0; i < nk; i++) rk[i] = (uint)(key[4 * i] << 24 | key[4 * i + 1] << 16 | key[4 * i + 2] << 8 | key[4 * i + 3]);
        uint rcon = 1;
        for (int i = nk; i < rk.Length; i++)
        {
            uint t = rk[i - 1];
            if (i % nk == 0) { t = SubWord(t << 8 | t >> 24) ^ (rcon << 24); rcon = Mul2((byte)rcon); }
            else if (nk > 6 && i % nk == 4) t = SubWord(t);
            rk[i] = rk[i - nk] ^ t;
        }
    }

    void Block(byte[] input, int i0, byte[] output, int o0)
    {
        uint s0 = (uint)(input[i0] << 24 | input[i0 + 1] << 16 | input[i0 + 2] << 8 | input[i0 + 3]) ^ rk[0];
        uint s1 = (uint)(input[i0 + 4] << 24 | input[i0 + 5] << 16 | input[i0 + 6] << 8 | input[i0 + 7]) ^ rk[1];
        uint s2 = (uint)(input[i0 + 8] << 24 | input[i0 + 9] << 16 | input[i0 + 10] << 8 | input[i0 + 11]) ^ rk[2];
        uint s3 = (uint)(input[i0 + 12] << 24 | input[i0 + 13] << 16 | input[i0 + 14] << 8 | input[i0 + 15]) ^ rk[3];
        int k = 4;
        for (int r = 1; r < rounds; r++, k += 4)
        {
            uint t0 = T0[s0 >> 24] ^ T1[(s1 >> 16) & 0xff] ^ T2[(s2 >> 8) & 0xff] ^ T3[s3 & 0xff] ^ rk[k];
            uint t1 = T0[s1 >> 24] ^ T1[(s2 >> 16) & 0xff] ^ T2[(s3 >> 8) & 0xff] ^ T3[s0 & 0xff] ^ rk[k + 1];
            uint t2 = T0[s2 >> 24] ^ T1[(s3 >> 16) & 0xff] ^ T2[(s0 >> 8) & 0xff] ^ T3[s1 & 0xff] ^ rk[k + 2];
            uint t3 = T0[s3 >> 24] ^ T1[(s0 >> 16) & 0xff] ^ T2[(s1 >> 8) & 0xff] ^ T3[s2 & 0xff] ^ rk[k + 3];
            s0 = t0; s1 = t1; s2 = t2; s3 = t3;
        }
        uint Last(uint a, uint b, uint c, uint d, uint key) =>
            (uint)(S[a >> 24] << 24 | S[(b >> 16) & 0xff] << 16 | S[(c >> 8) & 0xff] << 8 | S[d & 0xff]) ^ key;
        uint o_0 = Last(s0, s1, s2, s3, rk[k]), o_1 = Last(s1, s2, s3, s0, rk[k + 1]), o_2 = Last(s2, s3, s0, s1, rk[k + 2]), o_3 = Last(s3, s0, s1, s2, rk[k + 3]);
        void Put(uint v, int at) { output[at] = (byte)(v >> 24); output[at + 1] = (byte)(v >> 16); output[at + 2] = (byte)(v >> 8); output[at + 3] = (byte)v; }
        Put(o_0, o0); Put(o_1, o0 + 4); Put(o_2, o0 + 8); Put(o_3, o0 + 12);
    }

    public int InputBlockSize => 16;
    public int OutputBlockSize => 16;
    public int TransformBlock(byte[] input, int offset, int count, byte[] output, int outputOffset)
    {
        if (count % 16 != 0) throw new CryptographicException("AES-ECB takes whole 16-byte blocks.");
        for (int i = 0; i < count; i += 16) Block(input, offset + i, output, outputOffset + i);
        return count;
    }
    public byte[] TransformFinalBlock(byte[] input, int offset, int count)
    {
        var r = new byte[count];
        TransformBlock(input, offset, count, r, 0);
        return r;
    }
    public void Dispose() => Array.Clear(rk, 0, rk.Length);
}
