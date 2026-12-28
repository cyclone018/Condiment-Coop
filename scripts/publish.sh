#!/bin/bash
# Builds the Quest port and publishes it, in one go:
#   1. converts upstream and builds (convert.sh; with Epic when epic_private has the SDK and keys)
#   2. packages BepInEx/plugins/RetubedCoop/ into RetubedCoop.zip
#   3. Condiment-Mods: replaces mods/retubed-coop's zip, sets the version, rebuilds the index, commits and pushes
#   4. this repository: tags v<version> and makes a GitHub release with the zip
# Usage: scripts/publish.sh <version> <notes.md>     e.g. scripts/publish.sh 0.46.0-quest-POC.7 notes.md
# The notes must list the changes since the previous release. Nothing is published if any step fails.
set -euo pipefail
VERSION=${1:?version, e.g. 0.46.0-quest-POC.7}
NOTES=$(realpath "${2:?release notes file (changes since the last release)}")
REPO=${PORT_REPO:-cyclone018/RETUBED-Coop-Quest}
MODS=${CONDIMENT_MODS:-$HOME/Desktop/Condiment-Mods}
IDENT=(-c user.name=cyclone018 -c user.email=71578464+cyclone018@users.noreply.github.com)
PUSH=(-c 'credential.helper=!gh auth git-credential')
cd "$(dirname "$0")/.."
PORT=$(pwd); WS=$(realpath ..)

[ -z "$(git status --porcelain)" ] || { echo "commit the port's changes first"; exit 1; }
git rev-parse "v$VERSION" >/dev/null 2>&1 && { echo "v$VERSION exists already"; exit 1; }
[ -s "$NOTES" ] || { echo "empty notes"; exit 1; }

# 1. build
EPIC=no
if [ -f "$WS/epic_private/epic-keys.txt" ] && ls -d "$WS"/epic_private/eos-1* >/dev/null 2>&1; then
  EPIC=yes; "$PORT/scripts/build_eos_java.sh"
fi
"$PORT/convert.sh"
[ ! -s "$WS/work/coop_quest/errors.txt" ] || { echo "build errors: $WS/work/coop_quest/errors.txt"; exit 1; }

# 2. package
STAGE="$WS/work/coop_package"; rm -rf "$STAGE"
D="$STAGE/BepInEx/plugins/RetubedCoop"; mkdir -p "$D"
B="$WS/work/coop_quest/bin"
cp "$B/RetubedCoop.dll" "$B/RetubedCoop.pdb" "$B/Concentus.dll" "$B/Newtonsoft.Json.dll" "$D/"
cp package/README.txt package/LICENSE.txt "$D/"
cp package/THIRD-PARTY-NOTICES.txt "$D/"
if [ $EPIC = yes ]; then
  cp "$WS/work/eos_cs/EOSSDK.Bindings.dll" "$WS/work/eos_android/eos.dex" "$WS/work/eos_android/libEOSSDK.so" "$D/"
  { echo; echo "Epic Online Services SDK (EOSSDK.Bindings.dll, eos.dex, libEOSSDK.so), (c) Epic Games, Inc."; echo;
    cat "$WS"/epic_private/eos-android/ThirdPartyNotices/ThirdPartySoftwareNotice.txt; } >> "$D/THIRD-PARTY-NOTICES.txt"
fi
# words that must never ship (names, mail, paths), one per line, in a file outside the repository
PRIVATE="$WS/epic_private/private-strings.txt"
[ -s "$PRIVATE" ] || { echo "missing $PRIVATE (words that must not be in a release)"; exit 1; }
while IFS= read -r s; do
  [ -n "$s" ] || continue
  if grep -rqaF -- "$s" "$STAGE"; then echo "a private string from $PRIVATE is in the package"; exit 1; fi
done < "$PRIVATE"
ZIP="$WS/work/RetubedCoop.zip"; rm -f "$ZIP"
(cd "$STAGE" && zip -q -r -X "$ZIP" BepInEx)
echo "package: $ZIP ($(du -h "$ZIP" | cut -f1)), internet rooms: $EPIC"

# 3. Condiment-Mods
cd "$MODS"
git pull -q --ff-only "${PUSH[@]}"
cp "$ZIP" mods/retubed-coop/RetubedCoop.zip
python3 - "$VERSION" <<'PY'
import json, sys
p = 'mods/retubed-coop/mod.json'; m = json.load(open(p))
m['version'] = sys.argv[1]
json.dump(m, open(p, 'w'), indent=2); open(p, 'a').write('\n')
PY
python3 scripts/build_index.py
git add -A
git "${IDENT[@]}" commit -q -F - <<MSG
RETUBED Co-op (Quest port) $VERSION

$(cat "$NOTES")

Release: https://github.com/$REPO/releases/tag/v$VERSION
MSG
git "${PUSH[@]}" push -q

# 4. release
cd "$PORT"
git "${IDENT[@]}" tag -a "v$VERSION" -m "RETUBED Co-op (Quest port) $VERSION"
git "${PUSH[@]}" push -q origin HEAD "v$VERSION"
gh release create "v$VERSION" "$ZIP" --repo "$REPO" --title "RETUBED Co-op (Quest port) $VERSION" --notes-file "$NOTES"
echo "published $VERSION"
