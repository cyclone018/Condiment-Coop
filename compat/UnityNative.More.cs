// More trimmed Unity members (see UnityNative.cs for how these reach the engine).
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.AI;

public static unsafe partial class CoopUnity
{
    static T Get<T>(string name, UnityEngine.Object o) where T : unmanaged
    {
        var f = Fn(name);
        if (f == IntPtr.Zero || o == null) return default;
        return ((delegate* unmanaged<IntPtr, T>)f)(Native(o));
    }
    static T GetOut<T>(string name, UnityEngine.Object o) where T : unmanaged
    {
        var f = Fn(name); T v = default;
        if (f != IntPtr.Zero && o != null) ((delegate* unmanaged<IntPtr, T*, void>)f)(Native(o), &v);
        return v;
    }
    static void SetRef<T>(string name, UnityEngine.Object o, T v) where T : unmanaged
    {
        var f = Fn(name);
        if (f != IntPtr.Zero && o != null) ((delegate* unmanaged<IntPtr, T*, void>)f)(Native(o), &v);
    }
    static bool GetBool(string name, UnityEngine.Object o) => Get<byte>(name, o) != 0;
    // object results come back as GC handles (Unity's Unmarshal.UnmarshalUnityObject)
    static T GetObject<T>(string name, UnityEngine.Object o) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        var h = Get<IntPtr>(name, o);
        if (h == IntPtr.Zero) return null;
        var p = IL2CPP.il2cpp_gchandle_get_target(h);
        return p == IntPtr.Zero ? null : (T)Activator.CreateInstance(typeof(T), p);
    }

    // --- finding objects: the generic overloads taking FindObjectsInactive were trimmed ---
    public static T FindFirst<T>(FindObjectsInactive inactive) where T : UnityEngine.Object =>
        UnityEngine.Object.FindFirstObjectByType(Il2CppType.Of<T>(), inactive)?.TryCast<T>();

    // --- textures: SetPixels32 of a block (only the whole-texture forms were kept) ---
    public static void SetPixels32(Texture2D t, int x, int y, int w, int h, IList<Color32> colors, int mip = 0)
    {
        var all = t.GetPixels32(mip);
        int width = Math.Max(1, t.width >> mip);
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++) all[(y + r) * width + x + c] = colors[r * w + c];
        t.SetPixels32(all, mip);
    }
    public static void SetPixels32(Texture2D t, int x, int y, int w, int h, Il2CppStructArray<Color32> colors, int mip = 0) =>
        SetPixels32(t, x, y, w, h, (IList<Color32>)colors, mip);

    // --- physics ---
    public static PhysicsMaterial SharedMaterial(Collider c) => GetObject<PhysicsMaterial>("UnityEngine.Collider::get_sharedMaterial_Injected", c);
    public static CollisionDetectionMode CollisionMode(Rigidbody b) => (CollisionDetectionMode)Get<int>("UnityEngine.Rigidbody::get_collisionDetectionMode_Injected", b);
    public static void ExcludeLayers(Rigidbody b, LayerMask m) => SetRef("UnityEngine.Rigidbody::set_excludeLayers_Injected", b, m.value);
    public static LayerMask ExcludeLayers(Rigidbody b) => GetOut<int>("UnityEngine.Rigidbody::get_excludeLayers_Injected", b);

    // --- lines ---
    public static AnimationCurve WidthCurve(LineRenderer l)
    {
        var p = Get<IntPtr>("UnityEngine.LineRenderer::GetWidthCurveCopy_Injected", l);
        return p == IntPtr.Zero ? null : new AnimationCurve(p, true);
    }
    public static float WidthMultiplier(LineRenderer l) => Get<float>("UnityEngine.LineRenderer::get_widthMultiplier_Injected", l);

    // --- audio ---
    public static int TimeSamples(AudioSource a) => Get<int>("UnityEngine.AudioSource::get_timeSamples_Injected", a);

    // --- navigation ---
    public static bool UpdatePosition(NavMeshAgent a) => GetBool("UnityEngine.AI.NavMeshAgent::get_updatePosition_Injected", a);
    public static void UpdatePosition(NavMeshAgent a, bool v) => Set("UnityEngine.AI.NavMeshAgent::set_updatePosition_Injected", a, v);
    public static Vector3 Destination(NavMeshAgent a) => GetOut<Vector3>("UnityEngine.AI.NavMeshAgent::get_destination_Injected", a);
    public static void Destination(NavMeshAgent a, Vector3 v) => SetRef("UnityEngine.AI.NavMeshAgent::set_destination_Injected", a, v);
    public static bool HasPath(NavMeshAgent a) => GetBool("UnityEngine.AI.NavMeshAgent::get_hasPath_Injected", a);
    public static NavMeshPathStatus PathStatus(NavMeshAgent a) => (NavMeshPathStatus)Get<int>("UnityEngine.AI.NavMeshAgent::get_pathStatus_Injected", a);
    public static int AreaMask(NavMeshAgent a) => Get<int>("UnityEngine.AI.NavMeshAgent::get_areaMask_Injected", a);
    public static void AreaMask(NavMeshAgent a, int v) => Set("UnityEngine.AI.NavMeshAgent::set_areaMask_Injected", a, v);
    public static bool Hit(NavMeshHit h) => System.Convert.ToBoolean(h.m_Hit);

    // --- scenes ---
    public static void MoveToScene(GameObject go, UnityEngine.SceneManagement.Scene scene)
    {
        int id = go.GetInstanceID();
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectsToSceneByInstanceId((IntPtr)(&id), 1, scene);
    }

    // --- GPU read-backs ---
    public static void WaitAllRequests()
    {
        var f = Fn("UnityEngine.Rendering.AsyncGPUReadback::WaitAllRequests");
        if (f != IntPtr.Zero) ((delegate* unmanaged<void>)f)();
    }

    // --- small value helpers ---
    public static Vector3Int FloorToInt(Vector3 v) => new(Mathf.FloorToInt(v.x), Mathf.FloorToInt(v.y), Mathf.FloorToInt(v.z));

    // --- components into a .NET list (the wrappers take only an IL2CPP one) ---
    public static void ComponentsInChildren<T>(Component c, bool inactive, List<T> into) where T : Component
    { into.Clear(); if (c) into.AddRange(c.GetComponentsInChildren<T>(inactive)); }
    public static void ComponentsInChildren<T>(GameObject g, bool inactive, List<T> into) where T : Component
    { into.Clear(); if (g) into.AddRange(g.GetComponentsInChildren<T>(inactive)); }
    public static void ComponentsInChildren<T>(Component c, List<T> into) where T : Component => ComponentsInChildren(c, false, into);
    public static void ComponentsInChildren<T>(GameObject g, List<T> into) where T : Component => ComponentsInChildren(g, false, into);

    // --- events: the method a persistent (inspector) listener calls ---
    public static string PersistentMethodName(UnityEngine.Events.UnityEventBase e, int i)
    {
        try { return e.m_PersistentCalls.m_Calls[i].methodName; } catch { return "?"; }
    }
}

