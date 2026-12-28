// More bridges between the mod's .NET code and IL2CPP objects.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using IL = Il2CppSystem.Collections.Generic;

public static partial class CoopIl2Cpp
{
    // --- an IL2CPP object as the .NET code expects to see it ---
    // The game's untyped event data (EventTracker's source, object[] data) arrive as Il2CppSystem.Object. The mod
    // tests them with `is Conversation c`, `is ExternalReference<NPCIdentity> r`, `is string s`: those need the
    // object's own wrapper type (or the unboxed struct / string / number), found here from its IL2CPP class.
    public static object Typed(Il2CppSystem.Object o)
    {
        if (o == null) return null;
        var t = WrapperOf(o);
        if (t == null) return o;
        if (t == typeof(string)) return IL2CPP.Il2CppStringToManaged(o.Pointer);
        if (t.IsPrimitive || t.IsEnum)
        {
            unsafe
            {
                var data = IL2CPP.il2cpp_object_unbox(o.Pointer);
                var u = t.IsEnum ? Enum.GetUnderlyingType(t) : t;
                object v = Type.GetTypeCode(u) switch
                {
                    TypeCode.Boolean => *(byte*)data != 0, TypeCode.Byte => *(byte*)data, TypeCode.SByte => *(sbyte*)data,
                    TypeCode.Int16 => *(short*)data, TypeCode.UInt16 => *(ushort*)data, TypeCode.Int32 => *(int*)data,
                    TypeCode.UInt32 => *(uint*)data, TypeCode.Int64 => *(long*)data, TypeCode.UInt64 => *(ulong*)data,
                    TypeCode.Single => *(float*)data, TypeCode.Double => *(double*)data, TypeCode.Char => *(char*)data, _ => null
                };
                return v == null ? o : t.IsEnum ? Enum.ToObject(t, v) : v;
            }
        }
        if (t.IsValueType)   // a game struct: its wrapper struct, read from the box
            return typeof(Il2CppObjectBase).GetMethod(nameof(Il2CppObjectBase.Unbox))!.MakeGenericMethod(t).Invoke(o, null);
        if (t.IsInstanceOfType(o)) return o;
        return Pooled(t, o.Pointer);
    }
    // the wrapper Il2CppInterop keeps for this object (the same .NET object each time while it lives)
    static readonly ConcurrentDictionary<Type, Func<IntPtr, object>> pool = new();
    static object Pooled(Type t, IntPtr p) => pool.GetOrAdd(t, type =>
    {
        var get = typeof(Il2CppInterop.Runtime.Runtime.Il2CppObjectPool).GetMethod("Get")!.MakeGenericMethod(type);
        return ptr => get.Invoke(null, new object[] { ptr });
    })(p);
    public static object[] Typed(Il2CppReferenceArray<Il2CppSystem.Object> a) => a == null ? null : a.Select(Typed).ToArray();

