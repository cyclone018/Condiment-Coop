#if COOP_EPIC
// Starts Epic Online Services on the Quest for upstream's EpicNet (internet rooms). On Windows EpicNet loads
// EOSSDK-Win64-Shipping.dll; on Android Epic's SDK is a native library plus Java code that has to be set up with the
// game's activity first (EOSSDK.init). The game's APK has neither, so the mod brings them (eos.dex, libEOSSDK.so),
// copies them into the game's private folder (Android runs no code from /sdcard) and loads them from there:
// the Java part is added to the game's class loader, and its condiment.eos.Boot then loads the library. Source of the Java part: coop_port/android/eos.
using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

public static class CoopEpic
{
    const string Dex = "eos.dex", Library = "libEOSSDK.so";
    static string loaded;
    public static string Directory { get; private set; }

    /// Loads Epic's SDK once. Throws DllNotFoundException when it cannot, as EpicNet expects from a failed load.
    public static void Start(string pluginFolder)
    {
        if (loaded != null) return;
        IntPtr activity = Activity();
        string home = Path.Combine(Call(activity, "getFilesDir", "()Ljava/io/File;", "getAbsolutePath"), "eos");
        System.IO.Directory.CreateDirectory(home);
        string dex = Copy(pluginFolder, home, Dex, true), library = Copy(pluginFolder, home, Library, false);
        Directory = home;

        // Into the game's own class loader: Epic's native code looks its classes up with FindClass, which on the game's
        // thread searches that loader only (a separate DexClassLoader was invisible to it). Multidex does the same.
        IntPtr loader = AndroidJNI.CallObjectMethod(activity, Method(activity, "getClassLoader", "()Ljava/lang/ClassLoader;"), Args());
        IntPtr addDexPath = AndroidJNI.GetMethodID(AndroidJNI.FindClass("dalvik/system/BaseDexClassLoader"), "addDexPath", "(Ljava/lang/String;)V");
        Check("BaseDexClassLoader.addDexPath");
        AndroidJNI.CallVoidMethod(loader, addDexPath, Args(Text(dex)));
        Check("addDexPath");
        IntPtr boot = AndroidJNI.FindClass("condiment/eos/Boot");
        Check("condiment.eos.Boot");
        IntPtr start = AndroidJNI.GetStaticMethodID(boot, "start", "(Landroid/app/Activity;Ljava/lang/String;)Ljava/lang/String;");
        string problem = AndroidJNI.CallStaticStringMethod(boot, start, Args(activity, Text(library)));
        Check("EOSSDK.init");
        if (!string.IsNullOrEmpty(problem)) throw new DllNotFoundException("Epic's SDK did not start: " + problem);

        // The SDK's [DllImport("EOSSDK")] goes to the library loaded above.
        IntPtr handle = NativeLibrary.Load(library);
        NativeLibrary.SetDllImportResolver(typeof(Epic.OnlineServices.Platform.PlatformInterface).Assembly,
            (name, assembly, path) => name == Epic.OnlineServices.Library.NAME || name == "libEOSSDK" ? handle : IntPtr.Zero);
        loaded = library;
        CoopCompat.Log.LogInfo("[Epic] SDK loaded for the Quest.");
    }

    static string Copy(string from, string to, string name, bool readOnly)
    {
        string source = Path.Combine(from, name), target = Path.Combine(to, name);
        if (!File.Exists(source)) throw new DllNotFoundException(name + " is missing from the mod's folder. Install the mod again.");
        var a = new FileInfo(source);
        var b = new FileInfo(target);
        if (!b.Exists || b.Length != a.Length || b.LastWriteTimeUtc < a.LastWriteTimeUtc)
        {
            if (b.Exists) { File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite); File.Delete(target); }
            File.Copy(source, target);
        }
        // Android refuses to load code from a file the app can still write.
        File.SetUnixFileMode(target, readOnly ? UnixFileMode.UserRead : UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return target;
    }

    static IntPtr Activity()
    {
        IntPtr unity = AndroidJNI.FindClass("com/unity3d/player/UnityPlayer");
        IntPtr field = AndroidJNI.GetStaticFieldID(unity, "currentActivity", "Landroid/app/Activity;");
        IntPtr activity = AndroidJNI.GetStaticObjectField(unity, field);
        Check("UnityPlayer.currentActivity");
        if (activity == IntPtr.Zero) throw new DllNotFoundException("no game activity for Epic's SDK");
        return activity;
    }

    static IntPtr Method(IntPtr obj, string name, string signature) => AndroidJNI.GetMethodID(AndroidJNI.GetObjectClass(obj), name, signature);

    static string Call(IntPtr obj, string name, string signature, string then)
    {
        IntPtr result = AndroidJNI.CallObjectMethod(obj, Method(obj, name, signature), Args());
        Check(name);
        return AndroidJNI.CallStringMethod(result, Method(result, then, "()Ljava/lang/String;"), Args());
    }

    static IntPtr Text(string s) => AndroidJNI.NewStringUTF(s);

    static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<jvalue> Args(params IntPtr[] objects)
    {
        var a = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<jvalue>((long)objects.Length);
        for (int i = 0; i < objects.Length; i++) a[i] = new jvalue { l = objects[i] };
        return a;
    }

    static void Check(string what)
    {
        IntPtr error = AndroidJNI.ExceptionOccurred();
        if (error == IntPtr.Zero) return;
        AndroidJNI.ExceptionClear();
        string text = AndroidJNI.CallStringMethod(error, Method(error, "toString", "()Ljava/lang/String;"), Args());
        throw new DllNotFoundException($"Epic's SDK could not start ({what}): {text}");
    }

    /// Where the game keeps its files, for Epic's cache.
    public static string Cache => Path.Combine(Directory ?? Application.temporaryCachePath, "cache");
}
#endif
