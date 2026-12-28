// RETUBED's Port* additions to the game's settings app (ConfiguR), rebuilt over the game's own parts for the Quest.
// The mod adds its Co-op and Bosses pages through them (OptionsPage, Extras); members.txt maps
//   page.PortTabs / PortTabRows(key) / PortInitialized / Port*Prefab / PortAddPage / PortAddRow / PortPagesRequested
// here. What the game has (from its dump): _tabs (tab name -> tab button), _tabInputs (tab name -> the rows'
// GameObjects), _tabButton and the row prefabs, _buttonContainer / _inputContainer, _initializationState, and
// LoadTab(name), which shows exactly the rows of _tabInputs[name]. So a page is a tab button plus a row set, and
// rows added here show and hide with the game's own.
using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppFootlong.VendOS.ConfiguR;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;
using IL = Il2CppSystem.Collections.Generic;

public static class CoopConfigPages
{
    const int Initialized = 2;   // ConfiguR.InitializationState.Initialized

    static Action<ConfiguR> requested;
    /// Raised when a settings screen has its own pages, and again whenever it shows a page (adding is idempotent:
    /// the mod checks PortTabs first).
    public static event Action<ConfiguR> PagesRequested
    {
        add { Hook(); requested += value; }
        remove { requested -= value; }
    }

    public static IL.Dictionary<string, Button> Tabs(ConfiguR page) => page._tabs;
    public static bool IsInitialized(ConfiguR page) => (int)page._initializationState == Initialized;
    public static IEnumerable<GameObject> TabRows(ConfiguR page, string key)
    {
        var rows = new List<GameObject>();
        if (page._tabInputs.TryGetValue(key, out var set))
            foreach (var go in CoopIl2Cpp.Managed(set)) if (go) rows.Add(go);
        return rows;
    }
    public static Il2CppFootlong.VendOS.UI.VendOSToggle TogglePrefab(ConfiguR page) => page._vendOSToggle;
    public static Button SettingButtonPrefab(ConfiguR page) => page._settingButton;
    public static Il2CppFootlong.VendOS.UI.FreeVendOSSlider FreeSliderPrefab(ConfiguR page) => page._freeVendOSSlider;

    /// A tab: a copy of the game's tab button that opens the page, and an empty row set.
    public static void AddPage(ConfiguR page, string key, string label)
    {
        if (page._tabs.ContainsKey(key)) return;
        var tab = UnityEngine.Object.Instantiate(page._tabButton, page._buttonContainer, false);
        tab.name = "Tab " + label;
        tab.gameObject.SetActive(true);
        var text = tab.GetComponentInChildren<TMP_Text>(true);
        if (text) text.text = label;
        tab.onClick.RemoveAllListeners();
        tab.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() => page.LoadTab(key)));
        page._tabs[key] = tab;
        if (!page._tabInputs.ContainsKey(key)) page._tabInputs[key] = new IL.HashSet<GameObject>();
    }

    /// A row on a page: a copy of one of the game's row prefabs, shown when the page is.
    public static T AddRow<T>(ConfiguR page, string key, T prefab) where T : Component
    {
        if (!page._tabInputs.TryGetValue(key, out var rows)) { AddPage(page, key, key); rows = page._tabInputs[key]; }
        var row = UnityEngine.Object.Instantiate(prefab, page._inputContainer, false);
        rows.Add(row.gameObject);
        row.gameObject.SetActive(page._currentTab == key);
        return row;
    }

    static bool hooked;
    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        var post = new HarmonyMethod(typeof(CoopConfigPages), nameof(Raise));
        CoopCompat.Harmony.Patch(AccessTools.Method(typeof(ConfiguR), nameof(ConfiguR.LoadTab)), postfix: post);
        CoopCompat.Harmony.Patch(AccessTools.Method(typeof(ConfiguR), nameof(ConfiguR.Opened)), postfix: post);
    }
    static void Raise(ConfiguR __instance)
    {
        if (!IsInitialized(__instance) || requested == null) return;
        foreach (Action<ConfiguR> each in requested.GetInvocationList())
            try { each(__instance); }
            catch (Exception e) { CoopCompat.Log?.LogError($"settings page: {e}"); }
    }
}