public static unsafe partial class CoopUnity
{
    // --- shader properties by name (strings go to the engine as a UTF-16 span) ---
    public static int FindPropertyIndex(Shader s, string name)
    {
        var f = Fn("UnityEngine.Shader::FindPropertyIndex_Injected");
        if (f == IntPtr.Zero || s == null || name == null) return -1;
        fixed (char* p = name)
        {
            var span = new UnityEngine.Bindings.ManagedSpanWrapper(p, name.Length);
            return ((delegate* unmanaged<IntPtr, UnityEngine.Bindings.ManagedSpanWrapper*, int>)f)(Native(s), &span);
        }
    }
    public static UnityEngine.Rendering.ShaderPropertyType GetPropertyType(Shader s, int index)
    {
        var f = Fn("UnityEngine.Shader::GetPropertyType_Injected");
        if (f == IntPtr.Zero || s == null || index < 0) return (UnityEngine.Rendering.ShaderPropertyType)(-1);
        return (UnityEngine.Rendering.ShaderPropertyType)((delegate* unmanaged<IntPtr, int, int>)f)(Native(s), index);
    }
}

public static unsafe partial class CoopUnity
{
    // NavMeshAgent.Move / nextPosition: trimmed from the game's build, the engine still has them.
    public static void Move(NavMeshAgent a, Vector3 offset) => SetRef("UnityEngine.AI.NavMeshAgent::Move_Injected", a, offset);
    public static Vector3 NextPosition(NavMeshAgent a) => GetOut<Vector3>("UnityEngine.AI.NavMeshAgent::get_nextPosition_Injected", a);

    // NavMesh.CalculateTriangulation is gone from the engine too. Its callers want points on the walkable floor all over
    // the level: these are the navmesh points nearest to the level's colliders (shuffled), which cover it as well.
    public static Vector3[] NavFloors(int max = 3000)
    {
        var points = new System.Collections.Generic.List<Vector3>();
        var colliders = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None);
        var random = new System.Random();
        for (int i = 0; i < colliders.Length * 2 && points.Count < max; i++)
        {
            var c = colliders[random.Next(colliders.Length)];
            if (c == null || !c.enabled) continue;
            var b = c.bounds;
            var at = new Vector3(UnityEngine.Random.Range(b.min.x, b.max.x), b.max.y, UnityEngine.Random.Range(b.min.z, b.max.z));
            if (UnityEngine.AI.NavMesh.SamplePosition(at, out var hit, 4f, -1)) points.Add(hit.position);
        }
        return points.ToArray();
    }
}
