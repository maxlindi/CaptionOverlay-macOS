#!/usr/bin/env bash
# Downloads the transcribe.cpp native library (MIT, Metal) for Apple Silicon into native/transcribe.
set -euo pipefail

VERSION=0.5.1
NAME="transcribe-native-${VERSION}-macos-arm64-metal.tar.gz"
SHA256=a8022e3573ce3fb0dc22731c828c9a2620b3cab5fb98c34fb8b995e6ad202daa
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TARGET="$ROOT/native/transcribe"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

curl -fL --retry 3 -o "$WORK/$NAME" "https://github.com/handy-computer/transcribe.cpp/releases/download/v${VERSION}/${NAME}"
ACTUAL="$(shasum -a 256 "$WORK/$NAME" | cut -d' ' -f1)"
if [ "$ACTUAL" != "$SHA256" ]; then
  echo "Checksum mismatch for $NAME (got $ACTUAL)" >&2
  exit 1
fi
tar -xzf "$WORK/$NAME" -C "$WORK"
mkdir -p "$TARGET"
cp -R "$WORK"/transcribe-native-macos-arm64-metal/* "$TARGET/"
echo "transcribe.cpp $VERSION ready in $TARGET"
