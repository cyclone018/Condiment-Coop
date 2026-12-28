// Unity's vector math in plain C#. In the wrappers every Vector3 operator, Mathf call and Quaternion product is a call
// into the game through il2cpp_runtime_invoke: a few microseconds each, so code that walks a mesh took seconds a frame.
// The converter (Passes/UnityMath.cs) sends a call here when this class has a method named <Type>_<member> with the
// same parameter types (an instance's own value first); everything else still goes to the game.
// The formulas follow Unity's own (UnityCsReference); the cases that differ go back to the game.
using System;
using UnityEngine;

public static class CoopMath
{
    const float kEpsilon = 0.00001f, kEpsilonNormalSqrt = 1e-15f, QuatEpsilon = 0.000001f, Rad2Deg = 57.29578f, Deg2Rad = 0.017453292f;
    const float FloatEpsilon = 1.17549435E-38f;

    static Vector2 V2(float x, float y) { Vector2 r = default; r.x = x; r.y = y; return r; }
    static Vector3 V3(float x, float y, float z) { Vector3 r = default; r.x = x; r.y = y; r.z = z; return r; }
    static Vector4 V4(float x, float y, float z, float w) { Vector4 r = default; r.x = x; r.y = y; r.z = z; r.w = w; return r; }
    static Quaternion Q(float x, float y, float z, float w) { Quaternion r = default; r.x = x; r.y = y; r.z = z; r.w = w; return r; }

    // ---- Mathf ----
    public static float Mathf_Sin(float f) => MathF.Sin(f);
    public static float Mathf_Cos(float f) => MathF.Cos(f);
    public static float Mathf_Tan(float f) => MathF.Tan(f);
    public static float Mathf_Asin(float f) => MathF.Asin(f);
    public static float Mathf_Acos(float f) => MathF.Acos(f);
    public static float Mathf_Atan(float f) => MathF.Atan(f);
    public static float Mathf_Atan2(float y, float x) => MathF.Atan2(y, x);
    public static float Mathf_Sqrt(float f) => MathF.Sqrt(f);
    public static float Mathf_Abs(float f) => Math.Abs(f);
    public static int Mathf_Abs(int v) => Math.Abs(v);
    public static float Mathf_Min(float a, float b) => a < b ? a : b;
    public static int Mathf_Min(int a, int b) => a < b ? a : b;
    public static float Mathf_Max(float a, float b) => a > b ? a : b;
    public static int Mathf_Max(int a, int b) => a > b ? a : b;
    public static float Mathf_Pow(float f, float p) => MathF.Pow(f, p);
    public static float Mathf_Exp(float p) => MathF.Exp(p);
    public static float Mathf_Log(float f) => MathF.Log(f);
    public static float Mathf_Log(float f, float p) => MathF.Log(f, p);
    public static float Mathf_Log10(float f) => MathF.Log10(f);
    public static float Mathf_Ceil(float f) => MathF.Ceiling(f);
    public static float Mathf_Floor(float f) => MathF.Floor(f);
    public static float Mathf_Round(float f) => MathF.Round(f);
    public static int Mathf_CeilToInt(float f) => (int)Math.Ceiling(f);
    public static int Mathf_FloorToInt(float f) => (int)Math.Floor(f);
    public static int Mathf_RoundToInt(float f) => (int)Math.Round(f);
    public static float Mathf_Sign(float f) => f >= 0f ? 1f : -1f;
    public static float Mathf_Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
    public static int Mathf_Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
    public static float Mathf_Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
    public static float Mathf_Lerp(float a, float b, float t) => a + (b - a) * Mathf_Clamp01(t);
    public static float Mathf_LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
    public static float Mathf_InverseLerp(float a, float b, float value) => a != b ? Mathf_Clamp01((value - a) / (b - a)) : 0f;
    public static float Mathf_Repeat(float t, float length) => Mathf_Clamp(t - MathF.Floor(t / length) * length, 0f, length);
    public static float Mathf_PingPong(float t, float length) { t = Mathf_Repeat(t, length * 2f); return length - Math.Abs(t - length); }
    public static bool Mathf_Approximately(float a, float b) =>
        Math.Abs(b - a) < Math.Max(0.000001f * Math.Max(Math.Abs(a), Math.Abs(b)), FloatEpsilon * 8);
    public static float Mathf_MoveTowards(float current, float target, float maxDelta) =>
        Math.Abs(target - current) <= maxDelta ? target : current + Mathf_Sign(target - current) * maxDelta;
    public static float Mathf_DeltaAngle(float current, float target)
    {
        float delta = Mathf_Repeat(target - current, 360f);
        if (delta > 180f) delta -= 360f;
        return delta;
    }
    public static float Mathf_LerpAngle(float a, float b, float t)
    {
        float delta = Mathf_Repeat(b - a, 360f);
        if (delta > 180f) delta -= 360f;
        return a + delta * Mathf_Clamp01(t);
    }
    public static float Mathf_SmoothStep(float from, float to, float t)
    {
        t = Mathf_Clamp01(t);
        t = -2f * t * t * t + 3f * t * t;
        return to * t + from * (1f - t);
    }

