#!/bin/bash
# Puts a built Chronokeep in Chronokeep.app. Opening the program on its own opens Terminal as well, the app doesn't.
#
# Usage: packaging/macos/build-app.sh VERSION BUILD_DIR APP
#   VERSION    the version of the app, a leading "v" is fine (v2.0.0)
#   BUILD_DIR  the output of dotnet build or dotnet publish
#   APP        the app to make, replacing any that's there. It can be in BUILD_DIR.
#
# Building the program on a Mac runs this, and build-dmg.sh uses it to make the app in a release.
#
# Run it on a Mac, from the repository root.
set -euo pipefail

if [ $# -ne 3 ]; then
    echo "Usage: $0 VERSION BUILD_DIR APP" >&2
    exit 1
fi

VERSION="${1#v}"
BUILD_DIR="$2"
APP="$3"
# CFBundleShortVersionString only allows numbers and dots, so drop anything like -3-gabc123.
BUNDLE_VERSION="${VERSION%%-*}"

if [ "${APP##*.}" != "app" ]; then
    echo "$APP has to end in .app." >&2
    exit 1
fi
if [ ! -x "$BUILD_DIR/Chronokeep" ]; then
    echo "No Chronokeep executable in $BUILD_DIR." >&2
    exit 1
fi

ICON_DIR="$(mktemp -d)"
trap 'rm -rf "$ICON_DIR"' EXIT

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
# -p keeps file permissions, like the executable bit. -c shares the files' space on the disk instead of copying them,
# when the disk can.
find "$BUILD_DIR" -mindepth 1 -maxdepth 1 ! -name "*.app" -exec cp -cRp {} "$APP/Contents/MacOS/" \;
sed "s/__VERSION__/$BUNDLE_VERSION/g" packaging/macos/Info.plist > "$APP/Contents/Info.plist"

# Make the app icon from the 1024x1024 PNG. It's the program's icon in the shape Apple uses (a rounded 824x824
# square with a margin around it), since macOS shrinks any other shape and puts it on a plain background.
ICONSET="$ICON_DIR/Chronokeep.iconset"
mkdir -p "$ICONSET"
for size in 16 32 128 256 512; do
    sips -z $size $size Chronokeep/icon-mac.png --out "$ICONSET/icon_${size}x${size}.png" >/dev/null
    double=$((size * 2))
    sips -z $double $double Chronokeep/icon-mac.png --out "$ICONSET/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/Chronokeep.icns"
