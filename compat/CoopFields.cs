// Reflection on the game's fields. On the PC, AccessTools.Field(typeof(Door), "secLocks") finds the game's private
// field. On the Quest the game's classes are Il2CppInterop wrappers: each IL2CPP field is a public *property* of
// the same name there (names that aren't C# identifiers come out with '_' in their place), so the lookup finds
// nothing. The converter's Fields pass sends the mod's lookups here:
//   AccessTools.Field / DeclaredField, Type.GetField  ->  CoopFields.Field / DeclaredField
//        a real field when there is one (the mod's own types, the wrappers' structs), otherwise a FieldInfo that
//        reads and writes the wrapper's property, so GetValue / SetValue / FieldType keep working
//   AccessTools.FieldRefAccess<T,F>(name)  ->  new CoopFieldRef<T,F>(name)   (a wrapper property has no address:
//        r(o) reads become r.Get(o), r(o) = v becomes r.Set(o, v))
//   traverse.Field(name)  ->  CoopFields.Field(traverse, name)   (the property when there is no field)
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;

public static class CoopFields
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly ConcurrentDictionary<(Type, string, bool), FieldInfo> cache = new();

    public static FieldInfo Field(Type type, string name) => Find(type, name, false);
    public static FieldInfo DeclaredField(Type type, string name) => Find(type, name, true);

    static FieldInfo Find(Type type, string name, bool declared)
    {
        if (type == null || name == null) return null;
        return cache.GetOrAdd((type, name, declared), k =>
        {
            var real = declared ? AccessTools.DeclaredField(k.Item1, k.Item2) : AccessTools.Field(k.Item1, k.Item2);
            if (real != null) return real;
            var p = Property(k.Item1, k.Item2, declared);
            if (p != null) return new PropertyField(p);
            CoopCompat.Log?.LogWarning($"no field {k.Item1.FullName}.{k.Item2}");
            return null;
        });
    }

    /// The wrapper property standing for an IL2CPP field.
    internal static PropertyInfo Property(Type type, string name, bool declared = false)
    {
        if (!IsGame(type)) return null;
        string mangled = Regex.Replace(name, "[^A-Za-z0-9_]", "_");
        for (var t = type; t != null && t != typeof(Il2CppObjectBase); t = declared ? null : t.BaseType)
        {
            var p = t.GetProperty(name, All | BindingFlags.DeclaredOnly) ?? (mangled != name ? t.GetProperty(mangled, All | BindingFlags.DeclaredOnly) : null);
            if (p != null && p.GetIndexParameters().Length == 0) return p;
        }
        return null;
    }
    static bool IsGame(Type t) => typeof(Il2CppObjectBase).IsAssignableFrom(t) || t.Namespace?.StartsWith("Il2Cpp") == true || t.Namespace?.StartsWith("Unity") == true;

    public static Traverse Field(Traverse t, string name)
    {
        var f = t.Field(name);
        if (f.FieldExists()) return f;
        var p = Property(t.GetValue()?.GetType(), name);
        return p != null ? t.Property(p.Name) : f;
    }
    public static Traverse<T> Field<T>(Traverse t, string name)
    {
        if (t.Field(name).FieldExists()) return t.Field<T>(name);
        var p = Property(t.GetValue()?.GetType(), name);
        if (p == null) return t.Field<T>(name);
        // The mod reads T[]; the wrapper's property is an IL2CPP array: hand back a .NET copy (reading only).
        if (typeof(T).IsArray && !typeof(T).IsAssignableFrom(p.PropertyType))
        {
            var v = t.Property(p.Name).GetValue();
            object copy = v is System.Collections.IEnumerable items ? ArrayOf(items, typeof(T).GetElementType()) : null;
            return new Traverse<T>(Traverse.Create(copy));
        }
        return t.Property<T>(p.Name);
    }

    static Array ArrayOf(System.Collections.IEnumerable items, Type element)
    {
        var list = new System.Collections.ArrayList();
        foreach (var item in items) list.Add(item);
        var array = Array.CreateInstance(element, list.Count);
        list.CopyTo(array);
        return array;
    }

    /// A wrapper property, looking like the field it stands for.
    internal sealed class PropertyField(PropertyInfo p) : FieldInfo
    {
        internal PropertyInfo Property => p;
        readonly MethodInfo get = p.GetGetMethod(true), set = p.GetSetMethod(true);
        // The mod reads and writes these as the PC's fields: arrays are .NET arrays (T[]), the wrapper's are IL2CPP ones.
        readonly Type element = ElementOf(p.PropertyType);
        public override object GetValue(object obj)
        {
            var v = get?.Invoke(get.IsStatic ? null : obj, null);
            if (element == null || v == null || v is Array) return v;
            var items = ((System.Collections.IEnumerable)v).Cast<object>().ToList();
            var a = Array.CreateInstance(element, items.Count);
            for (int i = 0; i < items.Count; i++) a.SetValue(items[i], i);
            return a;
        }
        public override void SetValue(object obj, object value, BindingFlags invokeAttr, Binder binder, CultureInfo culture)
        {
            if (set == null) throw new FieldAccessException($"{p.DeclaringType?.Name}.{p.Name} can't be written on the Quest");
            if (element != null && value is Array a)
            {
                var typed = a.GetType().GetElementType() == element ? a : Array.CreateInstance(element, a.Length);
                if (typed != a) for (int i = 0; i < a.Length; i++) typed.SetValue(a.GetValue(i), i);
                value = Activator.CreateInstance(p.PropertyType, new object[] { typed });
            }
            set.Invoke(set.IsStatic ? null : obj, invokeAttr, binder, new[] { value }, culture);
        }
        // Il2CppReferenceArray<T> / Il2CppStructArray<T> / Il2CppStringArray -> T
        static Type ElementOf(Type t)
        {
            for (var b = t; b != null && b != typeof(object); b = b.BaseType)
                if (b.IsGenericType && b.GetGenericTypeDefinition().Name == "Il2CppArrayBase`1") return b.GetGenericArguments()[0];
            return null;
        }
        public override FieldAttributes Attributes =>
            FieldAttributes.Public | ((get ?? set)?.IsStatic == true ? FieldAttributes.Static : 0) | (set == null ? FieldAttributes.InitOnly : 0);
        public override RuntimeFieldHandle FieldHandle => throw new NotSupportedException("an IL2CPP field has no .NET handle");
        public override Type FieldType => element != null ? element.MakeArrayType() : p.PropertyType;
        public override Type DeclaringType => p.DeclaringType;
        public override string Name => p.Name;
        public override Type ReflectedType => p.ReflectedType;
        public override object[] GetCustomAttributes(bool inherit) => p.GetCustomAttributes(inherit);
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => p.GetCustomAttributes(attributeType, inherit);
        public override bool IsDefined(Type attributeType, bool inherit) => p.IsDefined(attributeType, inherit);
        public override string ToString() => $"{FieldType.Name} {Name} (IL2CPP property)";
    }
}

