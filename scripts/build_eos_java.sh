#!/bin/sh
# Builds eos.dex: Epic's Android Java classes (from epic_private's EOS Android SDK) plus android/eos (stand-ins for the
# androidx classes Epic expects and condiment.eos.Boot), and copies Epic's arm64 libEOSSDK.so next to it.
# Output: $WORKSPACE/work/eos_android/{eos.dex,libEOSSDK.so}. Needs javac and R8 (tools/dl/r8-*/r8-*.jar).
set -e
cd "$(dirname "$0")/../.."
ANDROID_JAR=${ANDROID_JAR:-tools/dl/platform34/android-34/android.jar}
R8=${R8:-$(ls tools/dl/r8-*/r8-*.jar | tail -1)}
AAR=$(ls epic_private/eos-android/SDK/Bin/Android/static-stdc++/aar/*.aar 2>/dev/null | head -1)
[ -n "$AAR" ] || { echo "no EOS Android SDK: unzip EOS-SDK-Android-*.zip to epic_private/eos-android"; exit 1; }
O=work/eos_android
rm -rf "$O"; mkdir -p "$O/classes" "$O/aar"
(cd "$O/aar" && unzip -q -o "../../../$AAR" classes.jar jni/arm64-v8a/libEOSSDK.so)
javac -nowarn -Xlint:-options --release 11 -cp "$ANDROID_JAR:$O/aar/classes.jar" -d "$O/classes" $(find coop_port/android/eos/src -name '*.java')
(cd "$O/classes" && jar cf ../stubs.jar .)
java -cp "$R8" com.android.tools.r8.D8 --release --min-api 29 --lib "$ANDROID_JAR" --output "$O" "$O/aar/classes.jar" "$O/stubs.jar"
mv "$O/classes.dex" "$O/eos.dex"
cp "$O/aar/jni/arm64-v8a/libEOSSDK.so" "$O/"
echo "built $O/eos.dex and $O/libEOSSDK.so"
