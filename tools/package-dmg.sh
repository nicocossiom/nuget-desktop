#!/usr/bin/env bash
# Convert a Velopack installer to a drag-and-drop disk image on macOS.
set -euo pipefail
if [[ $# != 2 || ! -f "$1" || "$2" != *.dmg ]]; then
    echo "Usage: bash tools/package-dmg.sh INPUT.pkg OUTPUT.dmg" >&2
    exit 2
fi
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
pkgutil --expand-full "$1" "$work/unpacked"
bundle=$(find "$work/unpacked" -name 'NuGet Desktop.app' -type d -prune -print)
test -d "$bundle"
mkdir "$work/image"
app="$work/image/NuGet Desktop.app"
ditto "$bundle" "$app"
plist="$app/Contents/Info.plist"
plutil -replace CFBundleDocumentTypes -json '[{"CFBundleTypeName":"NuGet package","CFBundleTypeRole":"Viewer","LSHandlerRank":"Alternate","CFBundleTypeExtensions":["nupkg","snupkg","nuspec"]}]' "$plist"
# Native Apple silicon code needs a valid signature. This is local signing only.
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"
ln -s /Applications "$work/image/Applications"
hdiutil create -quiet -volname "NuGet Desktop" -srcfolder "$work/image" -fs HFS+ -format UDZO "$2"
hdiutil verify "$2"
