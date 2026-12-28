// What GuideShirt and MirrorClothes need from the game's content tables and objects on the Quest.
// Upstream reflects over .NET fields; in the IL2CPP wrappers the game's fields are properties,
// its dictionaries and lists are IL2CPP collections, and its structs are boxes made natively.
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;

public static class CoopContent
{
    const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// The wrapper of `o` as `type` (the game hands out base-class wrappers, e.g. ItemDefProperty for an ItemWearableDef).
    public static object As(object o, Type type)
    {
        if (o == null || type.IsInstanceOfType(o)) return o;
        if (o is Il2CppObjectBase b) return Activator.CreateInstance(type, b.Pointer);
        throw new InvalidCastException($"{o.GetType().Name} as {type.Name}");
    }

    /// Copies the game's own instance fields of `type` and its bases (up to `stop`) from one object to another, shallowly.
    public static int CopyFields(object from, object to, Type type, Type stop, string[] except)
    {
        from = As(from, type);
        to = As(to, type);
        int copied = 0;
        for (; type != null && type != stop && type != typeof(Il2CppObjectBase); type = type.BaseType)
            foreach (var native in type.GetFields(Statics))
            {
                if (!native.Name.StartsWith("NativeFieldInfoPtr_")) continue;
                string name = native.Name.Substring("NativeFieldInfoPtr_".Length);
                if (name.Contains("k__BackingField") || except.Contains(name)) continue;
                var p = type.GetProperty(name, Members);
                if (p?.GetMethod == null || p.GetMethod.IsStatic || p.SetMethod == null) continue;
                p.SetValue(to, p.GetValue(from));
                copied++;
            }
        return copied;
    }

    /// A new, zeroed object of a game class or struct (the box), without running a constructor.
    public static object New(Type type)
    {
        var store = typeof(Il2CppClassPointerStore<>).MakeGenericType(type);
        var klass = (IntPtr)store.GetField("NativeClassPtr", BindingFlags.Static | BindingFlags.Public).GetValue(null);
        if (klass == IntPtr.Zero) throw new TypeLoadException("no IL2CPP class for " + type);
        IL2CPP.il2cpp_runtime_class_init(klass);
        return Activator.CreateInstance(type, IL2CPP.il2cpp_object_new(klass));
    }
    public static T New<T>() where T : Il2CppObjectBase => (T)New(typeof(T));

    /// The items of a game collection (IL2CPP List, array) or a .NET one; null for anything else.
    public static IEnumerable Items(object o)
    {
        if (o == null || o is string) return null;
        if (o is IEnumerable e) return e;
        var t = o.GetType();
        var count = t.GetProperty("Count");
        var item = t.GetMethod("get_Item", new[] { typeof(int) });
        return count != null && item != null ? ListItems(o, count, item) : null;
    }
    static IEnumerable ListItems(object list, PropertyInfo count, MethodInfo item)
    {
        int n = (int)count.GetValue(list);
        for (int i = 0; i < n; i++) yield return item.Invoke(list, new object[] { i });
    }
}
