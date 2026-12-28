// Reading IL2CPP collections from their memory. On this game's IL2CPP (Unity 6, full generic sharing) a shared generic
// method that returns a non-blittable struct (Dictionary<ExternalReference, int>'s enumerators, KeyValuePair.Key,
// List<T>[i] ...) comes back through runtime_invoke boxed from garbage. The collections' own fields are fine, so
// keys, values and items are read where they lie and boxed with their real class.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using IL = Il2CppSystem.Collections.Generic;

public static unsafe partial class CoopIl2Cpp
{
    // a type whose values IL2CPP returns badly from shared generic code: a game struct wrapped as a box class
    static readonly ConditionalWeakTable<Type, object> boxes = new();
    internal static bool IsStructBox(Type t)
    {
        if (t.IsValueType || !typeof(Il2CppObjectBase).IsAssignableFrom(t)) return false;
        return (bool)boxes.GetValue(t, ty =>
        {
            for (var b = ty.BaseType; b != null; b = b.BaseType) if (b == typeof(Il2CppSystem.ValueType)) return true;
            return false;
        });
    }

    struct Slot { public int At; public IntPtr Class; public bool Inline; }

    static readonly HashSet<IntPtr> layouts = new();
    // an array's element size. For arrays of shared generic structs IL2CPP reports a pointer's size: the struct's own
    // size is right.
    static int Stride(IntPtr arrayClass, IntPtr element)
    {
        if (!IL2CPP.il2cpp_class_is_valuetype(element)) return IntPtr.Size;
        uint align = 0;
        int size = IL2CPP.il2cpp_class_value_size(element, ref align);
        return size > 0 ? size : IL2CPP.il2cpp_class_array_element_size(arrayClass);
    }
    static int FieldOffset(IntPtr klass, string name, out IntPtr type)
    {
        for (var k = klass; k != IntPtr.Zero; k = IL2CPP.il2cpp_class_get_parent(k))
        {
            var f = IL2CPP.il2cpp_class_get_field_from_name(k, name);
            if (f != IntPtr.Zero) { type = IL2CPP.il2cpp_field_get_type(f); return (int)IL2CPP.il2cpp_field_get_offset(f); }
        }
        type = IntPtr.Zero;
        return -1;
    }
    // a field of a struct element: IL2CPP's offsets count the box header, the element has none
    static Slot ElementField(IntPtr elementClass, string name)
    {
        int off = FieldOffset(elementClass, name, out var type);
        if (off < 0) throw new MissingFieldException(Marshal(IL2CPP.il2cpp_class_get_name(elementClass)), name);
        var cls = IL2CPP.il2cpp_class_from_type(type);
        return new Slot { At = off - 2 * IntPtr.Size, Class = cls, Inline = IL2CPP.il2cpp_class_is_valuetype(cls) };
    }
    static string Marshal(IntPtr s) => System.Runtime.InteropServices.Marshal.PtrToStringAnsi(s);

    // the value of type T stored at p (a field or array element) of IL2CPP class `cls`
    internal static T ReadAt<T>(IntPtr p, IntPtr cls, bool inline)
    {
        if (typeof(T) == typeof(string)) return (T)(object)IL2CPP.Il2CppStringToManaged(*(IntPtr*)p);
        if (typeof(T).IsValueType) return Unsafe.Read<T>((void*)p);   // numbers, enums, blittable structs
        IntPtr obj = inline ? IL2CPP.il2cpp_value_box(cls, p) : *(IntPtr*)p;
        if (obj == IntPtr.Zero) return default;
        if (typeof(T) == typeof(object) || typeof(T) == typeof(Il2CppSystem.Object)) return (T)(object)new Il2CppSystem.Object(obj);
        return (T)Pooled(typeof(T), obj);
    }

    static IntPtr Field(IntPtr obj, string name) { int o = FieldOffset(IL2CPP.il2cpp_object_get_class(obj), name, out _); return o < 0 ? IntPtr.Zero : obj + o; }

