// The game raises some events with Delegate.DynamicInvoke (FLSceneManager.BeforeSceneExit). IL2CPP's DynamicInvoke goes
// through reflection, whose target-type check fails on delegates Il2CppInterop made from .NET ones (their target is an
// Il2CppToMonoDelegateReference): "Object does not match target type", and the transition's other handlers are cut off.
// Here such a delegate is called through its own typed Invoke; a multicast one entry by entry.
using System;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

public static class DelegateFixes
{
    public static void Install(Harmony h)
    {
        // the game's code calls DynamicInvokeImpl (DynamicInvoke is inlined); MulticastDelegate overrides it
        int n = 0;
        foreach (var t in new[] { typeof(Il2CppSystem.Delegate), typeof(Il2CppSystem.MulticastDelegate) })
            foreach (var name in new[] { "DynamicInvokeImpl", "DynamicInvoke" })
                foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                    if (m.Name == name && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(Il2CppReferenceArray<Il2CppSystem.Object>))
                        try { h.Patch(m, prefix: new HarmonyMethod(typeof(DelegateFixes), nameof(DynamicInvoke))); n++; }
                        catch (Exception e) { CoopCompat.Log.LogWarning($"delegates: {t.Name}.{name}: {e.Message}"); }
        if (n == 0) CoopCompat.Log.LogWarning("delegates: DynamicInvoke not found");
        else CoopCompat.Log.LogInfo($"delegates: {n} DynamicInvoke entries patched");
    }

    [ThreadStatic] static bool inside;

    static bool Ours(Il2CppSystem.Delegate d)
    {
        var t = d?.Target;
        return t != null && t.GetIl2CppType().Name == "Il2CppToMonoDelegateReference";
    }

    static bool DynamicInvoke(Il2CppSystem.Delegate __instance, Il2CppReferenceArray<Il2CppSystem.Object> __0, ref Il2CppSystem.Object __result)
    {
        if (inside || __instance == null) return true;
        try
        {
            var list = __instance.TryCast<Il2CppSystem.MulticastDelegate>()?.GetInvocationList();
            var each = list != null && list.Length > 1 ? list.ToArray() : new[] { __instance };
            if (!each.Any(Ours)) return true;
            inside = true;
            Il2CppSystem.Object last = null;
            foreach (var d in each) last = Ours(d) ? Call(d, __0) : d.DynamicInvokeImpl(__0);
            __result = last;
            return false;
        }
        finally { inside = false; }
    }

    // through the delegate type's own Invoke, the arguments as that method takes them
    static Il2CppSystem.Object Call(Il2CppSystem.Delegate d, Il2CppReferenceArray<Il2CppSystem.Object> args)
    {
        var typed = CoopIl2Cpp.Typed(d);
        var invoke = typed.GetType().GetMethod("Invoke");
        if (invoke == null) throw new MissingMethodException(typed.GetType().FullName, "Invoke");
        var ps = invoke.GetParameters();
        var given = new object[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            var a = args != null && i < args.Length ? args[i] : null;
            var v = a == null ? null : CoopIl2Cpp.Typed(a);
            given[i] = v == null || ps[i].ParameterType.IsInstanceOfType(v) ? v :
                v is Il2CppObjectBase o && typeof(Il2CppObjectBase).IsAssignableFrom(ps[i].ParameterType)
                    ? Activator.CreateInstance(ps[i].ParameterType, o.Pointer) : Convert.ChangeType(v, ps[i].ParameterType);
        }
        var r = invoke.Invoke(typed, given);
        return r switch { null => null, Il2CppSystem.Object io => io, _ => CoopIl2Cpp.Box(r) };
    }
}
