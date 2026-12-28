// Cross-play: joining a host whose room fingerprint differs from ours (e.g. RETUBED on a PC with the original mod).
// The fingerprint (PresencePlugin.RoomFingerprint) hashes the game build and the plugin build; a Quest never matches
// a PC by itself. A host still answers with its own fingerprint when it refuses, so it can be learned: with
// "Match the host" on, the next join attempt uses the host's value instead of ours. Only the check is passed this
// way: where the two games really differ, expect desyncs.
using System;
using System.Globalization;
using System.IO;
using BepInEx;
using BepInEx.Configuration;

public static class CoopCrossPlay
{
    static ConfigFile file;
    static ConfigEntry<bool> match;
    static ConfigEntry<string> host, lanHost;
    static uint loggedOwn, loggedTheirs;

    static void Init()
    {
        if (file != null) return;
        file = new ConfigFile(Path.Combine(Paths.ConfigPath, "condiment.retubedcoop.crossplay.cfg"), true);
        match = file.Bind("Cross-play", "Match the host", false,
            "Use the host's room fingerprint instead of this game's, to join a host with another game or mod build " +
            "(e.g. RETUBED on a PC). Only gets past the check: where the games differ, expect desyncs.");
        host = file.Bind("Cross-play", "Host build", "",
            "The host's fingerprint (8 hex digits). Filled in when a host refuses this game for another build; " +
            "join again afterwards. Empty: not learned yet.");
        lanHost = file.Bind("Cross-play", "LAN host address", "",
            "Joining on LAN asks the whole network (broadcast). Some firewalls drop the answers: put the host's IP " +
            "address here (e.g. 192.168.1.20) to ask it directly. Empty: broadcast.");
    }

    /// The "Match the host" switch, for the Co-op settings page.
    public static ConfigEntry<bool> Match { get { Init(); return match; } }

    /// Where a LAN join asks: the set host address, or null for broadcast.
    public static System.Net.IPAddress LanTarget
    {
        get
        {
            try { Init(); return System.Net.IPAddress.TryParse(lanHost.Value.Trim(), out var a) ? a : null; }
            catch { return null; }
        }
    }

    /// The fingerprint to use: ours, or the learned host's with cross-play on.
    public static uint Apply(uint own)
    {
        try
        {
            Init();
            if (own != loggedOwn) { loggedOwn = own; CoopCompat.Log?.LogInfo($"cross-play: this game's room fingerprint is {own:X8}"); }
            if (match.Value && uint.TryParse(host.Value.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint theirs) && theirs != 0)
                return theirs;
        }
        catch (Exception e) { CoopIl2Cpp.LogOnce("cross-play", e); }
        return own;
    }

    /// A host answered with another fingerprint (`ours` is what we sent).
    public static void Learn(uint theirs, uint ours)
    {
        try
        {
            Init();
            if (theirs == 0 || theirs == ours || theirs == loggedTheirs) return;
            loggedTheirs = theirs;
            string hex = theirs.ToString("X8", CultureInfo.InvariantCulture);
            if (!match.Value)
            {
                CoopCompat.Log?.LogInfo($"cross-play: a host has fingerprint {hex} (ours {ours:X8}); turn on \"Match the host\" in {Path.GetFileName(file.ConfigFilePath)} to join it");
                host.Value = hex;
                return;
            }
            host.Value = hex;
            file.Save();
            CoopCompat.Log?.LogInfo($"cross-play: matched the host's fingerprint {hex}; join again");
        }
        catch (Exception e) { CoopIl2Cpp.LogOnce("cross-play", e); }
    }
}
