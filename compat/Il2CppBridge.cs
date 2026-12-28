// Bridges between the .NET collections, delegates and objects RETUBED-Coop uses and the IL2CPP ones the Quest's
// wrappers take. The converter's Fix pass (convert/Passes/Fix.cs) inserts these where the compiler reports a mismatch.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using IL = Il2CppSystem.Collections.Generic;

public static partial class CoopIl2Cpp
{
    // --- IL2CPP collections -> .NET sequences (LINQ, foreach) ---
    public static IEnumerable<T> Managed<T>(IL.List<T> l)
    {
        if (IsStructBox(typeof(T))) { foreach (var t in Items(l)) yield return t; yield break; }   // see Il2CppNative.cs
        if (l == null) yield break;
        for (int i = 0; i < l.Count; i++) yield return l[i];
    }
    public static IEnumerable<T> Managed<T>(IL.IReadOnlyList<T> l) => Managed(l.Cast<IL.IEnumerable<T>>());
    public static IEnumerable<T> Managed<T>(IL.IList<T> l) => Managed(l.Cast<IL.IEnumerable<T>>());
    public static IEnumerable<T> Managed<T>(IL.ICollection<T> l) => Managed(l.Cast<IL.IEnumerable<T>>());
    public static IEnumerable<T> Managed<T>(IL.IReadOnlyCollection<T> l) => Managed(l.Cast<IL.IEnumerable<T>>());
    public static IEnumerable<T> Managed<T>(IL.HashSet<T> s) => IsStructBox(typeof(T)) ? Elements(s) : Managed(s?.Cast<IL.IEnumerable<T>>());
    public static IEnumerable<T> Managed<T>(IL.Queue<T> s) => Managed(s?.Cast<IL.IEnumerable<T>>());
    public static IEnumerable<T> Managed<T>(IL.Dictionary<T, object>.KeyCollection s) => Managed(s?.Cast<IL.IEnumerable<T>>());
    // dictionaries are read from their entries (Il2CppNative.cs): the pairs are .NET ones
    public static IEnumerable<KeyValuePair<K, V>> Managed<K, V>(IL.Dictionary<K, V> d) => Entries(d);
    public static IEnumerable<K> Managed<K, V>(IL.Dictionary<K, V>.KeyCollection s) => s == null ? Array.Empty<K>() : System.Linq.Enumerable.Select(Entries(Owner<K, V>(s)), p => p.Key);
    public static IEnumerable<V> Managed<K, V>(IL.Dictionary<K, V>.ValueCollection s) => s == null ? Array.Empty<V>() : System.Linq.Enumerable.Select(Entries(Owner<K, V>(s)), p => p.Value);
    static unsafe IL.Dictionary<K, V> Owner<K, V>(Il2CppObjectBase collection)
    {
        var at = Field(collection.Pointer, "_dictionary");
        var d = at == IntPtr.Zero ? IntPtr.Zero : *(IntPtr*)at;
        return d == IntPtr.Zero ? null : new IL.Dictionary<K, V>(d);
    }
    public static IEnumerable<T> Managed<T>(IL.IEnumerable<T> e)
    {
        if (e == null) yield break;
        var en = e.GetEnumerator();
        var plain = en.Cast<Il2CppSystem.Collections.IEnumerator>();
        while (plain.MoveNext()) yield return en.Current;
    }
    public static IEnumerable<T> Managed<T>(Il2CppArrayBase<T> a) => a;

