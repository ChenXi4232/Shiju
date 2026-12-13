#!/usr/bin/env bash
# Local development build. Leaves distribution signing and notarization to the developer.
set -euo pipefail
cd "$(dirname "$0")"
if [[ "$(uname -s)" != Darwin ]]; then
    echo 'Run on macOS with Xcode and the .NET 10 maui-maccatalyst workload.' >&2
    exit 2
fi
xcrun --sdk macosx --find clang >/dev/null
case "$(uname -m)" in
    arm64) rid=maccatalyst-arm64 ;;
    x86_64) rid=maccatalyst-x64 ;;
    *) echo 'Unknown Mac architecture' >&2; exit 2 ;;
esac
dotnet build Desktop/Shiju.Desktop.csproj -c Debug -f net10.0-maccatalyst -r "$rid" -p:CheckDesktop=false
app="Desktop/bin/Debug/net10.0-maccatalyst/$rid/Shiju.app"
helper="$app/Contents/Helpers/ShijuMenu.app"
if [[ ! -x "$app/Contents/MacOS/Shiju" || ! -x "$helper/Contents/MacOS/ShijuMenu" ]]; then
    echo "Expected both the MAUI app and ShijuMenu under $app" >&2
    exit 1
fi
plutil -lint "$helper/Contents/Info.plist"
echo "Built $app"
echo "Run with: open \"$app\""