    /// A Dictionary's entries, read from its _entries array.
    public static List<KeyValuePair<K, V>> Entries<K, V>(IL.Dictionary<K, V> d)
    {
        var list = new List<KeyValuePair<K, V>>();
        if (d == null) return list;
        var obj = d.Pointer;
        var entriesAt = Field(obj, "_entries");
        var countAt = Field(obj, "_count");
        if (entriesAt == IntPtr.Zero || countAt == IntPtr.Zero) throw new MissingFieldException("Dictionary", "_entries");
        var array = *(IntPtr*)entriesAt;
        int count = *(int*)countAt;
        if (array == IntPtr.Zero || count == 0) return list;
        var arrayClass = IL2CPP.il2cpp_object_get_class(array);
        var entry = IL2CPP.il2cpp_class_get_element_class(arrayClass);
        int stride = Stride(arrayClass, entry);
        var hash = ElementField(entry, "hashCode");
        var key = ElementField(entry, "key");
        var value = ElementField(entry, "value");
        var data = array + 4 * IntPtr.Size;
        if (PatchGuard.Verbose && layouts.Add(entry))
        {
            uint align = 0;
            CoopCompat.Log.LogInfo($"entries of {Marshal(IL2CPP.il2cpp_class_get_name(entry))}: stride {stride}, value size {IL2CPP.il2cpp_class_value_size(entry, ref align)}, hash {hash.At} key {key.At} value {value.At}, count {count}");
        }
        for (int i = 0; i < count; i++)
        {
            var e = data + i * stride;
            if (*(int*)(e + hash.At) < 0) continue;   // a free entry
            list.Add(new KeyValuePair<K, V>(ReadAt<K>(e + key.At, key.Class, key.Inline), ReadAt<V>(e + value.At, value.Class, value.Inline)));
        }
        return list;
    }

    /// A List's items, read from its _items array.
    public static List<T> Items<T>(IL.List<T> l)
    {
        if (l == null) return new List<T>();
        var obj = l.Pointer;
        var itemsAt = Field(obj, "_items");
        var sizeAt = Field(obj, "_size");
        if (itemsAt == IntPtr.Zero || sizeAt == IntPtr.Zero) throw new MissingFieldException("List", "_items");
        var array = *(IntPtr*)itemsAt;
        int size = *(int*)sizeAt;
        if (array == IntPtr.Zero || size == 0) return new List<T>();
        var arrayClass = IL2CPP.il2cpp_object_get_class(array);
        var cls = IL2CPP.il2cpp_class_get_element_class(arrayClass);
        bool inline = IL2CPP.il2cpp_class_is_valuetype(cls);
        int stride = Stride(arrayClass, cls);
        var data = array + 4 * IntPtr.Size;
        var result = new List<T>(size);
        for (int i = 0; i < size; i++) result.Add(ReadAt<T>(data + i * stride, cls, inline));
        return result;
    }
}

public static unsafe partial class CoopIl2Cpp
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, IntPtr> baseCtors = new();
    /// A .NET class deriving from a game class: Il2CppInterop makes its IL2CPP object without running the game class's
    /// constructor, so the fields it fills (collections, defaults) stay empty. This runs the base's own .ctor().
    public static void BaseConstructor(Il2CppObjectBase self)
    {
        if (self is UnityEngine.Object) return;   // made by Unity (AddComponent, Instantiate), never constructed
        var ctor = baseCtors.GetOrAdd(self.GetType(), t =>
        {
            var b = t.BaseType;
            while (b != null && b.Assembly == typeof(CoopIl2Cpp).Assembly) b = b.BaseType;   // the game class
            if (b == null || b == typeof(Il2CppSystem.Object) || b == typeof(Il2CppObjectBase)) return IntPtr.Zero;
            var klass = (IntPtr)typeof(Il2CppClassPointerStore<>).MakeGenericType(b).GetField("NativeClassPtr")!.GetValue(null)!;
            var m = klass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_method_from_name(klass, ".ctor", 0);
            if (m == IntPtr.Zero) CoopCompat.Log.LogWarning($"{t.Name}: {b.Name} has no .ctor() to run");
            return m;
        });
        if (ctor == IntPtr.Zero) return;
        IntPtr exc = IntPtr.Zero;
        IL2CPP.il2cpp_runtime_invoke(ctor, self.Pointer, (void**)0, ref exc);
        if (exc != IntPtr.Zero) throw new Il2CppInterop.Runtime.Il2CppException(exc);
    }
}

// Writing to and reading from IL2CPP collections of game structs without the shared generic methods' struct
// arguments and returns (see the top of this file): the converter's Downcasts pass sends such calls here.
public static unsafe partial class CoopIl2Cpp
{
    /// A HashSet's elements, read from its _slots array.
    public static List<T> Elements<T>(IL.HashSet<T> s)
    {
        var list = new List<T>();
        if (s == null) return list;
        var obj = s.Pointer;
        var slotsAt = Field(obj, "_slots");
        var lastAt = Field(obj, "_lastIndex");
        if (slotsAt == IntPtr.Zero || lastAt == IntPtr.Zero) throw new MissingFieldException("HashSet", "_slots");
        var array = *(IntPtr*)slotsAt;
        int last = *(int*)lastAt;
        if (array == IntPtr.Zero || last == 0) return list;
        var arrayClass = IL2CPP.il2cpp_object_get_class(array);
        var slot = IL2CPP.il2cpp_class_get_element_class(arrayClass);
        int stride = Stride(arrayClass, slot);
        var hash = ElementField(slot, "hashCode");
        var value = ElementField(slot, "value");
        var data = array + 4 * IntPtr.Size;
        for (int i = 0; i < last; i++)
        {
            var e = data + i * stride;
            if (*(int*)(e + hash.At) < 0) continue;
            list.Add(ReadAt<T>(e + value.At, value.Class, value.Inline));
        }
        return list;
    }

