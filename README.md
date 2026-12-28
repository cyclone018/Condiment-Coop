# RETUBED Co-op for the Quest

The co-op mod [Multiplayer by LionManOfGod (RETUBED-Coop)](https://github.com/LionManOfGod/RETUBED-Coop), ported to
**Hotdogs, Horseshoes & Hand Grenades 2 on Meta Quest** through [Condiment Standalone](https://github.com/cyclone018/Condiment-Standalone).

> Unofficial. LionManOfGod doesn't make or support this port. Report problems here, not upstream.

## Install

1. Patch the game with [Condiment Standalone](https://github.com/cyclone018/Condiment-Standalone) (0.1.1 or newer).
2. In its **Mods** tab, install **RETUBED Co-op (Quest port)**. Updates show up there too.

Every build is also attached to this repository's [releases](https://github.com/cyclone018/RETUBED-Coop-Quest/releases).

## Playing with PC players

| Over | With | How |
| --- | --- | --- |
| LAN | RETUBED-Coop on a PC | Turn on cross-play in the co-op settings, try the code once, join again |
| Internet (Epic) | Quest players, and PCs on the [cross-play fork](https://github.com/cyclone018/RETUBED-Coop-Cross) | Network → Internet |
| Tailscale | Anyone on your tailnet | Put the host's Tailscale IP in "LAN host address" |

Internet rooms run on this project's own Epic product, not the original mod's, so they're separate from rooms
opened with the original mod. Epic only starts when a player chooses the internet; LAN is the default.

## How it works

This isn't a hand port. It's a **converter** that turns the PC mod's source (BepInEx 5, Mono) into a build for the
Quest (BepInEx 6, IL2CPP). It converts **our PC fork, [RETUBED-Coop-Cross](https://github.com/cyclone018/RETUBED-Coop-Cross)**,
not the original: the fork takes LionManOfGod's releases when we choose to, and the Quest port follows the fork, so the
PC and Quest builds of a version always match.

- `convert/`: a Roslyn converter. Each pass rewrites one kind of thing the Quest build can't run as written
  (field access, IL2CPP collections, Unity math, saves, coroutines...). See the comment at the top of each pass.
- `compat/`: the runtime layer the converted code calls into.
- `edits/`: hand edits for what no pass can express, each with the reason above it.
- `android/eos/`: the Java side of Epic's Android SDK (stand-ins for the androidx classes it expects, and the boot class).
- `quest/`, `eos/`: the projects for the plugin and for Epic's C# SDK built for Android.
- `PLAN.md`: notes from the port.

## Building

Builds need things that never go in this repository: your own copy of the game's generated IL2CPP wrappers, BepInEx 6
(IL2CPP), the .NET 8 SDK, and for internet rooms Epic's SDK and the product's keys. The scripts expect this
repository as `coop_port/` inside a workspace:

```
workspace/
  coop_port/              this repository
  tools/dotnet/           .NET 8 SDK
  tools/dl/bepinex/       BepInEx 6 IL2CPP (be.794)
  tools/dl/nuget/         Newtonsoft.Json, Concentus
  tools/dl/r8-*/          R8 (Epic's Java part)
  tools/dl/platform34/    android.jar (API 34)
  work/interop/           the game's IL2CPP wrappers (from your own copy of the game)
  work/coop_upstream/     a checkout of RETUBED-Coop-Cross (the fork), at the commit to convert
  work/coop_assets/       upstream's assets
  epic_private/           Epic SDK zips unpacked (eos-1.*, eos-android) and epic-keys.txt
```

- `./coop_port/convert.sh` converts and builds `work/coop_quest/bin/RetubedCoop.dll`.
- `coop_port/scripts/build_pc_fork.sh` builds the PC fork on Linux (needs RETUBED's Managed and BepInEx core DLLs in
  `work/retubed_ref/`), and `coop_port/scripts/release_pc_fork.sh <version> <notes.md>` releases it on the fork.
- `coop_port/scripts/publish.sh <version> <notes.md>` builds, packages and publishes a version in one go:
  it updates the mod in [Condiment-Mods](https://github.com/cyclone018/Condiment-Mods) and makes a release here.
  The notes must list the changes since the previous release.

## License

MIT, see [LICENSE](LICENSE). RETUBED-Coop is © LionManOfGod (MIT). Releases also include the Concentus voice codec
and, with internet rooms, Epic Online Services' SDK, under their own terms (THIRD-PARTY-NOTICES.txt in the package).
