#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 3 || ! $1 =~ ^([0-9]+[.][0-9]+[.][0-9]+)-preview[.]([0-9]+)$ ]]; then
    echo "Usage: bash tools/package-linux.sh 1.1.0-preview.1 PUBLISH_DIR OUTPUT_DIR" >&2
    exit 2
fi
version=${BASH_REMATCH[1]}
preview=${BASH_REMATCH[2]}
APP_DIR=$(realpath "$2")
mkdir -p "$3"
output=$(realpath "$3")
cd "$(dirname "$0")/.."
for file in NuGetDesktop osslsigncode; do
    [[ -x "$APP_DIR/$file" ]] || { echo "Missing executable: $file" >&2; exit 1; }
done
[[ "$output/" != "$APP_DIR/"* ]] || { echo "Keep output outside PUBLISH_DIR" >&2; exit 1; }

stage=$(mktemp -d)
trap 'rm -rf -- "$stage"' EXIT
cp -R "$APP_DIR" "$stage/app"
cp tools/linux/{nuget-desktop.desktop,nfpm.yaml} src/Assets/NuGetDesktop.png "$stage/"
cd "$stage"
base="NuGetDesktop-$1-linux-x64"
PACKAGE_VERSION="$version~preview.$preview" PACKAGE_RELEASE="" nfpm package -f nfpm.yaml -p deb -t "$output/$base.deb"
PACKAGE_VERSION="$version" PACKAGE_RELEASE="0.preview.$preview" nfpm package -f nfpm.yaml -p rpm -t "$output/$base.rpm"
(cd "$output" && sha256sum "$base.deb" "$base.rpm" > "$base.sha256")
