RETUBED Co-op, ported to Condiment Standalone (H3VR2 on Quest)

The co-op mod "Multiplayer by LionManOfGod" (https://github.com/LionManOfGod/RETUBED-Coop, MIT, see LICENSE.txt),
converted to run on the Quest's IL2CPP build of H3VR2 under Condiment Standalone's BepInEx 6.
This is an unofficial port: LionManOfGod does not make or support it. Report problems with the port at
https://github.com/cyclone018/RETUBED-Coop-Quest/issues, not upstream.

It uses the network: it sends your position, gear, game events and microphone voice to the other players.
Only play with people you trust: the host decides what guests earn.
Needs Condiment Standalone 0.1.1 or newer (its loader has room for the mod's ~280 hooks).

Joining RETUBED on a PC (cross-play): a Quest and a PC never have the same room fingerprint, so a PC host
refuses the Quest at first. Turn on "Cross-play (match the host's build)" in the co-op settings (or set
"Match the host = true" in BepInEx/config/condiment.retubedcoop.crossplay.cfg), try the code once so the
host's build is learned, then join again. Works over LAN with RETUBED-Coop 0.46.0. Only the check is passed:
where the two games differ, expect desyncs. If a LAN join finds nothing, put the host PC's IP address in
"LAN host address" in that file.

Internet rooms (Epic Online Services): the Quest port uses its own Epic product, shared with the PC fork
https://github.com/cyclone018/RETUBED-Coop-Cross, not the original mod's. Epic only starts when you choose
Network > Internet (or online raids); LAN stays the default. Rooms on the original mod's Epic product
can't be seen from the Quest; use LAN or Tailscale for those.

Source and builds: https://github.com/cyclone018/RETUBED-Coop-Quest
