#!/usr/bin/env bash
# Test packages for Intel and Apple Silicon. Ad-hoc app signatures do not
# provide Developer ID validation. Both containers are unsigned and unnotarized.
set -euo pipefail
cd "$(dirname "$0")/.."

fail() {
    echo "Error: $*" >&2
    exit 1
}

[[ "$(uname -s)" == Darwin ]] || fail "Run on macOS with Xcode and .NET 10 MAUI."
project=Desktop/Shiju.Desktop.csproj
framework=net10.0-maccatalyst
version=$(xmllint --xpath 'string(/Project/PropertyGroup/ApplicationDisplayVersion)' "$project")
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || fail "Invalid ApplicationDisplayVersion: $version"

verify_bundle() {
    local bundle="$1" executable="$2" identifier="$3"
    local plist="$bundle/Contents/Info.plist" binary="$bundle/Contents/MacOS/$executable"
    [[ -x "$binary" ]] || fail "Missing executable: $binary"
    plutil -lint "$plist"
    [[ "$(plutil -extract CFBundleIdentifier raw -o - "$plist")" == "$identifier" ]] ||
        fail "Expected bundle identifier $identifier in $plist"
    [[ "$(plutil -extract CFBundleExecutable raw -o - "$plist")" == "$executable" ]] ||
        fail "Expected executable $executable in $plist"
    xcrun lipo -info "$binary"
    xcrun lipo "$binary" -verify_arch arm64 x86_64 || fail "Expected a universal binary: $binary"
    codesign --verify --strict --deep --all-architectures --verbose=2 "$bundle"
}

work=$(mktemp -d "${TMPDIR:-/tmp}/shiju-package.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
# Compile and verify the helper before the longer per-architecture MAUI builds.
helper="$work/ShijuMenu.app"
bash Desktop/Platforms/MacCatalyst/build-menu.sh "$helper"
codesign --force --sign - --timestamp=none "$helper"
verify_bundle "$helper" ShijuMenu org.shiju.desktop.menu

dotnet build "$project" -c Release -f "$framework" \
    -p:CheckDesktop=false -p:ShijuUniversal=true -p:ShijuExternalMenu=true -p:CreatePackage=false \
    -p:EnableCodeSigning=true -p:CodesignKey=- -p:CodesignRequireProvisioningProfile=false

# Merge first, embed the already signed helper, then seal the outer bundle.
# Keep the SDK's entitlements and use the same verified app for both packages.
stage="$work/image"
app="$stage/Shiju.app"
mkdir "$stage"
ditto "Desktop/bin/Release/$framework/Shiju.app" "$app"
mkdir -p "$app/Contents/Helpers"
ditto "$helper" "$app/Contents/Helpers/ShijuMenu.app"
codesign --force --sign - --timestamp=none --preserve-metadata=identifier,entitlements,flags,runtime "$app"
verify_bundle "$app/Contents/Helpers/ShijuMenu.app" ShijuMenu org.shiju.desktop.menu
verify_bundle "$app" Shiju org.shiju.desktop
[[ "$(plutil -extract CFBundleShortVersionString raw -o - "$app/Contents/Info.plist")" == "$version" ]] ||
    fail "The built application does not match version $version"

name="Shiju-macOS-universal-$version"
productbuild --component "$app" /Applications "$work/$name.pkg"
ln -s /Applications "$stage/Applications"
hdiutil create -volname "Shiju $version" -srcfolder "$stage" -fs HFS+ -format UDZO "$work/$name.dmg"
mkdir -p dist
mv "$work/$name.pkg" "$work/$name.dmg" dist/
echo "Built dist/$name.pkg and dist/$name.dmg"
