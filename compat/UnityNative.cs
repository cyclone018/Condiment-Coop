// Unity members the game's build trimmed away. IL2CPP strips the managed side of every Unity API the game itself
// never calls, but the engine (libunity.so) still registers the native functions behind them ("icalls"), so these
// call those by name, the way Unity's own managed code would. members.txt sends the trimmed members here.
//
// Calling conventions in this Unity (6000.3), as the surviving wrappers show them:
//   UnityEngine.X::member_Injected(IntPtr nativeObject, ...)   objects go as their native pointer (m_CachedPtr)
//   UnityEngine.ParticleSystem/XModule::member(XModule* self, ...)   a module struct is a pointer to its one field,
//                                                                   the ParticleSystem (as an IL2CPP object)
// A function the engine doesn't have is logged once and skipped, so a missing one costs looks, never a crash.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityEngine
{
    // trimmed from the game's build along with AudioSource.rolloffMode (Unity's values)
    public enum AudioRolloffMode { Logarithmic = 0, Linear = 1, Custom = 2 }
}

public static unsafe partial class CoopUnity
{
    // --- finding the engine's functions ---
    static readonly ConcurrentDictionary<string, IntPtr> found = new();
    static IntPtr Fn(string name) => found.GetOrAdd(name, n =>
    {
        var p = IL2CPP.il2cpp_resolve_icall(n);
        if (p == IntPtr.Zero) CoopCompat.Log?.LogWarning($"Unity has no {n}; skipped");
        return p;
    });
    static IntPtr Native(UnityEngine.Object o) => o == null ? IntPtr.Zero : o.GetCachedPtr();

    // property setters on objects: (IntPtr self, value)
    static void Set(string name, UnityEngine.Object o, float v) { var f = Fn(name); if (f != IntPtr.Zero && o != null) ((delegate* unmanaged<IntPtr, float, void>)f)(Native(o), v); }
    static void Set(string name, UnityEngine.Object o, int v) { var f = Fn(name); if (f != IntPtr.Zero && o != null) ((delegate* unmanaged<IntPtr, int, void>)f)(Native(o), v); }
    static void Set(string name, UnityEngine.Object o, bool v) { var f = Fn(name); if (f != IntPtr.Zero && o != null) ((delegate* unmanaged<IntPtr, byte, void>)f)(Native(o), v ? (byte)1 : (byte)0); }
    static int GetInt(string name, UnityEngine.Object o, int fallback) { var f = Fn(name); return f == IntPtr.Zero || o == null ? fallback : ((delegate* unmanaged<IntPtr, int>)f)(Native(o)); }
    static bool GetBool(string name, UnityEngine.Object o, bool fallback) { var f = Fn(name); return f == IntPtr.Zero || o == null ? fallback : ((delegate* unmanaged<IntPtr, byte>)f)(Native(o)) != 0; }

    // particle modules: (Module* self, value)
    static void Module(string name, ParticleSystem ps, float v) { var f = Fn(name); if (f == IntPtr.Zero || ps == null) return; IntPtr self = ps.Pointer; ((delegate* unmanaged<IntPtr*, float, void>)f)(&self, v); }
    static void Module(string name, ParticleSystem ps, int v) { var f = Fn(name); if (f == IntPtr.Zero || ps == null) return; IntPtr self = ps.Pointer; ((delegate* unmanaged<IntPtr*, int, void>)f)(&self, v); }
    static void Module(string name, ParticleSystem ps, bool v) { var f = Fn(name); if (f == IntPtr.Zero || ps == null) return; IntPtr self = ps.Pointer; ((delegate* unmanaged<IntPtr*, byte, void>)f)(&self, v ? (byte)1 : (byte)0); }

    // --- AudioSource (3D sound) ---
    public static void SpatialBlend(AudioSource s, float v) => Set("UnityEngine.AudioSource::set_spatialBlend_Injected", s, v);
    public static void DopplerLevel(AudioSource s, float v) => Set("UnityEngine.AudioSource::set_dopplerLevel_Injected", s, v);
    public static void MinDistance(AudioSource s, float v) => Set("UnityEngine.AudioSource::set_minDistance_Injected", s, v);
    public static void MaxDistance(AudioSource s, float v) => Set("UnityEngine.AudioSource::set_maxDistance_Injected", s, v);
    public static void RolloffMode(AudioSource s, AudioRolloffMode v) => Set("UnityEngine.AudioSource::set_rolloffMode_Injected", s, (int)v);

