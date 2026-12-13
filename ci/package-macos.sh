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

# Let the SDK sign nested code (including ShijuMenu) before signing the outer app.
dotnet build "$project" -c Release -f "$framework" \
    -p:CheckDesktop=false -p:ShijuUniversal=true -p:CreatePackage=false \
    -p:EnableCodeSigning=true -p:CodesignKey=- -p:CodesignRequireProvisioningProfile=false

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

# Package the same verified copy in both formats. Keep the Applications link
# outside Shiju.app so it never becomes part of the signed bundle.
work=$(mktemp -d "${TMPDIR:-/tmp}/shiju-package.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
stage="$work/image"
app="$stage/Shiju.app"
mkdir "$stage"
ditto "Desktop/bin/Release/$framework/Shiju.app" "$app"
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