    // --- .NET sequences -> IL2CPP collections ---
    public static IL.List<T> ToIl2CppList<T>(IEnumerable<T> e)
    {
        var l = new IL.List<T>();
        bool box = IsStructBox(typeof(T));   // game structs go in through IList (see Il2CppNative.cs)
        if (e != null) foreach (var x in e) if (box) ListAdd(l, x); else l.Add(x);
        return l;
    }
    public static IL.IEnumerable<T> ToIl2CppEnumerable<T>(IEnumerable<T> e) => ToIl2CppList(e).Cast<IL.IEnumerable<T>>();
    public static IL.IReadOnlyList<T> ToIl2CppReadOnlyList<T>(IEnumerable<T> e) => ToIl2CppList(e).Cast<IL.IReadOnlyList<T>>();
    public static IL.HashSet<T> ToIl2CppHashSet<T>(IEnumerable<T> e)
    {
        var s = new IL.HashSet<T>();
        if (e == null) return s;
        if (IsStructBox(typeof(T))) { s.UnionWith(ToIl2CppList(e).Cast<IL.IEnumerable<T>>()); return s; }
        foreach (var x in e) s.Add(x);
        return s;
    }
    public static IL.IEnumerable<T> AsIl2CppEnumerable<T>(IL.HashSet<T> s) => s.Cast<IL.IEnumerable<T>>();
    public static IL.IEnumerable<T> AsIl2CppEnumerable<T>(IL.List<T> s) => s.Cast<IL.IEnumerable<T>>();
    // for `il2cpp ?? managed`: null stays null
    public static List<T> ToManagedListOrNull<T>(IL.List<T> l) => l == null ? null : ToManagedList(l);
    public static IEnumerable<T> ManagedOrNull<T>(IL.List<T> l) => l == null ? null : Managed(l);
    public static IEnumerable<T> ManagedOrNull<T>(IL.IEnumerable<T> l) => l == null ? null : Managed(l);
    public static IEnumerable<T> ManagedOrNull<T>(IL.HashSet<T> l) => l == null ? null : Managed(l);
    public static List<T> ToManagedList<T>(IL.List<T> l)
    {
        if (IsStructBox(typeof(T))) return Items(l);
        var r = new List<T>();
        if (l != null) for (int i = 0; i < l.Count; i++) r.Add(l[i]);
        return r;
    }

    // --- objects ---  (the wrappers' number structs are their one value, with a read-only field)
    public static Il2CppSystem.Object Box(object o) => o switch
    {
        null => null,
        Il2CppSystem.Object x => x,
        string s => (Il2CppSystem.String)s,
        int i => System.Runtime.CompilerServices.Unsafe.As<int, Il2CppSystem.Int32>(ref i).BoxIl2CppObject(),
        float f => System.Runtime.CompilerServices.Unsafe.As<float, Il2CppSystem.Single>(ref f).BoxIl2CppObject(),
        bool b => System.Runtime.CompilerServices.Unsafe.As<bool, Il2CppSystem.Boolean>(ref b).BoxIl2CppObject(),
        long l => System.Runtime.CompilerServices.Unsafe.As<long, Il2CppSystem.Int64>(ref l).BoxIl2CppObject(),
        double d => System.Runtime.CompilerServices.Unsafe.As<double, Il2CppSystem.Double>(ref d).BoxIl2CppObject(),
        _ => throw new InvalidCastException($"no IL2CPP form of {o.GetType()}")
    };
    public static IEnumerable<T> Managed<T>(Il2CppSystem.Collections.ObjectModel.ReadOnlyCollection<T> c) { if (c == null) yield break; for (int i = 0; i < c.Count; i++) yield return c[i]; }
    /// FMOD parameter lists: (name, value)[] -> the game's IL2CPP ValueTuple array
    // (string, float)[] for the game (FMOD parameters in SoundParams). The game's ValueTuple<string, float> is a struct,
    // so its array holds the tuples themselves (a string pointer and a float each), not pointers to boxes: writing
    // boxes there (what Il2CppReferenceArray's indexer does) made the game read a box as the parameter name and crash.
    static IntPtr tupleClass;
    static int tupleSize, nameAt, valueAt;
    public static unsafe Il2CppReferenceArray<Il2CppSystem.ValueTuple<string, float>> Tuples((string, float)[] a)
    {
        if (a == null) return null;
        if (tupleClass == IntPtr.Zero)
        {
            var k = Il2CppClassPointerStore<Il2CppSystem.ValueTuple<string, float>>.NativeClassPtr;
            uint align = 0;
            tupleSize = IL2CPP.il2cpp_class_value_size(k, ref align);
            // a field's offset counts the object header a box has; inside an array there is none
            int header = 2 * IntPtr.Size;
            nameAt = (int)IL2CPP.il2cpp_field_get_offset(IL2CPP.il2cpp_class_get_field_from_name(k, "Item1")) - header;
            valueAt = (int)IL2CPP.il2cpp_field_get_offset(IL2CPP.il2cpp_class_get_field_from_name(k, "Item2")) - header;
            tupleClass = k;
        }
        IntPtr array = IL2CPP.il2cpp_array_new(tupleClass, (ulong)a.Length);
        byte* data = (byte*)array + 4 * IntPtr.Size;     // after klass, monitor, bounds, max_length
        for (int i = 0; i < a.Length; i++)
        {
            byte* at = data + i * tupleSize;
            IL2CPP.il2cpp_gc_wbarrier_set_field(array, (IntPtr)(at + nameAt), IL2CPP.ManagedStringToIl2Cpp(a[i].Item1));
            *(float*)(at + valueAt) = a[i].Item2;
        }
        return new Il2CppReferenceArray<Il2CppSystem.ValueTuple<string, float>>(array);
    }
    // The tuples in such an array, read back (for the check below and for debugging).
    public static unsafe (string, float)[] ReadTuples(IntPtr array)
    {
        if (array == IntPtr.Zero || tupleClass == IntPtr.Zero) return null;
        long n = *(long*)((byte*)array + 3 * IntPtr.Size);
        var r = new (string, float)[n];
        byte* data = (byte*)array + 4 * IntPtr.Size;
        for (long i = 0; i < n; i++)
            r[i] = (IL2CPP.Il2CppStringToManaged(*(IntPtr*)(data + i * tupleSize + nameAt)), *(float*)(data + i * tupleSize + valueAt));
        return r;
    }
    public static Il2CppReferenceArray<Il2CppSystem.Object> Objects(object[] a)
    {
        if (a == null) return null;
        var r = new Il2CppReferenceArray<Il2CppSystem.Object>((long)a.Length);
        for (int i = 0; i < a.Length; i++) r[i] = Box(a[i]);
        return r;
    }
    /// An asset the mod made, kept through scene changes until the mod destroys it (see convert/Passes/Keep.cs).
    public static T Keep<T>(T asset) where T : UnityEngine.Object
    {
        if (asset) asset.hideFlags |= UnityEngine.HideFlags.DontUnloadUnusedAsset;
        return asset;
    }
    public static Il2CppSystem.Exception Exception(System.Exception e) => e == null ? null : new Il2CppSystem.Exception(e.ToString());

