// Native hooks on IL2CPP methods, for ones a Harmony patch can't take (CoopNative.Hook), and a patch logger.
using System;
using System.Linq;
using System.Reflection;
using BepInEx.Unity.IL2CPP.Hook;
using HarmonyLib;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime.InteropTypes;

public static unsafe class CoopNative
{
    /// The native code of an Il2CppInterop wrapper method.
    public static IntPtr CodeOf(MethodBase wrapper)
    {
        var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(wrapper)
            ?? throw new ArgumentException($"{wrapper.DeclaringType?.Name}.{wrapper.Name} isn't an IL2CPP method.");
        var info = (IntPtr)field.GetValue(null)!;
        if (info == IntPtr.Zero) throw new InvalidOperationException($"{wrapper.Name} has no method info.");
        return *(IntPtr*)info;   // MethodInfo.methodPointer
    }

    /// Hooks `wrapper`'s native code with `replacement` (its native signature: instance, arguments, MethodInfo*).
    /// Dispose the result to unhook. Keep `replacement` reachable for as long as the hook stays.
    public static INativeDetour Hook<T>(MethodBase wrapper, T replacement, out T original) where T : Delegate
    {
        var code = CodeOf(wrapper);
        CoopCompat.Log.LogInfo($"native hook: {wrapper.DeclaringType?.Name}.{wrapper.Name} at 0x{code.ToInt64():x}");
        var d = INativeDetour.CreateAndApply(code, replacement, out original);
        CoopCompat.Log.LogInfo($"native hook: {wrapper.Name} done");
        return d;
    }
}

/// Debugging aid: with Verbose on, logs every Harmony patch target first (venture.log gets it before Mono can abort).
public static class PatchGuard
{
    public static bool Verbose = false;

    public static void Install(Harmony h) =>
        h.Patch(AccessTools.Method(typeof(PatchProcessor), nameof(PatchProcessor.Patch)), prefix: new HarmonyMethod(typeof(PatchGuard), nameof(Before)));

    static void Before(PatchProcessor __instance)
    {
        if (!Verbose) return;
        var original = Traverse.Create(__instance).Field("original").GetValue<MethodBase>();
        if (original == null) return;
        CoopCompat.Log.LogInfo($"patching {original.DeclaringType?.Name}.{original.Name}({string.Join(", ", original.GetParameters().Select(p => p.ParameterType.Name))})");
    }
}
