#!/bin/bash
# Builds the PC cross-play fork (https://github.com/cyclone018/RETUBED-Coop) on Linux, the way its scripts/Build.ps1
# does on Windows, with this project's Epic keys and SDK (epic_private, never committed):
#   - references: RETUBED's Managed DLLs and BepInEx core (copied from a RETUBED install into work/retubed_ref)
#   - Concentus.dll and LionManOfGod's embedded mods: the files Build.ps1 downloads, checked against its hashes
# Output: work/pcfork/out/ (RetubedCoop.dll, Concentus.dll, EOSSDK-Win64-Shipping.dll, notices, Voices).
set -euo pipefail
cd "$(dirname "$0")/../.."
FORK=${FORK:-$HOME/Desktop/RETUBED-Coop-fork}
REF=work/retubed_ref; W=work/pcfork; OUT=$W/out
SDK=$(ls -d epic_private/eos-1* | tail -1)
CSC=$(ls tools/dotnet/sdk/*/Roslyn/bincore/csc.dll | tail -1)
[ -f epic_private/epic-keys.txt ] || { echo "no epic_private/epic-keys.txt"; exit 1; }
check(){ [ "$(sha256sum "$1" | cut -d' ' -f1)" = "${2,,}" ] || { echo "unexpected $1"; exit 1; }; }
check $W/Concentus.dll 244A492639438609B88AC942A7694BA587BDF7693034E09F22436509C801E496
check $W/mods/DispenserAmmo.dll 2FF0F925BEC30357712782BEDAAC1B0397F767B131AABDB15086E6A7924F43BA
check $W/mods/FacilityShuffle.dll E6657A12272541E51E34DE7F8B77205D29B4BBA345A600CAEA6E1BA50A3515F9
check $W/mods/HitFeedback.dll 2B9A0BD2290255044443E057D0D53A4854DF7E5DDDB59BE723DCCBBE3A6AA2AD
check $W/mods/QuietFacility.dll 6592799AD09E2007601FF2D84FC0C5786441B4D46895481B42C3BA50FD0A9ED8
check $W/mods/SprintBob.dll 4517DE75618999C57663C3F70EC0EB9D0C3BE436DC4D6FA84849338665035867
rm -rf "$OUT"; mkdir -p "$OUT/Voices"
RSP=$W/compile.rsp; : > $RSP
{ ls $REF/Managed/*.dll; echo $REF/core/BepInEx.dll; echo $REF/core/0Harmony.dll; echo $REF/core/Mono.Cecil.dll; echo $W/Concentus.dll; } \
  | LC_ALL=C sort | sed 's/.*/-r:"&"/' >> $RSP
for f in $(ls $FORK/assets/guide/* $FORK/assets/clothes/* $FORK/assets/bots/* $FORK/assets/voices/* | grep -E '\.(png|wav|txt)$' | LC_ALL=C sort -t/ -k99); do
  echo "-resource:\"$f\",guide/$(basename "$f")" >> $RSP; done
ls $FORK/assets/voices/*.zip >/dev/null 2>&1 && cp $FORK/assets/voices/*.zip "$OUT/Voices/" || true
for f in $(ls $W/mods/*.dll | LC_ALL=C sort); do echo "-resource:\"$f\",mods/$(basename "$f")" >> $RSP; done
echo '-define:COOP_EPIC;EOS_PLATFORM_WINDOWS_64' >> $RSP; echo '-unsafe' >> $RSP
echo "-resource:\"epic_private/epic-keys.txt\",epic/keys" >> $RSP
{ find $FORK/src -name '*.cs' | LC_ALL=C sort; find $SDK/SDK/Source -name '*.cs' | LC_ALL=C sort; } | sed 's/.*/"&"/' >> $RSP
tools/dotnet/dotnet "$CSC" -noconfig -nologo -nostdlib+ -deterministic+ "-pathmap:$(realpath $FORK)=/_/coop,$(realpath $SDK)=/_/epic" \
  -target:library -optimize+ -nowarn:1701,1702,1591,0649 "-out:$OUT/RetubedCoop.dll" "@$RSP"
cp $W/Concentus.dll "$SDK/SDK/Bin/EOSSDK-Win64-Shipping.dll" "$OUT/"
cp $FORK/LICENSE "$OUT/LICENSE"; cp $FORK/package/THIRD-PARTY-NOTICES.txt "$OUT/" 2>/dev/null || true
cp "$SDK/ThirdPartyNotices/ThirdPartySoftwareNotice.txt" "$OUT/EPIC-THIRD-PARTY-NOTICES.txt"
cp $FORK/package/manifest.json "$OUT/"
ls -la "$OUT"