    /// `using` for IL2CPP types that implement IDisposable on the game side.
    public static IDisposable Disposer(Il2CppObjectBase o) => new Disposing(o);
    public static IDisposable Disposer<T>(T o) where T : struct => new BoxedDisposing(() => typeof(T).GetMethod("Dispose", Type.EmptyTypes)?.Invoke(o, null));
    public static IDisposable Hold<T>(T o, out T held) { held = o; return o is Il2CppObjectBase b ? Disposer(b) : o is IDisposable d ? d : new BoxedDisposing(() => typeof(T).GetMethod("Dispose", Type.EmptyTypes)?.Invoke(o, null)); }
    sealed class BoxedDisposing(Action dispose) : IDisposable { public void Dispose() => dispose(); }
    sealed class Disposing(Il2CppObjectBase o) : IDisposable
    {
        public void Dispose() => o?.TryCast<Il2CppSystem.IDisposable>()?.Dispose();
    }
}

/// Game value types are boxes in the wrappers; these compare them by value (the game's own Equals / GetHashCode).
public static partial class CoopIl2Cpp
{
    public static bool Same(Il2CppSystem.Object a, Il2CppSystem.Object b) =>
        a is null ? b is null : b is not null && (a.Pointer == b.Pointer || a.Equals(b));

    /// Game objects by their IL2CPP object (a wrapper is made per read; the IL2CPP heap doesn't move objects).
    public sealed class Identity<T> : IEqualityComparer<T> where T : Il2CppObjectBase
    {
        public static readonly Identity<T> Instance = new();
        public bool Equals(T x, T y) => x is null ? y is null : y is not null && x.Pointer == y.Pointer;
        public int GetHashCode(T x) => x is null ? 0 : x.Pointer.GetHashCode();
    }
    static bool Match<T>(T a, T b) => a is Il2CppSystem.Object x && b is Il2CppSystem.Object y && IsStructBox(typeof(T)) ? Same(x, y)
        : a is Il2CppObjectBase p ? b is Il2CppObjectBase q && p.Pointer == q.Pointer : b is null;
    public static int ListIndexOf<T>(List<T> l, T item) { for (int i = 0; i < l.Count; i++) if (Match(l[i], item)) return i; return -1; }
    public static bool ListContains<T>(List<T> l, T item) => ListIndexOf(l, item) >= 0;
    public static bool ListRemove<T>(List<T> l, T item) { int i = ListIndexOf(l, item); if (i < 0) return false; l.RemoveAt(i); return true; }
    // IL2CPP lists compare IL2CPP objects themselves; struct elements are read natively (see Il2CppNative.cs)
    public static int ListIndexOf<T>(IL.List<T> l, T item)
    {
        if (!IsStructBox(typeof(T))) return l.IndexOf(item);
        var items = Items(l);
        for (int i = 0; i < items.Count; i++) if (Match(items[i], item)) return i;
        return -1;
    }
    public static bool ListContains<T>(IL.List<T> l, T item) => ListIndexOf(l, item) >= 0;
    public static bool ListRemove<T>(IL.List<T> l, T item) { int i = ListIndexOf(l, item); if (i < 0) return false; l.RemoveAt(i); return true; }

