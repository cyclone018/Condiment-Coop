// The real BepInEx 6 plugin: registers RETUBED-Coop's MonoBehaviours with IL2CPP, installs the compat patches,
// then puts the converted BaseUnityPlugin on a GameObject that survives scene loads, as BepInEx 5 does.
using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

public static class CoopCompat
{
    public static ManualLogSource Log;
    internal static Harmony Harmony;
    /// The GameObject the mod's plugin lives on (BepInEx 5's Chainloader.ManagerObject).
    public static GameObject Host;

    /// BepInEx 5's PluginInfo.Instance was a Unity object, tested as a bool; in BepInEx 6 it's a plain object.
    public static bool Alive(object o) => o is UnityEngine.Object u ? u != null : o != null;
}

[BepInPlugin("condiment.retubedcoop", "RETUBED-Coop (Quest)", "0.43.0")]
public sealed class CoopEntry : BasePlugin
{
    /// The mod's own libraries (Newtonsoft.Json, Concentus) sit next to RetubedCoop.dll. On the Quest nothing else
    /// found them, so every type touching Newtonsoft failed to load: look in our folder before giving up.
    static void ResolveFromOwnFolder()
    {
        string dir = System.IO.Path.GetDirectoryName(typeof(CoopEntry).Assembly.Location);
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string name = new AssemblyName(e.Name).Name;
            var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
            if (loaded != null) return loaded;
            string path = System.IO.Path.Combine(dir ?? "", name + ".dll");
            if (dir == null || !System.IO.File.Exists(path)) return null;
            CoopCompat.Log.LogInfo($"resolved {name} from the mod folder");
            return Assembly.LoadFrom(path);
        };
    }

    internal static PluginInfo Info;

    public override void Load()
    {
        CoopCompat.Log = Log;
        ResolveFromOwnFolder();
        Info = IL2CPPChainloader.Instance.Plugins.Values.FirstOrDefault(p => p.Metadata.GUID == "condiment.retubedcoop");
        CoopCompat.Harmony = new Harmony("condiment.retubedcoop.compat");
        PatchGuard.Install(CoopCompat.Harmony);   // first, so Verbose sees every patch
        Il2CppFootlong.PortCompat.PortGameEvents.Install(CoopCompat.Harmony);
        MainThread.Install();
        InjectorFixes.Install(CoopCompat.Harmony);
        AndroidCrypto.Install();
        DelegateFixes.Install(CoopCompat.Harmony);
        CoopTestHooks.Install(CoopCompat.Harmony);
        PointerGuard.Install(CoopCompat.Harmony);

        // Injected types: every class of ours deriving from a Unity Object, base classes first
        var asm = typeof(CoopEntry).Assembly;
        var types = asm.GetTypes().Where(t => typeof(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase).IsAssignableFrom(t) &&
                                              t.Assembly == asm && !t.IsGenericTypeDefinition).ToList();
        int depth(Type t) { int d = 0; while ((t = t.BaseType) != null && t.Assembly == asm) d++; return d; }
        foreach (var t in types.OrderBy(depth))
        {
            try
            {
                if (ClassInjector.IsTypeRegisteredInIl2Cpp(t)) continue;
                var ifaces = CoopInterfaces.For(t);
                using (InjectorFixes.Prepare(t))
                    try { ClassInjector.RegisterTypeInIl2Cpp(t, new RegisterTypeOptions { Interfaces = ifaces }); }
                    catch { InjectorFixes.Diagnose(t); throw; }
            }
            catch (Exception e) { Log.LogError($"register {t.FullName}: {e}"); }
        }

        foreach (var t in types.OrderBy(depth))
            try { InjectorFixes.ScanLikeBase(t); } catch (Exception e) { Log.LogError($"scan {t.FullName}: {e.Message}"); }

        var plugin = asm.GetTypes().First(t => typeof(BaseUnityPlugin).IsAssignableFrom(t) && t != typeof(BaseUnityPlugin) &&
                                              t.GetCustomAttributes(typeof(BepInPlugin), false).Length > 0);
        var go = CoopCompat.Host = new GameObject("RETUBED-Coop");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<CoopPump>();
        go.AddComponent(Il2CppInterop.Runtime.Il2CppType.From(plugin));
        Log.LogInfo($"{plugin.Name} started; {types.Count} types registered");
        foreach (var t in types.Where(t => CoopInterfaces.For(t) != null)) InjectorDump.Dump(t);
    }
}
