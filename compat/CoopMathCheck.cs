// Test only (the PC copy's coop_press.txt hook, "800"): CoopMath against the game's own math on random values.
// Logs the largest difference per function. Nothing calls this in play.
using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

public static class CoopMathCheck
{
    static readonly System.Random rng = new System.Random(1234);
    static float F(float range = 10f) => (float)(rng.NextDouble() * 2 - 1) * range;
    static Vector3 V() => new Vector3(F(), F(), F());
    static Quaternion Q() => UnityEngine.Quaternion.Euler(F(180), F(180), F(180));
    static readonly Dictionary<string, double> worst = new();
    static void Note(string name, double diff) { if (!worst.TryGetValue(name, out var w) || diff > w || double.IsNaN(diff)) worst[name] = diff; }
    static double D(float a, float b) => Math.Abs(a - b);
    static double D(Vector3 a, Vector3 b) => Math.Max(Math.Abs(a.x - b.x), Math.Max(Math.Abs(a.y - b.y), Math.Abs(a.z - b.z)));
    static double D(Vector4 a, Vector4 b) => Math.Max(Math.Max(Math.Abs(a.x - b.x), Math.Abs(a.y - b.y)), Math.Max(Math.Abs(a.z - b.z), Math.Abs(a.w - b.w)));
    // q and -q are the same turn
    static double D(Quaternion a, Quaternion b)
    {
        double s = Math.Max(Math.Max(Math.Abs(a.x - b.x), Math.Abs(a.y - b.y)), Math.Max(Math.Abs(a.z - b.z), Math.Abs(a.w - b.w)));
        double n = Math.Max(Math.Max(Math.Abs(a.x + b.x), Math.Abs(a.y + b.y)), Math.Max(Math.Abs(a.z + b.z), Math.Abs(a.w + b.w)));
        return Math.Min(s, n);
    }
    static double D(Matrix4x4 a, Matrix4x4 b)
    {
        double m = 0;
        for (int i = 0; i < 16; i++) m = Math.Max(m, Math.Abs(a[i] - b[i]));
        return m;
    }