    // ---- Vector2 ----
    public static Vector2 Vector2_ctor(float x, float y) => V2(x, y);
    public static Vector2 Vector2_get_zero() => V2(0, 0);
    public static Vector2 Vector2_get_one() => V2(1, 1);
    public static Vector2 Vector2_op_Addition(Vector2 a, Vector2 b) => V2(a.x + b.x, a.y + b.y);
    public static Vector2 Vector2_op_Subtraction(Vector2 a, Vector2 b) => V2(a.x - b.x, a.y - b.y);
    public static Vector2 Vector2_op_Multiply(Vector2 a, float d) => V2(a.x * d, a.y * d);
    public static Vector2 Vector2_op_Multiply(float d, Vector2 a) => V2(a.x * d, a.y * d);
    public static Vector2 Vector2_op_Division(Vector2 a, float d) => V2(a.x / d, a.y / d);
    public static Vector2 Vector2_op_UnaryNegation(Vector2 a) => V2(-a.x, -a.y);
    public static float Vector2_get_magnitude(Vector2 v) => MathF.Sqrt(v.x * v.x + v.y * v.y);
    public static float Vector2_get_sqrMagnitude(Vector2 v) => v.x * v.x + v.y * v.y;
    public static float Vector2_Dot(Vector2 a, Vector2 b) => a.x * b.x + a.y * b.y;
    public static float Vector2_Distance(Vector2 a, Vector2 b) { float x = a.x - b.x, y = a.y - b.y; return MathF.Sqrt(x * x + y * y); }
    public static Vector2 Vector2_get_normalized(Vector2 v)
    {
        float mag = Vector2_get_magnitude(v);
        return mag > kEpsilon ? V2(v.x / mag, v.y / mag) : V2(0, 0);
    }
    public static Vector2 Vector2_Lerp(Vector2 a, Vector2 b, float t) { t = Mathf_Clamp01(t); return V2(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t); }

