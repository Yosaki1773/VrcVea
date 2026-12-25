#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT_DIR="${1:-$SCRIPT_DIR/build}"
mkdir -p "$OUT_DIR"

SDK_PATH="$(xcrun --sdk iphoneos --show-sdk-path)"
OUT_DYLIB="$OUT_DIR/ArcPracticePlugin.dylib"

xcrun --sdk iphoneos clang++ \
  -arch arm64 \
  -isysroot "$SDK_PATH" \
  -miphoneos-version-min=12.4 \
  -std=c++17 \
  -fobjc-arc \
  -O2 \
  -dynamiclib \
  -install_name "@rpath/ArcPracticePlugin.dylib" \
  -framework Foundation \
  -framework CoreFoundation \
  -framework CoreGraphics \
  -framework QuartzCore \
  -framework UIKit \
  -o "$OUT_DYLIB" \
  "$SCRIPT_DIR/src/ArcPracticeProbe.mm"

codesign --force --sign - --timestamp=none "$OUT_DYLIB"
file "$OUT_DYLIB"
otool -L "$OUT_DYLIB"
codesign -dvv "$OUT_DYLIB" 2>&1 || true
shasum -a 256 "$OUT_DYLIB" | tee "$OUT_DYLIB.sha256"