    /// A value as an IL2CPP object (boxed for value types).
    public static Il2CppSystem.Object Box<T>(T v)
    {
        switch (v)
        {
            case null: return null;
            case Il2CppObjectBase o: return new Il2CppSystem.Object(o.Pointer);
            case string s: return new Il2CppSystem.Object(IL2CPP.ManagedStringToIl2Cpp(s));
        }
        var klass = Il2CppClassPointerStore<T>.NativeClassPtr;
        if (klass == IntPtr.Zero) throw new InvalidOperationException($"No IL2CPP class for {typeof(T)}.");
        var copy = v;
        return new Il2CppSystem.Object(IL2CPP.il2cpp_value_box(klass, (IntPtr)Unsafe.AsPointer(ref copy)));
    }
    /// An IL2CPP object as T (unboxed for value types).
    public static T Unbox<T>(Il2CppSystem.Object o)
    {
        if (o == null) return default;
        if (typeof(T) == typeof(string)) return (T)(object)IL2CPP.Il2CppStringToManaged(o.Pointer);
        if (typeof(T).IsValueType) return Unsafe.Read<T>((void*)IL2CPP.il2cpp_object_unbox(o.Pointer));
        return (T)Pooled(typeof(T), o.Pointer);
    }

    static Il2CppSystem.Collections.IDictionary Plain<K, V>(IL.Dictionary<K, V> d) => d.Cast<Il2CppSystem.Collections.IDictionary>();
    public static bool DictRemove<K, V>(IL.Dictionary<K, V> d, K key) { int n = d.Count; Plain(d).Remove(Box(key)); return d.Count != n; }
    public static void DictAdd<K, V>(IL.Dictionary<K, V> d, K key, V value) => Plain(d).Add(Box(key), Box(value));
    public static void DictSet<K, V>(IL.Dictionary<K, V> d, K key, V value) => Plain(d)[Box(key)] = Box(value);
    public static bool DictContains<K, V>(IL.Dictionary<K, V> d, K key) => Plain(d).Contains(Box(key));
    public static V DictGet<K, V>(IL.Dictionary<K, V> d, K key)
    {
        if (!DictContains(d, key)) throw new KeyNotFoundException();
        return Unbox<V>(Plain(d)[Box(key)]);
    }
    public static bool DictTryGet<K, V>(IL.Dictionary<K, V> d, K key, out V value)
    {
        if (!DictContains(d, key)) { value = default; return false; }
        value = Unbox<V>(Plain(d)[Box(key)]);
        return true;
    }

    public static void ListAdd<T>(IL.List<T> l, T item) => l.Cast<Il2CppSystem.Collections.IList>().Add(Box(item));
    public static T Item<T>(IL.List<T> l, int index) => IsStructBox(typeof(T)) ? Items(l)[index] : l[index];

    // a HashSet's own set operations take a sequence (a reference), never a struct
    static IL.IEnumerable<T> One<T>(T item)
    {
        var l = new IL.List<T>();
        ListAdd(l, item);
        return l.Cast<IL.IEnumerable<T>>();
    }
    public static bool SetAdd<T>(IL.HashSet<T> s, T item) { int n = s.Count; s.UnionWith(One(item)); return s.Count != n; }
    public static bool SetRemove<T>(IL.HashSet<T> s, T item) { int n = s.Count; s.ExceptWith(One(item)); return s.Count != n; }
    public static bool SetContains<T>(IL.HashSet<T> s, T item) => s.Overlaps(One(item));
}

public static partial class CoopIl2Cpp
{
    /// A method by its exact parameter types, without the reflection binder: Mono aborts while the binder weighs an
    /// Il2CppInterop `params` overload (EventTracker.Track). Looks in the type, then its bases, like AccessTools.
    public static System.Reflection.MethodInfo Overload(Type type, string name, Type[] parameters)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
        for (var t = type; t != null; t = t.BaseType)
            foreach (var m in t.GetMethods(flags))
            {
                if (m.Name != name) continue;
                var ps = m.GetParameters();
                if (ps.Length != parameters.Length) continue;
                bool same = true;
                for (int i = 0; i < ps.Length && same; i++) same = ps[i].ParameterType == parameters[i];
                if (same) return m;
            }
        CoopCompat.Log.LogWarning($"{type.Name}.{name}({string.Join(", ", System.Linq.Enumerable.Select(parameters, p => p.Name))}) not found");
        return null;
    }
}
