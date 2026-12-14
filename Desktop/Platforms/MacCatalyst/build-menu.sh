#!/usr/bin/env bash
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
contents="${1:?Expected path to ShijuMenu.app}/Contents"
mkdir -p "$contents/MacOS"
xcrun --sdk macosx clang -fobjc-arc -fblocks -Os -arch arm64 -arch x86_64 \
    -mmacosx-version-min=12.0 -framework Cocoa -framework Carbon \
    -framework ApplicationServices "$src/MenuHost.m" -o "$contents/MacOS/ShijuMenu"
cp "$src/MenuInfo.plist" "$contents/Info.plist"
