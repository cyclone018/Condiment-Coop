// BepInEx 5's Chainloader on BepInEx 6: the same plugin registry, under IL2CPPChainloader.
using System.Collections.Generic;
using BepInEx.Unity.IL2CPP;
using UnityEngine;

namespace BepInEx.Bootstrap
{
    public static class Chainloader
    {
        public static Dictionary<string, PluginInfo> PluginInfos => IL2CPPChainloader.Instance.Plugins;
        public static GameObject ManagerObject => CoopCompat.Host;
    }
}