    public static void Run()
    {
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 400; i++)
            {
                float a = F(), b = F(), t = F(2);
                Vector3 u = V(), v = V(), w = V();
                Quaternion p = Q(), q = Q();
                Note("Mathf.Atan2", D(CoopMath.Mathf_Atan2(a, b), Mathf.Atan2(a, b)));
                Note("Mathf.Clamp", D(CoopMath.Mathf_Clamp(a, -3, 4), Mathf.Clamp(a, -3, 4)));
                Note("Mathf.Lerp", D(CoopMath.Mathf_Lerp(a, b, t), Mathf.Lerp(a, b, t)));
                Note("Mathf.InverseLerp", D(CoopMath.Mathf_InverseLerp(a, b, t), Mathf.InverseLerp(a, b, t)));
                Note("Mathf.Repeat", D(CoopMath.Mathf_Repeat(a * 50, 360), Mathf.Repeat(a * 50, 360)));
                Note("Mathf.PingPong", D(CoopMath.Mathf_PingPong(a, 3), Mathf.PingPong(a, 3)));
                Note("Mathf.DeltaAngle", D(CoopMath.Mathf_DeltaAngle(a * 40, b * 40), Mathf.DeltaAngle(a * 40, b * 40)));
                Note("Mathf.LerpAngle", D(CoopMath.Mathf_LerpAngle(a * 40, b * 40, t), Mathf.LerpAngle(a * 40, b * 40, t)));
                Note("Mathf.MoveTowards", D(CoopMath.Mathf_MoveTowards(a, b, 1.5f), Mathf.MoveTowards(a, b, 1.5f)));
                Note("Mathf.SmoothStep", D(CoopMath.Mathf_SmoothStep(a, b, t), Mathf.SmoothStep(a, b, t)));
                Note("Mathf.RoundToInt", Math.Abs(CoopMath.Mathf_RoundToInt(a * 2.5f) - Mathf.RoundToInt(a * 2.5f)));
                Note("Mathf.Sign", D(CoopMath.Mathf_Sign(a), Mathf.Sign(a)));
                Note("Mathf.Approximately", CoopMath.Mathf_Approximately(a, a + 1e-7f) == Mathf.Approximately(a, a + 1e-7f) ? 0 : 1);
                Note("V3 +-*/", Math.Max(D(CoopMath.Vector3_op_Addition(u, v), u + v), Math.Max(D(CoopMath.Vector3_op_Subtraction(u, v), u - v),
                    Math.Max(D(CoopMath.Vector3_op_Multiply(u, a), u * a), D(CoopMath.Vector3_op_Division(u, a), u / a)))));
                Note("V3 ==", CoopMath.Vector3_op_Equality(u, u + new Vector3(1e-6f, 0, 0)) == (u == u + new Vector3(1e-6f, 0, 0)) &&
                    CoopMath.Vector3_op_Equality(u, v) == (u == v) ? 0 : 1);
                Note("V3 magnitude", D(CoopMath.Vector3_get_magnitude(u), u.magnitude));
                Note("V3 normalized", D(CoopMath.Vector3_get_normalized(u), u.normalized));
                Note("V3 normalized tiny", D(CoopMath.Vector3_get_normalized(u * 1e-7f), (u * 1e-7f).normalized));
                Note("V3 Cross", D(CoopMath.Vector3_Cross(u, v), Vector3.Cross(u, v)));
                Note("V3 Lerp", D(CoopMath.Vector3_Lerp(u, v, t), Vector3.Lerp(u, v, t)));
                Note("V3 MoveTowards", D(CoopMath.Vector3_MoveTowards(u, v, 2), Vector3.MoveTowards(u, v, 2)));
                Note("V3 ClampMagnitude", D(CoopMath.Vector3_ClampMagnitude(u, 3), Vector3.ClampMagnitude(u, 3)));
                Note("V3 Project", D(CoopMath.Vector3_Project(u, v), Vector3.Project(u, v)));
                Note("V3 ProjectOnPlane", D(CoopMath.Vector3_ProjectOnPlane(u, v), Vector3.ProjectOnPlane(u, v)));
                Note("V3 Reflect", D(CoopMath.Vector3_Reflect(u, v.normalized), Vector3.Reflect(u, v.normalized)));
                Note("V3 Angle", D(CoopMath.Vector3_Angle(u, v), Vector3.Angle(u, v)));
                Note("V3 SignedAngle", D(CoopMath.Vector3_SignedAngle(u, v, w), Vector3.SignedAngle(u, v, w)));
                Note("Q*Q", D(CoopMath.Quaternion_op_Multiply(p, q), p * q));
                Note("Q*V", D(CoopMath.Quaternion_op_Multiply(p, u), p * u));
                Note("Q ==", CoopMath.Quaternion_op_Equality(p, q) == (p == q) && CoopMath.Quaternion_op_Equality(p, p) == (p == p) ? 0 : 1);
                Note("Q Angle", D(CoopMath.Quaternion_Angle(p, q), Quaternion.Angle(p, q)));
                Note("Q Inverse", D(CoopMath.Quaternion_Inverse(p), Quaternion.Inverse(p)));
                Note("Q Euler", D(CoopMath.Quaternion_Euler(a * 30, b * 30, t * 90), Quaternion.Euler(a * 30, b * 30, t * 90)));
                Note("Q AngleAxis", D(CoopMath.Quaternion_AngleAxis(a * 30, u), Quaternion.AngleAxis(a * 30, u)));
                Note("Q Lerp", D(CoopMath.Quaternion_Lerp(p, q, t), Quaternion.Lerp(p, q, t)));
                Note("Q Slerp", D(CoopMath.Quaternion_Slerp(p, q, t), Quaternion.Slerp(p, q, t)));
                Note("Q LookRotation", D(CoopMath.Quaternion_LookRotation(u, v), Quaternion.LookRotation(u, v)));
                Note("Q LookRotation(f)", D(CoopMath.Quaternion_LookRotation(u), Quaternion.LookRotation(u)));
                Note("Q normalized", D(CoopMath.Quaternion_get_normalized(new Quaternion(a, b, t, 1)), new Quaternion(a, b, t, 1).normalized));
                var m1 = Matrix4x4.TRS(u, p, new Vector3(1 + Math.Abs(a) / 5, 1, 2));
                var m2 = Matrix4x4.TRS(v, q, Vector3.one);
                Note("M TRS", D(CoopMath.Matrix4x4_TRS(u, p, new Vector3(1 + Math.Abs(a) / 5, 1, 2)), m1));
                Note("M*M", D(CoopMath.Matrix4x4_op_Multiply(m1, m2), m1 * m2));
                Note("M MultiplyPoint3x4", D(CoopMath.Matrix4x4_MultiplyPoint3x4(m1, w), m1.MultiplyPoint3x4(w)));
                Note("M MultiplyPoint", D(CoopMath.Matrix4x4_MultiplyPoint(m1, w), m1.MultiplyPoint(w)));
                Note("M MultiplyVector", D(CoopMath.Matrix4x4_MultiplyVector(m1, w), m1.MultiplyVector(w)));
                Note("M GetColumn", D(CoopMath.Matrix4x4_GetColumn(m1, i & 3), m1.GetColumn(i & 3)));
                Note("M*V4", D(CoopMath.Matrix4x4_op_Multiply(m1, new Vector4(a, b, t, 1)), m1 * new Vector4(a, b, t, 1)));
            }
            long slow = watch.ElapsedMilliseconds;
            watch.Restart();
            Vector3 acc = default;
            for (int i = 0; i < 100000; i++) acc = CoopMath.Vector3_op_Addition(acc, CoopMath.Vector3_op_Multiply(new Vector3(1, 2, 3), 0.5f));
            long fast = watch.ElapsedMilliseconds;
            watch.Restart();
            Vector3 acc2 = default;
            for (int i = 0; i < 10000; i++) acc2 = acc2 + new Vector3(1, 2, 3) * 0.5f;
            long native = watch.ElapsedMilliseconds;
            var sb = new System.Text.StringBuilder($"math check ({slow} ms; 100000 adds here {fast} ms, 10000 in the game {native} ms):");
            foreach (var kv in worst) sb.Append($"\n  {kv.Key}: {kv.Value:G3}{(kv.Value > 1e-3 || double.IsNaN(kv.Value) ? "   <-- DIFFERS" : "")}");
            CoopCompat.Log.LogInfo(sb.ToString());
            var tuples = CoopIl2Cpp.Tuples(new[] { ("Intensity", 0.25f), ("Pitch", -1.5f) });
            CoopCompat.Log.LogInfo("tuples check: " + string.Join(", ", CoopIl2Cpp.ReadTuples(tuples.Pointer)));
            var thud = typeof(CoopMathCheck).Assembly.GetType("RetubedCoop.PresencePlugin")?.GetMethod("Thud",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            var cam = Camera.main;
            if (thud != null && cam) for (byte kind = 0; kind < 4; kind++) thud.Invoke(null, new object[] { cam.transform.position, 10f, kind });
            try
            {
                var shapes = new CoopFieldRef<Il2CppFootlong.HandCollider, Collider[]>("colliders");
                var all = Resources.FindObjectsOfTypeAll<Il2CppFootlong.HandCollider>(); var hand = all.Length > 0 ? all[0] : null;
                var prop = typeof(Il2CppFootlong.HandCollider).GetProperty("colliders");
                object raw = hand && prop != null ? prop.GetValue(hand) : null;
                CoopCompat.Log.LogInfo($"hand collider check: {all.Length} hands, property {prop?.PropertyType.Name}, raw {raw?.GetType().Name ?? "null"}, " +
                    string.Join(",", all.Select(h => (shapes.Get(h)?.Length ?? -1).ToString())));
            }
            catch (Exception e) { CoopCompat.Log.LogWarning("hand collider check: " + e); }
            try
            {
                var stream = typeof(CoopMathCheck).Assembly.GetManifestResourceStream("guide/shirt-front.png");
                var bytes = new System.IO.MemoryStream(); stream?.CopyTo(bytes);
                var art = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                bool ok = art.LoadImage(bytes.ToArray());
                CoopCompat.Log.LogInfo($"image check: {bytes.Length} bytes, LoadImage {ok}, {art.width}x{art.height}, names {string.Join(",", typeof(CoopMathCheck).Assembly.GetManifestResourceNames().Take(5))}");
            }
            catch (Exception e) { CoopCompat.Log.LogWarning("image check: " + e); }
            CoopCompat.Log.LogInfo("sound check: played " + (thud != null && cam ? "4 punch sounds" : "nothing (no Thud or camera)"));
        }
        catch (Exception e) { CoopCompat.Log.LogWarning("math check: " + e); }
    }

    // Test only ("801"): the wrapper shapes GuideShirt needs.
    public static void DumpContent()
    {
        var sb = new System.Text.StringBuilder("content dump:");
        void Type(Type t)
        {
            if (t == null) { sb.Append("\n  (missing type)"); return; }
            sb.Append($"\n{t.FullName} : {t.BaseType?.FullName} {(t.IsValueType ? "struct" : "class")}");
            foreach (var p in t.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                sb.Append($"\n  prop {(p.GetMethod?.IsStatic == true ? "static " : "")}{p.PropertyType} {p.Name}");
            foreach (var c in t.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance))
                sb.Append($"\n  ctor({string.Join(", ", c.GetParameters().Select(x => x.ParameterType.Name))})");
            foreach (var f in t.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).Where(f => f.Name.StartsWith("NativeFieldInfoPtr_")))
                sb.Append($"\n  native field {f.Name.Substring(19)}");
        }
        try
        {
            var asm = typeof(Il2CppFootlong.Content.ContentLoadManager).Assembly;
            Type(typeof(Il2CppFootlong.Content.ContentLoadManager));
            Type(typeof(Il2CppFootlong.Content.ContentLoadManager).GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).FirstOrDefault(n => n.Name.Contains("AssetLoadData")));
            Type(typeof(Il2CppFootlong.Content.InternalReference));
            Type(typeof(Il2CppFootlong.Content.InternalReference<GameObject>));
            Type(typeof(Il2CppFootlong.Content.ExternalReference));
            Type(typeof(Il2CppFootlong.Content.ItemDef));
            Type(typeof(Il2CppFootlong.Content.ItemDef).BaseType);
            Type(typeof(Il2CppFootlong.Content.ItemWearableDef));
            Type(typeof(Il2CppFootlong.Content.ItemWearableDef).BaseType);
            Type(typeof(Il2CppFootlong.Content.ItemStorableDef));
            Type(typeof(Il2CppFootlong.Content.ItemSosigWearableDef));
            Type(AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name.StartsWith("Il2CppFootlong")).SelectMany(a => { try { return a.GetTypes(); } catch { return new Type[0]; } }).FirstOrDefault(t => t.Name == "SosigWearable"));
            Type(typeof(Il2CppFootlong.Serialization.SerializableObjectRoot));
        }
        catch (Exception e) { sb.Append("\n  error: " + e); }
        CoopCompat.Log.LogInfo(sb.ToString());
    }

    // Test only ("802"): whether the guide shirt and own clothes are made.
    public static void ClothesState()
    {
        try
        {
            var own = RetubedCoop.Clothes.Own;
            CoopCompat.Log.LogInfo($"clothes check: shirt {(bool)RetubedCoop.GuideShirt.Item}, folder {RetubedCoop.Clothes.Folder != null}, found {string.Join("/", RetubedCoop.Clothes.Found)}, " +
                $"problem '{RetubedCoop.Clothes.Problem}', own {own != null} (shirt {(own != null ? (bool)own.Shirt : false)}, map {(own != null && own.Shirt ? (bool)own.Shirt.GetTexture(Shader.PropertyToID("_BaseMap")) : false)}, guide map {(bool)(RetubedCoop.GuideShirt.Worn ? RetubedCoop.GuideShirt.Worn.GetComponentInChildren<MeshRenderer>(true).sharedMaterial.GetTexture(Shader.PropertyToID("_BaseMap")) : null)}), version {RetubedCoop.Clothes.OwnVersion}, preview {(RetubedCoop.Clothes.Preview ? RetubedCoop.Clothes.Preview.width + "x" + RetubedCoop.Clothes.Preview.height : "none")}");
        }
        catch (Exception e) { CoopCompat.Log.LogWarning("clothes check: " + e); }
    }
}