/// AccessTools.FieldRef<T,F> for the Quest: Get / Set instead of a ref.
public sealed class CoopFieldRef<T, F>
{
    readonly Func<T, F> get;
    readonly Action<T, F> set;
    readonly string name;

    public CoopFieldRef(string name) : this(CoopFields.Field(typeof(T), name), name) { }
    public CoopFieldRef(FieldInfo field) : this(field, field?.Name) { }
    CoopFieldRef(FieldInfo field, string name)
    {
        this.name = name;
        if (field == null) { get = _ => throw new MissingFieldException(typeof(T).Name, name); set = (_, _) => throw new MissingFieldException(typeof(T).Name, name); return; }
        // the wrapper property's accessors as typed delegates where they fit (fast), reflection otherwise
        var p = (field as CoopFields.PropertyField)?.Property;
        if (p != null && typeof(F).IsArray && !typeof(F).IsAssignableFrom(p.PropertyType))
        {
            // the game's array (Il2CppReferenceArray<E> ...) where the mod wants E[]: copy across
            var element = typeof(F).GetElementType();
            get = o => p.GetValue(o) is System.Collections.IEnumerable items ? (F)(object)ToArray(items, element) : default;
            set = (o, v) => p.SetValue(o, v == null ? null : Activator.CreateInstance(p.PropertyType, new object[] { v }));
        }
        else if (p != null)
        {
            get = Make<Func<T, F>>(p.GetGetMethod(true)) ?? (o => (F)p.GetValue(o));
            set = Make<Action<T, F>>(p.GetSetMethod(true)) ?? ((o, v) => p.SetValue(o, v));
        }
        else
        {
            get = o => (F)field.GetValue(o);
            set = (o, v) => field.SetValue(o, v);
        }
    }
    static D Make<D>(MethodInfo m) where D : Delegate
    {
        if (m == null || m.IsStatic) return null;
        try { return (D)Delegate.CreateDelegate(typeof(D), m); } catch { return null; }
    }

    static Array ToArray(System.Collections.IEnumerable items, Type element)
    {
        var list = new System.Collections.ArrayList();
        foreach (var item in items) list.Add(item);
        var array = Array.CreateInstance(element, list.Count);
        list.CopyTo(array);
        return array;
    }

    public F Get(T instance) => get(instance);
    public void Set(T instance, F value) => set(instance, value);
    public override string ToString() => $"{typeof(T).Name}.{name}";
}

/// AccessTools.StaticFieldRefAccess for the Quest.
public sealed class CoopStaticFieldRef<F>(FieldInfo field)
{
    public F Get() => (F)field.GetValue(null);
    public void Set(F value) => field.SetValue(null, value);
}
