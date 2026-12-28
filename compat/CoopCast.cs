// Downcasts between IL2CPP wrapper types (written by the converter's Downcasts pass). A wrapper is made for the static
// type a call returned, so a plain C# cast to a derived wrapper fails; IL2CPP knows the object's real class.
using System;
using System.Collections;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes;

public static class CoopCast
{
    public static T To<T>(object o) where T : Il2CppObjectBase
    {
        if (o == null) return null;
        if (o is T t) return t;
        if (o is Il2CppObjectBase b)
            return b.TryCast<T>() ?? throw new InvalidCastException($"{b.GetType().Name} is not a {typeof(T).Name}.");
        return (T)o; // throws the usual exception
    }

    public static T As<T>(object o) where T : Il2CppObjectBase
    {
        if (o == null) return null;
        if (o is T t) return t;
        if (o is Il2CppObjectBase b && b.Pointer != IntPtr.Zero) return b.TryCast<T>();
        return null;
    }

    public static IEnumerable<T> OfType<T>(IEnumerable source) where T : Il2CppObjectBase
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        foreach (var o in source) if (As<T>(o) is { } t) yield return t;
    }
}
