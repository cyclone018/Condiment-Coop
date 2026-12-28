// Harmony transpilers rewrite a method's IL; IL2CPP methods have none (Harmony sees only the wrapper's trampoline).
// Most of RETUBED-Coop's transpilers swap one call inside a game method for one of the mod's. The same effect here:
// the outer method keeps a frame (its instance and arguments) while it runs, and a prefix on the inner method takes
// over only when it is called inside that frame. Native calls between game methods go through Harmony's native
// detours, so the inner prefix sees them (unless IL2CPP inlined the call: check the method's ISIL for a named Call).
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

public static class CoopRedirect
{
    public sealed class Frame
    {
        public MethodBase Method; public object Instance; public object[] Args;
        public T Arg<T>(int i) => (T)Args[i];
        public readonly Dictionary<string, object> State = new();
    }
    [ThreadStatic] static List<Frame> frames;
    [ThreadStatic] static int bypass;
    static readonly HashSet<(string, MethodBase)> tracked = new();

    /// Keeps frames for `outer` (once per Harmony instance). The prefix for each tracked method is in its own slot
    /// class that knows the method: Harmony's IL for __originalMethod doesn't compile on IL2CPP wrappers. Each slot
    /// tries a prefix with the arguments, then one without them (methods whose arguments Harmony can't box).
    public static void Track(Harmony h, MethodBase outer)
    {
        if (outer == null) throw new ArgumentNullException(nameof(outer));
        lock (tracked) if (!tracked.Add((h.Id, outer))) return;
        int n;
        lock (tracked) n = used++;
        if (n >= Slots.Length) throw new InvalidOperationException("Out of redirect slots.");
        var slot = typeof(Slot<>).MakeGenericType(Slots[n]);
        slot.GetField(nameof(Slot<S0>.Method))!.SetValue(null, outer);
        var leave = new HarmonyMethod(typeof(CoopRedirect), nameof(Leave));
        Exception first = null;
        foreach (var prefix in outer.IsStatic ? new[] { "EnterStaticArgs", "EnterNone" } : new[] { "EnterArgs", "EnterInstance", "EnterNone" })
        {
            try
            {
                h.Patch(outer, prefix: new HarmonyMethod(slot.GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)) { priority = Priority.First }, finalizer: leave);
                if (first != null) CoopCompat.Log.LogWarning($"redirect: {outer.DeclaringType?.Name}.{outer.Name} tracked with {prefix}");
                return;
            }
            catch (Exception e)
            {
                first ??= e;
                try { h.Unpatch(outer, slot.GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)); } catch { }
                try { h.Unpatch(outer, typeof(CoopRedirect).GetMethod(nameof(Leave), BindingFlags.NonPublic | BindingFlags.Static)); } catch { }
            }
        }
        throw first;
    }
    static int used;
    static void Push(MethodBase m, object instance, object[] args) => (frames ??= new()).Add(new Frame { Method = m, Instance = instance, Args = args ?? Array.Empty<object>() });
    static class Slot<N>
    {
        public static MethodBase Method;
        static void EnterArgs(object __instance, object[] __args) => Push(Method, __instance, __args);
        static void EnterStaticArgs(object[] __args) => Push(Method, null, __args);
        static void EnterInstance(object __instance) => Push(Method, __instance, null);
        static void EnterNone() => Push(Method, null, null);
    }
    /// Tracks `outer` and patches `inner` with `prefix` (a Harmony prefix that asks Inside()).
    public static void Inside(Harmony h, MethodBase outer, MethodBase inner, string prefix, Type owner)
    {
        if (PatchGuard.Verbose) CoopCompat.Log.LogInfo($"redirect: inside {outer?.Name}, {inner?.DeclaringType?.Name}.{inner?.Name} -> {owner.Name}.{prefix}");
        Track(h, outer);
        if (inner == null) throw new ArgumentNullException(nameof(inner));
        var method = AccessTools.Method(owner, prefix);
        if (PatchGuard.Verbose) CoopCompat.Log.LogInfo($"redirect: prefix found: {method}");
        var hm = new HarmonyMethod(method);
        if (PatchGuard.Verbose) CoopCompat.Log.LogInfo("redirect: prefix read");
        h.Patch(inner, prefix: hm);
    }

    static Exception Leave(Exception __exception)
    {
        if (frames is { Count: > 0 }) frames.RemoveAt(frames.Count - 1);
        return __exception;
    }

    /// The innermost running frame of a method with this name on this type, unless a replacement is running.
    public static Frame In(Type type, string method)
    {
        if (bypass > 0 || frames == null) return null;
        for (int i = frames.Count - 1; i >= 0; i--)
            if (frames[i].Method.Name == method && (type == null || frames[i].Method.DeclaringType == type)) return frames[i];
        return null;
    }
    /// All running frames, innermost first (none while a replacement runs).
    public static IEnumerable<Frame> Frames
    {
        get
        {
            if (bypass > 0 || frames == null) yield break;
            for (int i = frames.Count - 1; i >= 0; i--) yield return frames[i];
        }
    }
    /// The innermost running frame, whatever its method.
    public static Frame Top => bypass > 0 || frames is not { Count: > 0 } ? null : frames[^1];

    /// Runs a replacement that may call the inner method itself, without redirecting those calls.
    public static void Bypass(Action a) { bypass++; try { a(); } finally { bypass--; } }
    public static T Bypass<T>(Func<T> f) { bypass++; try { return f(); } finally { bypass--; } }
    static readonly Type[] Slots = { typeof(S0), typeof(S1), typeof(S2), typeof(S3), typeof(S4), typeof(S5), typeof(S6), typeof(S7), typeof(S8), typeof(S9), typeof(S10), typeof(S11), typeof(S12), typeof(S13), typeof(S14), typeof(S15), typeof(S16), typeof(S17), typeof(S18), typeof(S19), typeof(S20), typeof(S21), typeof(S22), typeof(S23), typeof(S24), typeof(S25), typeof(S26), typeof(S27), typeof(S28), typeof(S29), typeof(S30), typeof(S31), typeof(S32), typeof(S33), typeof(S34), typeof(S35), typeof(S36), typeof(S37), typeof(S38), typeof(S39), typeof(S40), typeof(S41), typeof(S42), typeof(S43), typeof(S44), typeof(S45), typeof(S46), typeof(S47), typeof(S48), typeof(S49), typeof(S50), typeof(S51), typeof(S52), typeof(S53), typeof(S54), typeof(S55), typeof(S56), typeof(S57), typeof(S58), typeof(S59), typeof(S60), typeof(S61), typeof(S62), typeof(S63) };
    sealed class S0 { }
    sealed class S1 { }
    sealed class S2 { }
    sealed class S3 { }
    sealed class S4 { }
    sealed class S5 { }
    sealed class S6 { }
    sealed class S7 { }
    sealed class S8 { }
    sealed class S9 { }
    sealed class S10 { }
    sealed class S11 { }
    sealed class S12 { }
    sealed class S13 { }
    sealed class S14 { }
    sealed class S15 { }
    sealed class S16 { }
    sealed class S17 { }
    sealed class S18 { }
    sealed class S19 { }
    sealed class S20 { }
    sealed class S21 { }
    sealed class S22 { }
    sealed class S23 { }
    sealed class S24 { }
    sealed class S25 { }
    sealed class S26 { }
    sealed class S27 { }
    sealed class S28 { }
    sealed class S29 { }
    sealed class S30 { }
    sealed class S31 { }
    sealed class S32 { }
    sealed class S33 { }
    sealed class S34 { }
    sealed class S35 { }
    sealed class S36 { }
    sealed class S37 { }
    sealed class S38 { }
    sealed class S39 { }
    sealed class S40 { }
    sealed class S41 { }
    sealed class S42 { }
    sealed class S43 { }
    sealed class S44 { }
    sealed class S45 { }
    sealed class S46 { }
    sealed class S47 { }
    sealed class S48 { }
    sealed class S49 { }
    sealed class S50 { }
    sealed class S51 { }
    sealed class S52 { }
    sealed class S53 { }
    sealed class S54 { }
    sealed class S55 { }
    sealed class S56 { }
    sealed class S57 { }
    sealed class S58 { }
    sealed class S59 { }
    sealed class S60 { }
    sealed class S61 { }
    sealed class S62 { }
    sealed class S63 { }
}
