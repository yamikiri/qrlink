#!/bin/sh
# Builds QrLinkReader.apk on Ubuntu or Debian, without Android Studio. Tools:
#   sudo apt install default-jdk-headless aapt apksigner zipalign dalvik-exchange libandroid-23-java
# Usage: KEYSTORE=file.keystore KEYPASS=password ./build.sh
# Updates install over the earlier app only when they are signed with the same key file.
set -e
cd "$(dirname "$0")"
SDK=/usr/lib/android-sdk/platforms/android-23/android.jar
rm -rf build && mkdir -p build/gen build/classes
aapt package -f -m -J build/gen -M AndroidManifest.xml -S res -A assets -I "$SDK" -F build/app.apk
javac -nowarn -source 8 -target 8 -encoding UTF-8 -bootclasspath "$SDK" -d build/classes build/gen/app/qrlink/reader/R.java src/app/qrlink/reader/*.java
dalvik-exchange --dex --min-sdk-version=26 --output=build/classes.dex build/classes
(cd build && aapt add app.apk classes.dex)
zipalign -f 4 build/app.apk build/aligned.apk
apksigner sign --ks "$KEYSTORE" --ks-pass env:KEYPASS --out QrLinkReader.apk build/aligned.apk
apksigner verify --verbose QrLinkReader.apk
