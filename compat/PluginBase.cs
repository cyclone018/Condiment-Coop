// BepInEx 5's BaseUnityPlugin on BepInEx 6 IL2CPP. In BepInEx 5 a plugin IS a MonoBehaviour; in BepInEx 6 IL2CPP a
// plugin is a plain BasePlugin. RETUBED-Coop's plugin uses Awake/Start/Update, coroutines, Logger and Config, so
// BaseUnityPlugin here is an injected MonoBehaviour that CoopEntry (the real BepInEx 6 plugin) puts on a GameObject.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Logging;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace BepInEx
{
    public class BaseUnityPlugin : MonoBehaviour
    {
        public BaseUnityPlugin(IntPtr ptr) : base(ptr) { Init(); }
        public BaseUnityPlugin() : base(ClassInjector.DerivedConstructorPointer<BaseUnityPlugin>())
        { ClassInjector.DerivedConstructorBody(this); Init(); }

        // BepInEx 5 has these as properties of the plugin
        public ManualLogSource Logger { get; private set; }
        public ConfigFile Config { get; private set; }
        public PluginInfo Info { get; private set; }

        void Init()
        {
            var meta = GetType().GetCustomAttributes(typeof(BepInPlugin), true).Cast<BepInPlugin>().FirstOrDefault();
            if (meta == null) return; // a base-class instance (registration) has no metadata
            Logger = BepInEx.Logging.Logger.CreateLogSource(meta.Name);
            Config = new ConfigFile(Path.Combine(Paths.ConfigPath, meta.GUID + ".cfg"), true, meta);
            Info = CoopEntry.Info;
        }
    }
}
