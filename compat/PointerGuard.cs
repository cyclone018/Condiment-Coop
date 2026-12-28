// A string read through a pointer that can't be an object (above the 48-bit address space, or in the first page):
// the managed caller read text or a number as a reference. IL2CPP would crash on it; this logs who did it (once per
// caller) and reads it as null.
using System;
using System.Collections.Concurrent;
using HarmonyLib;
using Il2CppInterop.Runtime;

public static class PointerGuard
{
    static readonly ConcurrentDictionary<string, bool> seen = new();

    public static void Install(Harmony h)
    {
        try
        {
            var m = AccessTools.Method(typeof(IL2CPP), nameof(IL2CPP.Il2CppStringToManaged), new[] { typeof(IntPtr) });
            if (m == null) { CoopCompat.Log.LogWarning("pointer guard: Il2CppStringToManaged not found"); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(PointerGuard), nameof(String)));
        }
        catch (Exception e) { CoopCompat.Log.LogWarning("pointer guard: " + e.Message); }
    }

    public static bool Bad(IntPtr p) => p != IntPtr.Zero && ((ulong)p >> 48 != 0 || (ulong)p < 0x10000);

    static bool String(IntPtr il2CppString, ref string __result)
    {
        if (!Bad(il2CppString)) return true;
        var trace = Environment.StackTrace;
        if (seen.TryAdd(trace, true)) CoopCompat.Log.LogError($"pointer guard: a string at 0x{(ulong)il2CppString:x} isn't one, read as null\n{trace}");
        __result = null;
        return false;
    }
}