    static readonly ConcurrentDictionary<IntPtr, Type> wrappers = new();
    static Type WrapperOf(Il2CppSystem.Object o) => wrappers.GetOrAdd(IL2CPP.il2cpp_object_get_class(o.Pointer), _ =>
    {
        try { return Resolve(o.GetIl2CppType()); } catch { return null; }
    });
    // an IL2CPP type -> the .NET type standing for it (System.String -> string, Footlong.X -> Il2CppFootlong.X ...)
    static Type Resolve(Il2CppSystem.Type t)
    {
        if (t == null) return null;
        if (t.IsGenericType && !t.IsGenericTypeDefinition)
        {
            var def = Resolve(t.GetGenericTypeDefinition());
            var args = t.GetGenericArguments().Select(Resolve).ToArray();
            return def == null || args.Any(a => a == null) ? null : def.MakeGenericType(args);
        }
        var name = t.FullName;
        if (t.IsPrimitive || name == "System.String" || name == "System.Decimal") return Type.GetType(name);
        if (t.IsEnum && name.StartsWith("System.")) return Type.GetType(name);
        foreach (var candidate in new[] { name, "Il2Cpp" + name, name.StartsWith("System.") ? "Il2Cpp" + name : null })
        {
            if (candidate == null) continue;
            var dotnet = candidate;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!asm.GetName().Name.StartsWith("Il2Cpp") && !asm.GetName().Name.StartsWith("Unity")) continue;
                var found = asm.GetType(dotnet, false);
                if (found != null && typeof(Il2CppObjectBase).IsAssignableFrom(found) || found != null && found.IsValueType) return found;
            }
        }
        return null;
    }

    // --- System.Random over the game's Il2CppSystem.Random: same sequence, so shared seeds stay shared ---
    public static System.Random Random(Il2CppSystem.Random r) => r == null ? null : new GameRandom(r);
    sealed class GameRandom : System.Random
    {
        readonly Il2CppSystem.Random r;
        public GameRandom(Il2CppSystem.Random r) { this.r = r; }
        public override int Next() => r.Next();
        public override int Next(int max) => r.Next(max);
        public override int Next(int min, int max) => r.Next(min, max);
        public override double NextDouble() => r.NextDouble();
        protected override double Sample() => r.NextDouble();
        public override void NextBytes(byte[] buffer) { for (int i = 0; i < buffer.Length; i++) buffer[i] = (byte)r.Next(256); }
        public override float NextSingle() => (float)r.NextDouble();
    }

    // --- a game dictionary as a .NET one (game value types compared by value) ---
    public static Dictionary<K, V> ToManaged<K, V>(IL.Dictionary<K, V> d)
    {
        if (d == null) return null;
        IEqualityComparer<K> cmp = null;
        if (typeof(Il2CppSystem.Object).IsAssignableFrom(typeof(K)))
            cmp = (IEqualityComparer<K>)typeof(ValueEquality<>).MakeGenericType(typeof(K)).GetField("Instance")!.GetValue(null);
        var r = new Dictionary<K, V>(cmp);
        foreach (var p in Managed(d)) r[p.Key] = p.Value;
        return r;
    }

    // --- taking the game's own handler (target.Method) off a delegate: the mod rebuilt it with CreateDelegate ---
    public static T Without<T>(T current, Il2CppObjectBase target, string method = null) where T : Il2CppSystem.Delegate
    {
        if (current == null || target == null) return current;
        Il2CppSystem.Delegate left = current;
        foreach (var each in current.Cast<Il2CppSystem.MulticastDelegate>().GetInvocationList())
        {
            if (each.Target?.Pointer != target.Pointer) continue;
            if (method != null) { try { if (each.Method?.Name != method) continue; } catch { } }
            left = Il2CppSystem.Delegate.Remove(left, each);
        }
        return left?.Cast<T>();
    }

    // --- a Transform's children (foreach over a Transform) ---
    public static IEnumerable<UnityEngine.Transform> Children(UnityEngine.Transform t)
    {
        if (t == null) yield break;
        for (int i = 0; i < t.childCount; i++) yield return t.GetChild(i);
    }

    // --- an IL2CPP collection the wrappers show only as IEnumerable<T> (StatusEffectCollection ...) ---
    public static IEnumerable<T> Each<T>(Il2CppObjectBase o) where T : Il2CppObjectBase =>
        o == null ? Enumerable.Empty<T>() : Managed(o.Cast<IL.IEnumerable<T>>());
    public static bool SameObject(Il2CppObjectBase a, Il2CppObjectBase b) => a is null ? b is null : b is not null && a.Pointer == b.Pointer;
}

/// A two-dimensional IL2CPP array (T[,]): the wrappers show it as a bare Il2CppObjectBase.
public sealed class CoopMatrix<T> where T : Il2CppObjectBase
{
    public readonly Il2CppSystem.Array Array;
    CoopMatrix(Il2CppSystem.Array a) { Array = a; }
    public static CoopMatrix<T> Of(Il2CppObjectBase o) => o == null ? null : new CoopMatrix<T>(new Il2CppSystem.Array(o.Pointer));
    public int GetLength(int dimension) => Array.GetLength(dimension);
    public T this[int row, int column]
    {
        get => Array.GetValue(row, column)?.Cast<T>();
        set => Array.SetValue(value?.Cast<Il2CppSystem.Object>(), row, column);
    }
    public CoopMatrix<T> Clone() => new(Array.Clone().Cast<Il2CppSystem.Array>());
    public static implicit operator Il2CppObjectBase(CoopMatrix<T> m) => m?.Array;
}

public static partial class CoopIl2Cpp
{
    static readonly System.Collections.Generic.HashSet<string> loggedOnce = new System.Collections.Generic.HashSet<string>();
    /// Logs an exception with its .NET stack the first time it happens at `where` (for handlers the game calls every frame).
    public static void LogOnce(string where, System.Exception e)
    {
        lock (loggedOnce) if (!loggedOnce.Add(where)) return;
        CoopCompat.Log?.LogError($"{where}: {e}");
    }
}
