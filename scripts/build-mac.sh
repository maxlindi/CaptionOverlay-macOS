#!/usr/bin/env bash
# Builds CaptionOverlay.app for Apple Silicon (run on a Mac):  scripts/build-mac.sh [version]
# Result: dist/CaptionOverlay.app and dist/CaptionOverlay-<version>-macos-arm64.zip
set -euo pipefail

VERSION="${1:-0.1.0}"
# CI passes the branch name (e.g. "main") on non-tag runs; an invalid version makes the NuGet restore fail silently.
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+([-+][0-9A-Za-z.-]+)?$ ]] || VERSION="0.1.0"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DIST="$ROOT/dist"
APP="$DIST/CaptionOverlay.app"
cd "$ROOT"

echo "==> Engine (transcribe.cpp, Metal)"
[ -f native/transcribe/libtranscribe.dylib ] || bash scripts/fetch-transcribe-mac.sh

echo "==> Audio helper (Swift, ScreenCaptureKit)"
(cd macos/captionaudio && swift build -c release --arch arm64)
HELPER="macos/captionaudio/.build/arm64-apple-macosx/release/captionaudio"

echo "==> App (dotnet publish, self-contained)"
rm -rf "$DIST"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
dotnet publish src/CaptionOverlay.App -c Release -r osx-arm64 --self-contained true \
  -p:PublishSingleFile=false -p:DebugType=none -p:Version="$VERSION" -o "$APP/Contents/MacOS"

mkdir -p "$APP/Contents/MacOS/helper"
cp "$HELPER" "$APP/Contents/MacOS/helper/captionaudio"
chmod +x "$APP/Contents/MacOS/helper/captionaudio" "$APP/Contents/MacOS/CaptionOverlay"

echo "==> Icon"
ICONSET="$DIST/icon.iconset"
mkdir -p "$ICONSET"
SRC="src/CaptionOverlay.App/Assets/app-1024.png"
for s in 16 32 128 256 512; do
  sips -z $s $s "$SRC" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  sips -z $((s*2)) $((s*2)) "$SRC" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"
rm -rf "$ICONSET"

echo "==> Info.plist"
sed "s/__VERSION__/$VERSION/g" packaging/Info.plist > "$APP/Contents/Info.plist"

echo "==> Signing (ad-hoc, with permission entitlements)"
codesign --force --deep --sign - --options runtime --entitlements packaging/CaptionOverlay.entitlements \
  "$APP/Contents/MacOS/helper/captionaudio"
codesign --force --deep --sign - --options runtime --entitlements packaging/CaptionOverlay.entitlements "$APP"

echo "==> Zip"
(cd "$DIST" && ditto -c -k --keepParent CaptionOverlay.app "CaptionOverlay-$VERSION-macos-arm64.zip")
shasum -a 256 "$DIST/CaptionOverlay-$VERSION-macos-arm64.zip" | tee "$DIST/SHA256SUMS.txt"
echo "Done: $APP"
