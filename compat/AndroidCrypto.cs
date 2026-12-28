// .NET's crypto on Android (RSA for friend codes) calls libSystem.Security.Cryptography.Native.Android, which our Mono
// host doesn't bind for P/Invoke on its own, and which needs JNI_OnLoad with the process's Java VM before first use
// (the .NET Android host normally does both). Here: a DllImport resolver for the crypto assembly pointing at the
// library beside the runtime, and JNI_OnLoad called once with the game's VM.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

public static unsafe class AndroidCrypto
{
    const string Lib = "libSystem.Security.Cryptography.Native.Android";
    static IntPtr handle;

    public static void Install()
    {
        try
        {
            if (!OperatingSystem.IsAndroid() && !File.Exists("/system/build.prop")) return;
            var asm = typeof(System.Security.Cryptography.RSA).Assembly;
            try { NativeLibrary.SetDllImportResolver(asm, Resolve); return; }
            catch (InvalidOperationException) { }
            // the crypto assembly has its own resolver (on Android it maps the library to the app itself): wrap it
            var map = typeof(NativeLibrary).GetField("s_nativeDllResolveMap", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
                as System.Runtime.CompilerServices.ConditionalWeakTable<Assembly, DllImportResolver>;
            if (map == null || !map.TryGetValue(asm, out var old)) { CoopCompat.Log.LogWarning("crypto: resolver table not found"); return; }
            map.AddOrUpdate(asm, (name, a, path) => Resolve(name, a, path) is var h && h != IntPtr.Zero ? h : old(name, a, path));
            CoopCompat.Log.LogInfo("crypto: resolver wrapped");
        }
        catch (Exception e) { CoopCompat.Log.LogWarning("crypto: " + e.Message); }
    }

    static IntPtr Resolve(string name, Assembly asm, DllImportSearchPath? path)
    {
        if (!name.Contains("Cryptography.Native.Android")) return IntPtr.Zero;
        if (handle != IntPtr.Zero) return handle;
        lock (typeof(AndroidCrypto))
        {
            if (handle != IntPtr.Zero) return handle;
            IntPtr h = IntPtr.Zero;
            var dirs = (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries);
            foreach (var dir in dirs)
                if (File.Exists(Path.Combine(dir, Lib + ".so")) && NativeLibrary.TryLoad(Path.Combine(dir, Lib + ".so"), out h)) break;
            if (h == IntPtr.Zero && !NativeLibrary.TryLoad(Lib + ".so", out h)) { CoopCompat.Log.LogWarning("crypto: library not found"); return IntPtr.Zero; }
            if (NativeLibrary.TryGetExport(h, "JNI_OnLoad", out var onLoad) && Vm() is var vm && vm != IntPtr.Zero)
            {
                int version = ((delegate* unmanaged<IntPtr, IntPtr, int>)onLoad)(vm, IntPtr.Zero);
                CoopCompat.Log.LogInfo($"crypto: ready (JNI 0x{version:x})");
            }
            else CoopCompat.Log.LogWarning("crypto: no Java VM; RSA will fail");
            return handle = h;
        }
    }

    // the process's Java VM (Android 10+ exports JNI_GetCreatedJavaVMs from libnativehelper; older ones from libart)
    static IntPtr Vm()
    {
        foreach (var lib in new[] { "libnativehelper.so", "libart.so" })
            if (NativeLibrary.TryLoad(lib, out var h) && NativeLibrary.TryGetExport(h, "JNI_GetCreatedJavaVMs", out var get))
            {
                IntPtr vm = IntPtr.Zero; int count = 0;
                if (((delegate* unmanaged<IntPtr*, int, int*, int>)get)(&vm, 1, &count) == 0 && count > 0) return vm;
            }
        return IntPtr.Zero;
    }
}
