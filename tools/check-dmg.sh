#!/usr/bin/env bash
# Run only on a clean macOS CI runner. Leave the installed app for smoke tests.
set -euo pipefail
mount=$(mktemp -d)
hdiutil attach -readonly -nobrowse -mountpoint "$mount" "$1"
trap 'hdiutil detach "$mount"' EXIT
test "$(readlink "$mount/Applications")" = /Applications
app="/Applications/NuGet Desktop.app"
test ! -e "$app"
sudo -n ditto "$mount/NuGet Desktop.app" "$app"
hdiutil detach "$mount"
trap - EXIT
codesign --verify --deep --strict "$app"
for name in NuGetDesktop osslsigncode; do
    binary="$app/Contents/MacOS/$name"
    test -x "$binary"
    lipo "$binary" -verify_arch "$(uname -m)"
done
"$app/Contents/MacOS/osslsigncode" --version
