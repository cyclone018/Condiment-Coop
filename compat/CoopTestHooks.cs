// Testing on the PC copy, where nobody can poke the Hub screen: a button index written to
// BepInEx/config/coop_press.txt is pressed once, as upstream's own smoke test does (HubStation.Input's simulate).
// The file is read at most twice a second and deleted once used. Without the file this does nothing.
using System;
using System.IO;
using System.Linq;
using HarmonyLib;

public static class CoopTestHooks
{
    static string file;
    static DateTime next;
    static int pending = -1;

    public static void Install(Harmony h)
    {
        try
        {
            file = Path.Combine(BepInEx.Paths.ConfigPath, "coop_press.txt");
            var station = typeof(CoopTestHooks).Assembly.GetTypes().FirstOrDefault(t => t.FullName == "RetubedCoop.HubStation");
            var input = station?.GetMethod("Input", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (input == null || input.GetParameters().All(p => p.Name != "simulate")) { CoopCompat.Log.LogWarning("test hooks: HubStation.Input not found"); return; }
            h.Patch(input, prefix: new HarmonyMethod(typeof(CoopTestHooks), nameof(Press)));
        }
        catch (Exception e) { CoopCompat.Log.LogWarning("test hooks: " + e.Message); }
    }

    static string ClassOf(IntPtr p)
    {
        if (p == IntPtr.Zero) return "null";
        if (PointerGuard.Bad(p)) return $"bad 0x{(ulong)p:x}";
        var k = Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(p);
        return Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(k) is var n ? $"{n} @0x{(ulong)p:x}" : "?";
    }

    static IntPtr stringClass;
    static unsafe bool IsString(IntPtr p)
    {
        if (stringClass == IntPtr.Zero) stringClass = Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(Il2CppInterop.Runtime.IL2CPP.ManagedStringToIl2Cpp("x"));
        var k = *(IntPtr*)p;   // the object's class
        return k == stringClass;
    }

    static unsafe void Diagnose(int which)
    {
        try
        {
            var flags = RetubedCoop.CampaignOrders.LiveFlags().Flags;
            CoopCompat.Log.LogInfo($"diag: flags {ClassOf(flags.Pointer)} count {flags.Count}");
            int n = 0;
            foreach (var p in CoopIl2Cpp.Managed(flags))
            {
                if (n++ >= 12) break;
                var key = p.Key;
                CoopCompat.Log.LogInfo($"diag pair: key {ClassOf(key.Pointer)} ref {key.RefId} = {p.Value}");
            }
            n = 0;
            foreach (var k in CoopIl2Cpp.Managed(flags.Keys))
            {
                if (n++ >= 2) break;
                var sb = new System.Text.StringBuilder($"diag keys: key {ClassOf(k.Pointer)}");
                for (int off = 0; off < 0x30; off += 8)
                {
                    var q = *(IntPtr*)(k.Pointer + off);
                    sb.Append($"\n  +0x{off:x2}: 0x{(ulong)q:x}");
                    if (!PointerGuard.Bad(q) && (ulong)q > 0x1000000 && IsString(q)) sb.Append($" \"{Il2CppInterop.Runtime.IL2CPP.Il2CppStringToManaged(q)}\"");
                }
                string f = null, r = null;
                try { f = k._refId; } catch (Exception e) { f = "!" + e.GetType().Name; }
                try { r = k.RefId; } catch (Exception e) { r = "!" + e.GetType().Name; }
                sb.Append($"\n  field _refId: {f}\n  RefId: {r}");
                CoopCompat.Log.LogInfo(sb.ToString());
            }
        }
        catch (Exception e) { CoopCompat.Log.LogWarning("diag: " + e); }
    }

    static unsafe bool HasReferences(IntPtr klass)
    {
        var f = (delegate* unmanaged<IntPtr, byte>)System.Runtime.InteropServices.NativeLibrary.GetExport(
            System.Runtime.InteropServices.NativeLibrary.Load("libil2cpp.so"), "il2cpp_class_has_references");
        return f(klass) != 0;
    }

    // Does IL2CPP's collector scan our injected classes' objects? If not, a string kept only in such an object is freed.
    static void GcCheck()
    {
        var asm = typeof(CoopTestHooks).Assembly;
        foreach (var t in asm.GetTypes().Where(t => typeof(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase).IsAssignableFrom(t) && t.Assembly == asm && !t.IsGenericTypeDefinition))
        {
            try
            {
                var k = Il2CppInterop.Runtime.Il2CppClassPointerStore.GetNativeClassPointer(t);
                var b = Il2CppInterop.Runtime.Il2CppClassPointerStore.GetNativeClassPointer(t.BaseType);
                if (k == IntPtr.Zero) continue;
                bool mine = HasReferences(k), theirs = b != IntPtr.Zero && HasReferences(b);
                if (mine != theirs || t.Name is "Row" or "Goal")
                    CoopCompat.Log.LogInfo($"gc check: {t.FullName} scanned {mine}, base {t.BaseType?.Name} scanned {theirs}");
            }
            catch (Exception e) { CoopCompat.Log.LogInfo($"gc check: {t.FullName}: {e.Message}"); }
        }
        CoopCompat.Log.LogInfo("gc check: done");
    }

    static void Press(ref int simulate)
    {
        if (DateTime.UtcNow >= next)
        {
            next = DateTime.UtcNow.AddMilliseconds(500);
            if (file != null && File.Exists(file))
            {
                try { pending = int.Parse(File.ReadAllText(file).Trim()); } catch { pending = -1; }
                try { File.Delete(file); } catch { }
                CoopCompat.Log.LogInfo($"test hooks: pressing {pending}");
            }
        }
        if (pending == 800) { pending = -1; CoopMathCheck.Run(); return; }
        if (pending == 801) { pending = -1; CoopMathCheck.DumpContent(); return; }
        if (pending == 802) { pending = -1; CoopMathCheck.ClothesState(); return; }
#if COOP_EPIC
        if (pending == 803) { pending = -1; RetubedCoop.EpicNet.Start("Quest tester", true); CoopCompat.Log.LogInfo($"epic check: started, sign-in {RetubedCoop.EpicNet.SignIn}, problem '{RetubedCoop.EpicNet.Problem}'"); return; }
        if (pending == 804) { pending = -1; CoopCompat.Log.LogInfo($"epic check: sign-in {RetubedCoop.EpicNet.SignIn}, problem '{RetubedCoop.EpicNet.Problem}'"); return; }
#endif
        if (pending == 805) { pending = -1; GcCheck(); return; }
        if (pending >= 900) { var d = pending; pending = -1; Diagnose(d); return; }
        if (pending >= 0 && simulate < 0) { simulate = pending; pending = -1; }
    }
}