    // ---- Vector3 ----
    public static Vector3 Vector3_ctor(float x, float y, float z) => V3(x, y, z);
    public static Vector3 Vector3_ctor(float x, float y) => V3(x, y, 0);
    public static Vector3 Vector3_get_zero() => V3(0, 0, 0);
    public static Vector3 Vector3_get_one() => V3(1, 1, 1);
    public static Vector3 Vector3_get_up() => V3(0, 1, 0);
    public static Vector3 Vector3_get_down() => V3(0, -1, 0);
    public static Vector3 Vector3_get_left() => V3(-1, 0, 0);
    public static Vector3 Vector3_get_right() => V3(1, 0, 0);
    public static Vector3 Vector3_get_forward() => V3(0, 0, 1);
    public static Vector3 Vector3_get_back() => V3(0, 0, -1);
    public static Vector3 Vector3_op_Addition(Vector3 a, Vector3 b) => V3(a.x + b.x, a.y + b.y, a.z + b.z);
    public static Vector3 Vector3_op_Subtraction(Vector3 a, Vector3 b) => V3(a.x - b.x, a.y - b.y, a.z - b.z);
    public static Vector3 Vector3_op_Multiply(Vector3 a, float d) => V3(a.x * d, a.y * d, a.z * d);
    public static Vector3 Vector3_op_Multiply(float d, Vector3 a) => V3(a.x * d, a.y * d, a.z * d);
    public static Vector3 Vector3_op_Division(Vector3 a, float d) => V3(a.x / d, a.y / d, a.z / d);
    public static Vector3 Vector3_op_UnaryNegation(Vector3 a) => V3(-a.x, -a.y, -a.z);
    public static bool Vector3_op_Equality(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
        return x * x + y * y + z * z < kEpsilon * kEpsilon;
    }
    public static bool Vector3_op_Inequality(Vector3 a, Vector3 b) => !Vector3_op_Equality(a, b);
    public static float Vector3_get_magnitude(Vector3 v) => MathF.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
    public static float Vector3_get_sqrMagnitude(Vector3 v) => v.x * v.x + v.y * v.y + v.z * v.z;
    public static float Vector3_Magnitude(Vector3 v) => Vector3_get_magnitude(v);
    public static float Vector3_SqrMagnitude(Vector3 v) => Vector3_get_sqrMagnitude(v);
    public static Vector3 Vector3_Normalize(Vector3 v)
    {
        float mag = Vector3_get_magnitude(v);
        return mag > kEpsilon ? V3(v.x / mag, v.y / mag, v.z / mag) : V3(0, 0, 0);
    }
    public static Vector3 Vector3_get_normalized(Vector3 v) => Vector3_Normalize(v);
    public static float Vector3_Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
    public static Vector3 Vector3_Cross(Vector3 a, Vector3 b) =>
        V3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    public static float Vector3_Distance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
        return MathF.Sqrt(x * x + y * y + z * z);
    }
    public static Vector3 Vector3_Lerp(Vector3 a, Vector3 b, float t)
    {
        t = Mathf_Clamp01(t);
        return V3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
    }
    public static Vector3 Vector3_LerpUnclamped(Vector3 a, Vector3 b, float t) =>
        V3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
    public static Vector3 Vector3_Scale(Vector3 a, Vector3 b) => V3(a.x * b.x, a.y * b.y, a.z * b.z);
    public static Vector3 Vector3_Min(Vector3 a, Vector3 b) => V3(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));
    public static Vector3 Vector3_Max(Vector3 a, Vector3 b) => V3(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));
    public static Vector3 Vector3_MoveTowards(Vector3 current, Vector3 target, float maxDistanceDelta)
    {
        float x = target.x - current.x, y = target.y - current.y, z = target.z - current.z;
        float sq = x * x + y * y + z * z;
        if (sq == 0 || maxDistanceDelta >= 0 && sq <= maxDistanceDelta * maxDistanceDelta) return target;
        float dist = MathF.Sqrt(sq);
        return V3(current.x + x / dist * maxDistanceDelta, current.y + y / dist * maxDistanceDelta, current.z + z / dist * maxDistanceDelta);
    }
    public static Vector3 Vector3_ClampMagnitude(Vector3 v, float max)
    {
        float sq = Vector3_get_sqrMagnitude(v);
        if (sq <= max * max) return v;
        float mag = MathF.Sqrt(sq);
        return V3(v.x / mag * max, v.y / mag * max, v.z / mag * max);
    }
    public static Vector3 Vector3_Project(Vector3 v, Vector3 n)
    {
        float sq = Vector3_Dot(n, n);
        if (sq < FloatEpsilon) return V3(0, 0, 0);
        float dot = Vector3_Dot(v, n);
        return V3(n.x * dot / sq, n.y * dot / sq, n.z * dot / sq);
    }
    public static Vector3 Vector3_ProjectOnPlane(Vector3 v, Vector3 n)
    {
        float sq = Vector3_Dot(n, n);
        if (sq < FloatEpsilon) return v;
        float dot = Vector3_Dot(v, n);
        return V3(v.x - n.x * dot / sq, v.y - n.y * dot / sq, v.z - n.z * dot / sq);
    }
    public static Vector3 Vector3_Reflect(Vector3 dir, Vector3 n)
    {
        float f = -2f * Vector3_Dot(n, dir);
        return V3(f * n.x + dir.x, f * n.y + dir.y, f * n.z + dir.z);
    }
    public static float Vector3_Angle(Vector3 from, Vector3 to)
    {
        float denominator = MathF.Sqrt(Vector3_get_sqrMagnitude(from) * Vector3_get_sqrMagnitude(to));
        if (denominator < kEpsilonNormalSqrt) return 0f;
        float dot = Mathf_Clamp(Vector3_Dot(from, to) / denominator, -1f, 1f);
        return MathF.Acos(dot) * Rad2Deg;
    }
    public static float Vector3_SignedAngle(Vector3 from, Vector3 to, Vector3 axis)
    {
        float angle = Vector3_Angle(from, to);
        var c = Vector3_Cross(from, to);
        return angle * Mathf_Sign(axis.x * c.x + axis.y * c.y + axis.z * c.z);
    }

    // ---- Vector4 ----
    public static Vector4 Vector4_ctor(float x, float y, float z, float w) => V4(x, y, z, w);
    public static Vector3 Vector4_op_Implicit_Vector3(Vector4 v) => V3(v.x, v.y, v.z);
    public static Vector4 Vector4_op_Implicit_Vector4(Vector3 v) => V4(v.x, v.y, v.z, 0);
    public static Vector3 Vector2_op_Implicit_Vector3(Vector2 v) => V3(v.x, v.y, 0);
    public static Vector2 Vector2_op_Implicit_Vector2(Vector3 v) => V2(v.x, v.y);

    // ---- Quaternion ----
    public static Quaternion Quaternion_ctor(float x, float y, float z, float w) => Q(x, y, z, w);
    public static Quaternion Quaternion_get_identity() => Q(0, 0, 0, 1);
    public static Quaternion Quaternion_op_Multiply(Quaternion l, Quaternion r) => Q(
        l.w * r.x + l.x * r.w + l.y * r.z - l.z * r.y,
        l.w * r.y + l.y * r.w + l.z * r.x - l.x * r.z,
        l.w * r.z + l.z * r.w + l.x * r.y - l.y * r.x,
        l.w * r.w - l.x * r.x - l.y * r.y - l.z * r.z);
    public static Vector3 Quaternion_op_Multiply(Quaternion q, Vector3 p)
    {
        float x = q.x * 2f, y = q.y * 2f, z = q.z * 2f;
        float xx = q.x * x, yy = q.y * y, zz = q.z * z, xy = q.x * y, xz = q.x * z, yz = q.y * z;
        float wx = q.w * x, wy = q.w * y, wz = q.w * z;
        return V3((1f - (yy + zz)) * p.x + (xy - wz) * p.y + (xz + wy) * p.z,
            (xy + wz) * p.x + (1f - (xx + zz)) * p.y + (yz - wx) * p.z,
            (xz - wy) * p.x + (yz + wx) * p.y + (1f - (xx + yy)) * p.z);
    }
    public static float Quaternion_Dot(Quaternion a, Quaternion b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
    public static bool Quaternion_op_Equality(Quaternion a, Quaternion b) => Quaternion_Dot(a, b) > 1f - QuatEpsilon;
    public static bool Quaternion_op_Inequality(Quaternion a, Quaternion b) => !Quaternion_op_Equality(a, b);
    public static float Quaternion_Angle(Quaternion a, Quaternion b)
    {
        float dot = Math.Min(Math.Abs(Quaternion_Dot(a, b)), 1f);
        return dot > 1f - QuatEpsilon ? 0f : MathF.Acos(dot) * 2f * Rad2Deg;
    }
    public static Quaternion Quaternion_Normalize(Quaternion q)
    {
        float mag = MathF.Sqrt(Quaternion_Dot(q, q));
        return mag < FloatEpsilon ? Q(0, 0, 0, 1) : Q(q.x / mag, q.y / mag, q.z / mag, q.w / mag);
    }
    public static Quaternion Quaternion_get_normalized(Quaternion q) => Quaternion_Normalize(q);
    public static Quaternion Quaternion_Inverse(Quaternion q)
    {
        // The conjugate over the squared length; a unit rotation's is its conjugate.
        float n = Quaternion_Dot(q, q);
        if (n < FloatEpsilon) return global::UnityEngine.Quaternion.Inverse(q);
        return Q(-q.x / n, -q.y / n, -q.z / n, q.w / n);
    }
    // Unity turns around z, then x, then y.
    public static Quaternion Quaternion_Euler(float x, float y, float z)
    {
        float hx = x * Deg2Rad * .5f, hy = y * Deg2Rad * .5f, hz = z * Deg2Rad * .5f;
        float sx = MathF.Sin(hx), cx = MathF.Cos(hx), sy = MathF.Sin(hy), cy = MathF.Cos(hy), sz = MathF.Sin(hz), cz = MathF.Cos(hz);
        return Quaternion_op_Multiply(Quaternion_op_Multiply(Q(0, sy, 0, cy), Q(sx, 0, 0, cx)), Q(0, 0, sz, cz));
    }
    public static Quaternion Quaternion_Euler(Vector3 e) => Quaternion_Euler(e.x, e.y, e.z);
    public static Quaternion Quaternion_AngleAxis(float angle, Vector3 axis)
    {
        float mag = Vector3_get_magnitude(axis);
        if (mag < kEpsilon) return Q(0, 0, 0, 1);
        float half = angle * Deg2Rad * .5f, s = MathF.Sin(half) / mag;
        return Q(axis.x * s, axis.y * s, axis.z * s, MathF.Cos(half));
    }
    public static Quaternion Quaternion_Lerp(Quaternion a, Quaternion b, float t)
    {
        t = Mathf_Clamp01(t);
        if (Quaternion_Dot(a, b) < 0) b = Q(-b.x, -b.y, -b.z, -b.w);
        return Quaternion_Normalize(Q(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t, a.w + (b.w - a.w) * t));
    }
    public static Quaternion Quaternion_Slerp(Quaternion a, Quaternion b, float t) => Quaternion_SlerpUnclamped(a, b, Mathf_Clamp01(t));
    public static Quaternion Quaternion_SlerpUnclamped(Quaternion a, Quaternion b, float t)
    {
        float dot = Quaternion_Dot(a, b);
        if (dot < 0) { dot = -dot; b = Q(-b.x, -b.y, -b.z, -b.w); }
        if (dot > 0.9995f) return Quaternion_Normalize(Q(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t, a.w + (b.w - a.w) * t));
        float theta = MathF.Acos(dot), sin = MathF.Sin(theta);
        float wa = MathF.Sin((1 - t) * theta) / sin, wb = MathF.Sin(t * theta) / sin;
        return Quaternion_Normalize(Q(a.x * wa + b.x * wb, a.y * wa + b.y * wb, a.z * wa + b.z * wb, a.w * wa + b.w * wb));
    }
    public static Quaternion Quaternion_LookRotation(Vector3 forward) => Quaternion_LookRotation(forward, V3(0, 1, 0));
    public static Quaternion Quaternion_LookRotation(Vector3 forward, Vector3 up)
    {
        float fm = Vector3_get_magnitude(forward);
        var right = Vector3_Cross(up, forward);
        float rm = Vector3_get_magnitude(right);
        // Zero or straight up: the game's own answer (and its warning).
        if (fm < kEpsilon || rm < kEpsilon * fm) return global::UnityEngine.Quaternion.LookRotation(forward, up);
        var f = V3(forward.x / fm, forward.y / fm, forward.z / fm);
        var r = V3(right.x / rm, right.y / rm, right.z / rm);
        var u = Vector3_Cross(f, r);
        // The rotation whose columns are right, up and forward.
        float m00 = r.x, m01 = u.x, m02 = f.x, m10 = r.y, m11 = u.y, m12 = f.y, m20 = r.z, m21 = u.z, m22 = f.z;
        float trace = m00 + m11 + m22;
        Quaternion q;
        if (trace > 0)
        {
            float s = MathF.Sqrt(trace + 1f) * 2f;
            q = Q((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, .25f * s);
        }
        else if (m00 > m11 && m00 > m22)
        {
            float s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
            q = Q(.25f * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
        }
        else if (m11 > m22)
        {
            float s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
            q = Q((m01 + m10) / s, .25f * s, (m12 + m21) / s, (m02 - m20) / s);
        }
        else
        {
            float s = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
            q = Q((m02 + m20) / s, (m12 + m21) / s, .25f * s, (m10 - m01) / s);
        }
        return Quaternion_Normalize(q);
    }

    // ---- Matrix4x4 (column-major: mRowColumn) ----
    public static Matrix4x4 Matrix4x4_get_identity()
    {
        Matrix4x4 m = default;
        m.m00 = m.m11 = m.m22 = m.m33 = 1f;
        return m;
    }
    public static Matrix4x4 Matrix4x4_TRS(Vector3 pos, Quaternion q, Vector3 s)
    {
        float x = q.x * 2f, y = q.y * 2f, z = q.z * 2f;
        float xx = q.x * x, yy = q.y * y, zz = q.z * z, xy = q.x * y, xz = q.x * z, yz = q.y * z;
        float wx = q.w * x, wy = q.w * y, wz = q.w * z;
        Matrix4x4 m = default;
        m.m00 = (1f - (yy + zz)) * s.x; m.m10 = (xy + wz) * s.x; m.m20 = (xz - wy) * s.x;
        m.m01 = (xy - wz) * s.y; m.m11 = (1f - (xx + zz)) * s.y; m.m21 = (yz + wx) * s.y;
        m.m02 = (xz + wy) * s.z; m.m12 = (yz - wx) * s.z; m.m22 = (1f - (xx + yy)) * s.z;
        m.m03 = pos.x; m.m13 = pos.y; m.m23 = pos.z; m.m33 = 1f;
        return m;
    }
    public static Matrix4x4 Matrix4x4_op_Multiply(Matrix4x4 a, Matrix4x4 b)
    {
        Matrix4x4 r = default;
        r.m00 = a.m00 * b.m00 + a.m01 * b.m10 + a.m02 * b.m20 + a.m03 * b.m30;
        r.m01 = a.m00 * b.m01 + a.m01 * b.m11 + a.m02 * b.m21 + a.m03 * b.m31;
        r.m02 = a.m00 * b.m02 + a.m01 * b.m12 + a.m02 * b.m22 + a.m03 * b.m32;
        r.m03 = a.m00 * b.m03 + a.m01 * b.m13 + a.m02 * b.m23 + a.m03 * b.m33;
        r.m10 = a.m10 * b.m00 + a.m11 * b.m10 + a.m12 * b.m20 + a.m13 * b.m30;
        r.m11 = a.m10 * b.m01 + a.m11 * b.m11 + a.m12 * b.m21 + a.m13 * b.m31;
        r.m12 = a.m10 * b.m02 + a.m11 * b.m12 + a.m12 * b.m22 + a.m13 * b.m32;
        r.m13 = a.m10 * b.m03 + a.m11 * b.m13 + a.m12 * b.m23 + a.m13 * b.m33;
        r.m20 = a.m20 * b.m00 + a.m21 * b.m10 + a.m22 * b.m20 + a.m23 * b.m30;
        r.m21 = a.m20 * b.m01 + a.m21 * b.m11 + a.m22 * b.m21 + a.m23 * b.m31;
        r.m22 = a.m20 * b.m02 + a.m21 * b.m12 + a.m22 * b.m22 + a.m23 * b.m32;
        r.m23 = a.m20 * b.m03 + a.m21 * b.m13 + a.m22 * b.m23 + a.m23 * b.m33;
        r.m30 = a.m30 * b.m00 + a.m31 * b.m10 + a.m32 * b.m20 + a.m33 * b.m30;
        r.m31 = a.m30 * b.m01 + a.m31 * b.m11 + a.m32 * b.m21 + a.m33 * b.m31;
        r.m32 = a.m30 * b.m02 + a.m31 * b.m12 + a.m32 * b.m22 + a.m33 * b.m32;
        r.m33 = a.m30 * b.m03 + a.m31 * b.m13 + a.m32 * b.m23 + a.m33 * b.m33;
        return r;
    }
    public static Vector4 Matrix4x4_op_Multiply(Matrix4x4 m, Vector4 v) => V4(
        m.m00 * v.x + m.m01 * v.y + m.m02 * v.z + m.m03 * v.w,
        m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13 * v.w,
        m.m20 * v.x + m.m21 * v.y + m.m22 * v.z + m.m23 * v.w,
        m.m30 * v.x + m.m31 * v.y + m.m32 * v.z + m.m33 * v.w);
    public static Vector3 Matrix4x4_MultiplyPoint3x4(Matrix4x4 m, Vector3 p) => V3(
        m.m00 * p.x + m.m01 * p.y + m.m02 * p.z + m.m03,
        m.m10 * p.x + m.m11 * p.y + m.m12 * p.z + m.m13,
        m.m20 * p.x + m.m21 * p.y + m.m22 * p.z + m.m23);
    public static Vector3 Matrix4x4_MultiplyPoint(Matrix4x4 m, Vector3 p)
    {
        float w = 1f / (m.m30 * p.x + m.m31 * p.y + m.m32 * p.z + m.m33);
        return V3((m.m00 * p.x + m.m01 * p.y + m.m02 * p.z + m.m03) * w,
            (m.m10 * p.x + m.m11 * p.y + m.m12 * p.z + m.m13) * w,
            (m.m20 * p.x + m.m21 * p.y + m.m22 * p.z + m.m23) * w);
    }
    public static Vector3 Matrix4x4_MultiplyVector(Matrix4x4 m, Vector3 v) => V3(
        m.m00 * v.x + m.m01 * v.y + m.m02 * v.z,
        m.m10 * v.x + m.m11 * v.y + m.m12 * v.z,
        m.m20 * v.x + m.m21 * v.y + m.m22 * v.z);
    public static Vector4 Matrix4x4_GetColumn(Matrix4x4 m, int i) => i switch
    {
        0 => V4(m.m00, m.m10, m.m20, m.m30),
        1 => V4(m.m01, m.m11, m.m21, m.m31),
        2 => V4(m.m02, m.m12, m.m22, m.m32),
        3 => V4(m.m03, m.m13, m.m23, m.m33),
        _ => throw new IndexOutOfRangeException("Invalid column index!")
    };
    public static Vector4 Matrix4x4_GetRow(Matrix4x4 m, int i) => i switch
    {
        0 => V4(m.m00, m.m01, m.m02, m.m03),
        1 => V4(m.m10, m.m11, m.m12, m.m13),
        2 => V4(m.m20, m.m21, m.m22, m.m23),
        3 => V4(m.m30, m.m31, m.m32, m.m33),
        _ => throw new IndexOutOfRangeException("Invalid row index!")
    };
}