    public sealed class ValueEquality<T> : IEqualityComparer<T> where T : Il2CppSystem.Object
    {
        public static readonly ValueEquality<T> Instance = new();
        public bool Equals(T x, T y) => Same(x, y);
        public int GetHashCode(T x) => x is null ? 0 : ((Il2CppSystem.Object)x).GetHashCode();
    }
}

/// .NET delegates -> IL2CPP delegates. The same .NET delegate gives the same IL2CPP one, so `-=` removes what `+=`
/// added (a fresh IL2CPP delegate per call would never compare equal).
public static class CoopDelegates
{
    // per target object (weak, so handlers of destroyed objects go away), then per (method, IL2CPP delegate type)
    static readonly ConditionalWeakTable<object, Dictionary<(System.Reflection.MethodInfo, Type), Il2CppObjectBase>> byTarget = new();
    static readonly Dictionary<(System.Reflection.MethodInfo, Type), Il2CppObjectBase> statics = new();

    public static T Of<T>(Delegate d) where T : Il2CppObjectBase
    {
        if (d == null) return null;
        var key = (d.Method, typeof(T));
        var map = d.Target == null ? statics : byTarget.GetOrCreateValue(d.Target);
        lock (map)
        {
            if (!map.TryGetValue(key, out var v)) map[key] = v = Convert<T>(d);
            return (T)v;
        }
    }

    static T Convert<T>(Delegate d) where T : Il2CppObjectBase
    {
        var ps = d.Method.GetParameters();
        if (ps.Length == 1 && d.Method.ReturnType == typeof(void) && CoopIl2Cpp.IsStructBox(ps[0].ParameterType))
            return ByPointer<T>(d, ps[0].ParameterType);
        return DelegateSupport.ConvertDelegate<T>(d);
    }

    /// An IL2CPP delegate taking one game struct that Il2CppInterop can't convert (it isn't blittable). A struct over
    /// 16 bytes is passed by address on arm64, and shared generic code passes any struct by address: the delegate is
    /// made as an Action<IntPtr> and given T's class, and each call boxes a copy of the struct for the handler.
    static T ByPointer<T>(Delegate d, Type structType) where T : Il2CppObjectBase
    {
        var klass = (IntPtr)typeof(Il2CppClassPointerStore<>).MakeGenericType(structType).GetField("NativeClassPtr")!.GetValue(null)!;
        uint align = 0;
        int size = IL2CPP.il2cpp_class_value_size(klass, ref align);
        if (size <= 16) throw new NotSupportedException($"{structType.Name} ({size} bytes) is passed in registers: no delegate for it.");
        var make = structType.GetConstructor(new[] { typeof(IntPtr) })!;
        Action<IntPtr> raw = p =>
        {
            try { d.DynamicInvoke(make.Invoke(new object[] { IL2CPP.il2cpp_value_box(klass, p) })); }
            catch (Exception e) { CoopCompat.Log.LogError(e.InnerException ?? e); }
        };
        var inner = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<IntPtr>>(raw);
        var target = Il2CppClassPointerStore<T>.NativeClassPtr;
        if (target == IntPtr.Zero) throw new InvalidOperationException($"No IL2CPP class for {typeof(T)}.");
        unsafe { *(IntPtr*)inner.Pointer = target; }   // the object's class: the game's delegate type
        return (T)Activator.CreateInstance(typeof(T), inner.Pointer)!;
    }
}