    // --- particles ---
    public static void Loop(ParticleSystem.MainModule m, bool v) => Module("UnityEngine.ParticleSystem/MainModule::set_loop", m.m_ParticleSystem, v);
    public static void PlayOnAwake(ParticleSystem.MainModule m, bool v) => Module("UnityEngine.ParticleSystem/MainModule::set_playOnAwake", m.m_ParticleSystem, v);
    public static void MaxParticles(ParticleSystem.MainModule m, int v) => Module("UnityEngine.ParticleSystem/MainModule::set_maxParticles", m.m_ParticleSystem, v);
    public static void GravityModifier(ParticleSystem.MainModule m, float v) => Module("UnityEngine.ParticleSystem/MainModule::set_gravityModifierMultiplier", m.m_ParticleSystem, v);
    public static void Enabled(ParticleSystem.EmissionModule m, bool v) => Module("UnityEngine.ParticleSystem/EmissionModule::set_enabled", m.m_ParticleSystem, v);
    public static void Enabled(ParticleSystem.ShapeModule m, bool v) => Module("UnityEngine.ParticleSystem/ShapeModule::set_enabled", m.m_ParticleSystem, v);
    public static void SizeOverLifetime(ParticleSystem ps, bool enabled) => Module("UnityEngine.ParticleSystem/SizeOverLifetimeModule::set_enabled", ps, enabled);
    public static void StartSize(ref ParticleSystem.EmitParams p, float v) { p.m_Particle.m_StartSize = new Vector3(v, v, v); p.m_StartSizeSet = true; }

    public static Mesh GetMesh(ParticleSystemRenderer r)
    {
        var a = new Il2CppReferenceArray<Mesh>(1L);
        return r.GetMeshes(a) > 0 ? a[0] : null;
    }
    public static void SetMesh(ParticleSystemRenderer r, Mesh m) => r.SetMeshes(new Il2CppReferenceArray<Mesh>(new[] { m }), 1);

    // --- cameras and renderers ---
    public static bool UseOcclusionCulling(Camera c) => GetBool("UnityEngine.Camera::get_useOcclusionCulling_Injected", c, true);
    public static void UseOcclusionCulling(Camera c, bool v) => Set("UnityEngine.Camera::set_useOcclusionCulling_Injected", c, v);
    public static void RenderingLayerMask(Renderer r, uint v) => Set("UnityEngine.Renderer::set_renderingLayerMask_Injected", r, unchecked((int)v));
    public static bool IsPartOfStaticBatch(Renderer r) => GetBool("UnityEngine.Renderer::get_isPartOfStaticBatch_Injected", r, false);
    public static int SubMeshStartIndex(MeshRenderer r) => GetInt("UnityEngine.MeshRenderer::get_subMeshStartIndex_Injected", r, 0);

