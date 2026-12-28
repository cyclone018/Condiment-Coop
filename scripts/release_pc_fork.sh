#!/bin/bash
# Builds the PC cross-play fork (scripts/build_pc_fork.sh) and releases it on https://github.com/cyclone018/RETUBED-Coop-Cross:
# packages it like upstream's scripts/Package.ps1 (without the Voices recordings, which aren't in the repository),
# tags the fork's current commit v<version> and makes a GitHub release with the zip.
# Usage: scripts/release_pc_fork.sh <version> <notes.md>     e.g. scripts/release_pc_fork.sh 0.46.0-cmod.1 notes.md
# The notes must list the changes since the previous release.
set -euo pipefail
VERSION=${1:?version, e.g. 0.46.0-cmod.1}
NOTES=$(realpath "${2:?release notes file}")
FORK=${FORK:-$HOME/Desktop/RETUBED-Coop-fork}; REPO=${FORK_REPO:-cyclone018/RETUBED-Coop-Cross}
IDENT=(-c user.name=cyclone018 -c user.email=71578464+cyclone018@users.noreply.github.com)
PUSH=(-c 'credential.helper=!gh auth git-credential')
cd "$(dirname "$0")/../.."; WS=$(pwd)
[ -s "$NOTES" ] || { echo "empty notes"; exit 1; }
[ -z "$(git -C "$FORK" status --porcelain)" ] || { echo "commit the fork's changes first"; exit 1; }
git -C "$FORK" rev-parse "v$VERSION" >/dev/null 2>&1 && { echo "v$VERSION exists already"; exit 1; }
grep -q '"github": "cyclone018/RETUBED-Coop-Cross"' "$FORK/package/manifest.json" || { echo "manifest.json does not update from the fork"; exit 1; }

FORK="$FORK" coop_port/scripts/build_pc_fork.sh >/dev/null
OUT=work/pcfork/out; STAGE=work/pcfork/release; rm -rf "$STAGE"; mkdir -p "$STAGE"
cp "$OUT/RetubedCoop.dll" "$OUT/Concentus.dll" "$OUT/EOSSDK-Win64-Shipping.dll" "$OUT/EPIC-THIRD-PARTY-NOTICES.txt" \
   "$FORK/LICENSE" "$FORK/package/THIRD-PARTY-NOTICES.txt" "$FORK/package/manifest.json" "$STAGE/"
PRIVATE=epic_private/private-strings.txt
[ -s "$PRIVATE" ] || { echo "missing $PRIVATE"; exit 1; }
while IFS= read -r s; do [ -z "$s" ] || ! grep -rqaF -- "$s" "$STAGE" || { echo "a private string is in the package"; exit 1; }; done < "$PRIVATE"
ZIP="$WS/work/pcfork/RETUBED-Coop-crossplay-$VERSION.zip"; rm -f "$ZIP"
(cd "$STAGE" && zip -q -X "$ZIP" *)
echo "package: $ZIP ($(du -h "$ZIP" | cut -f1)) sha256 $(sha256sum "$ZIP" | cut -c1-64)"

cd "$FORK"
git "${IDENT[@]}" tag -a "v$VERSION" -m "RETUBED-Coop cross-play fork $VERSION"
git "${PUSH[@]}" push -q origin HEAD "v$VERSION"
gh release create "v$VERSION" "$ZIP" --repo "$REPO" --title "RETUBED-Coop cross-play fork $VERSION" --notes-file "$NOTES"
echo "released $VERSION"
