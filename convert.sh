#!/bin/sh
# Converts work/coop_upstream/src -> work/coop_quest/src and builds work/coop_quest/bin/RetubedCoop.dll.
set -e
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
N=tools/dl/nuget
# Internet rooms need Epic's SDK and this project's keys (epic_private/, never committed): build the SDK for Android.
EOS=""
if [ -f epic_private/epic-keys.txt ] && ls -d epic_private/eos-1* >/dev/null 2>&1; then
  tools/dotnet/dotnet build coop_port/eos -c Release -o work/eos_cs > work/eos_cs.log 2>&1
  export COOP_EPIC=1; EOS=work/eos_cs/EOSSDK.Bindings.dll
fi
tools/dotnet/dotnet run --project coop_port/convert -c Release -- work/coop_upstream/src work/coop_quest/src work/interop \
  coop_port/compat tools/dl/bepinex/BepInEx/core $N/newtonsoft.json/lib/netstandard2.0/Newtonsoft.Json.dll \
  $N/concentus/lib/netstandard1.0/Concentus.dll $EOS
tools/dotnet/dotnet build coop_port/quest -c Release -o work/coop_quest/bin > work/coop_quest/build.log 2>&1 || true
grep "error CS" work/coop_quest/build.log | sed -E 's/ \[.*$//' | sort -u > work/coop_quest/errors.txt || true
echo "$(wc -l < work/coop_quest/errors.txt) errors (work/coop_quest/errors.txt)"