    // --- textures and materials ---
    public static void Compress(Texture2D t, bool highQuality) => Set("UnityEngine.Texture2D::Compress_Injected", t, highQuality);
    public static float Grayscale(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;   // Unity's Color.grayscale

    // Material.GetTexturePropertyNames: the shader's property list is trimmed too, so these are the texture slots of
    // Unity's own shaders (URP Lit / Simple Lit / Unlit, built-in Standard), the ones the game's materials use.
    static readonly string[] slots = { "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap",
        "_EmissionMap", "_ParallaxMap", "_DetailMask", "_DetailAlbedoMap", "_DetailNormalMap", "_ClearCoatMap" };
    public static string[] GetTexturePropertyNames(Material m)
    {
        var have = new List<string>();
        foreach (var s in slots) if (m && m.HasProperty(s)) have.Add(s);
        return have.ToArray();
    }

    public static RenderTexture GetTemporary(int width, int height, int depth) =>
        GetTemporary(width, height, depth, RenderTextureFormat.Default, RenderTextureReadWrite.Default);
    public static RenderTexture GetTemporary(int width, int height, int depth, RenderTextureFormat format) =>
        GetTemporary(width, height, depth, format, RenderTextureReadWrite.Default);
    public static RenderTexture GetTemporary(int width, int height, int depth, RenderTextureFormat format, RenderTextureReadWrite readWrite)
    {
        var d = new RenderTextureDescriptor(width, height, format, depth, 1, readWrite);
        return RenderTexture.GetTemporary(d);
    }

    // --- RectInt / Vector2Int: plain math the build trimmed (Unity's definitions) ---
    public static Vector2Int Min(RectInt r) => new Vector2Int(r.xMin, r.yMin);
    public static Vector2Int Max(RectInt r) => new Vector2Int(r.xMax, r.yMax);
    public static Vector2Int Size(RectInt r) => new Vector2Int(r.width, r.height);
    public static Vector2 Center(RectInt r) => new Vector2(r.x + r.width / 2f, r.y + r.height / 2f);
    public static RectInt NewRectInt(Vector2Int position, Vector2Int size) => new RectInt(position.x, position.y, size.x, size.y);
    public static bool Contains(RectInt r, Vector2Int p) => p.x >= r.xMin && p.y >= r.yMin && p.x < r.xMax && p.y < r.yMax;
    public static IEnumerable<Vector2Int> AllPositionsWithin(RectInt r)
    {
        // Unity's order: x across, then the next row
        for (int y = r.yMin; y < r.yMax; y++)
            for (int x = r.xMin; x < r.xMax; x++)
                yield return new Vector2Int(x, y);
    }
    public static int SqrMagnitude(Vector2Int v) => v.x * v.x + v.y * v.y;
    public static Vector2Int Min(Vector2Int a, Vector2Int b) => new Vector2Int(Math.Min(a.x, b.x), Math.Min(a.y, b.y));

    // --- QualitySettings (static: no object pointer) ---
    public static int VSyncCount()
    {
        var f = Fn("UnityEngine.QualitySettings::get_vSyncCount");
        return f == IntPtr.Zero ? 0 : ((delegate* unmanaged<int>)f)();
    }
    public static void VSyncCount(int v)
    {
        var f = Fn("UnityEngine.QualitySettings::set_vSyncCount");
        if (f != IntPtr.Zero) ((delegate* unmanaged<int, void>)f)(v);
    }

    /// The text of a Unity.Collections FixedString*Bytes: a ushort length, then that many UTF-8 bytes. (The wrapper
    /// struct's ToString is .NET's, the type name.)
    public static string Text<T>(T s) where T : unmanaged
    {
        byte* p = (byte*)&s;
        int n = *(ushort*)p;
        return n <= 0 || n > sizeof(T) - 2 ? string.Empty : System.Text.Encoding.UTF8.GetString(p + 2, n);
    }

    /// AnimationCurve.Constant (trimmed): Unity's is Linear(start, value, end, value).
    public static AnimationCurve ConstantCurve(float timeStart, float timeEnd, float value) => AnimationCurve.Linear(timeStart, value, timeEnd, value);

    // --- GL: only the float overloads were kept ---
    public static void GLVertex(Vector3 v) => GL.Vertex3(v.x, v.y, v.z);
    public static void GLTexCoord(Vector3 v) => GL.TexCoord3(v.x, v.y, v.z);

    // --- meshes on the graphics card ---
    public static int VertexBufferCount(Mesh m) => GetInt("UnityEngine.Mesh::get_vertexBufferCount_Injected", m, 1);

    public static VertexAttributeDescriptor[] GetVertexAttributes(Mesh m)
    {
        var a = new VertexAttributeDescriptor[m.vertexAttributeCount];
        for (int i = 0; i < a.Length; i++) a[i] = m.GetVertexAttribute(i);
        return a;
    }

    public static void SetVertexBufferParams(Mesh m, int vertexCount, VertexAttributeDescriptor[] attributes)
    {
        var f = Fn("UnityEngine.Mesh::SetVertexBufferParamsFromPtr_Injected");
        if (f == IntPtr.Zero) return;
        fixed (VertexAttributeDescriptor* p = attributes)
            ((delegate* unmanaged<IntPtr, int, IntPtr, int, void>)f)(Native(m), vertexCount, (IntPtr)p, attributes.Length);
    }

    public static void SetVertexBufferData<T>(Mesh m, T[] data, int dataStart, int meshBufferStart, int count, int stream = 0, MeshUpdateFlags flags = 0) where T : unmanaged
    {
        var f = Fn("UnityEngine.Mesh::InternalSetVertexBufferData_Injected");
        if (f == IntPtr.Zero) return;
        fixed (T* p = data)
            ((delegate* unmanaged<IntPtr, int, IntPtr, int, int, int, int, int, void>)f)(Native(m), stream, (IntPtr)p, dataStart, meshBufferStart, count, sizeof(T), (int)flags);
    }

    public static void SetIndexBufferData<T>(Mesh m, T[] data, int dataStart, int meshBufferStart, int count, MeshUpdateFlags flags = 0) where T : unmanaged
    {
        fixed (T* p = data) m.InternalSetIndexBufferData((IntPtr)p, dataStart, meshBufferStart, count, sizeof(T), flags);
    }

    /// GraphicsBuffer.GetData into a .NET array (the wrapper takes an IL2CPP one).
    public static void GetData<T>(GraphicsBuffer b, T[] data) where T : unmanaged => GetData(b, data, 0, 0, data.Length);
    public static void GetData<T>(GraphicsBuffer b, T[] data, int managedStart, int bufferStart, int count) where T : unmanaged
    {
        var il = new Il2CppStructArray<T>((long)data.Length);
        // straight to Unity's readback: the wrapper's GetData handed IL2CPP a bad array pointer (crash in IsArrayBlittable)
        var f = Fn("UnityEngine.GraphicsBuffer::InternalGetData_Injected");
        if (f == IntPtr.Zero) throw new InvalidOperationException("Unity has no GraphicsBuffer readback.");
        if (count < 0 || managedStart < 0 || managedStart + count > data.Length) throw new ArgumentOutOfRangeException(nameof(count));
        ((delegate* unmanaged<IntPtr, IntPtr, int, int, int, int, void>)f)(b.m_Ptr, il.Pointer, managedStart, bufferStart, count, sizeof(T));
        GC.KeepAlive(il);
        // an IL2CPP array's elements start after its header (object header, bounds, length)
        var from = (T*)IntPtr.Add(il.Pointer, 4 * IntPtr.Size);
        fixed (T* to = data) Buffer.MemoryCopy(from + managedStart, to + managedStart, (long)(data.Length - managedStart) * sizeof(T), (long)count * sizeof(T));
    }
}
