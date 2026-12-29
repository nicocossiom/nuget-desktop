#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 3 || ! $1 =~ ^([0-9]+[.][0-9]+[.][0-9]+)-preview[.]([0-9]+)$ ]]; then
    echo "Usage: bash tools/package-linux.sh 1.1.0-preview.2 PUBLISH_DIR OUTPUT_DIR" >&2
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

case "$(uname -m)" in
    x86_64) arch=x64; export PACKAGE_ARCH=amd64; machine="Advanced Micro Devices X86-64" ;;
    aarch64) arch=arm64; export PACKAGE_ARCH=arm64; machine=AArch64 ;;
    *) echo "Unsupported Linux architecture" >&2; exit 1 ;;
esac
for file in "$APP_DIR"/{NuGetDesktop,osslsigncode,*.so}; do
    LC_ALL=C readelf -h "$file" | grep -F 'Machine:' | grep -Fq "$machine" || {
        echo "Expected a native $arch binary: $file" >&2
        exit 1
    }
done

stage=$(mktemp -d)
trap 'rm -rf -- "$stage"' EXIT
cp -R "$APP_DIR" "$stage/app"
cp tools/linux/{nuget-desktop.desktop,nfpm.yaml} src/Assets/NuGetDesktop.png "$stage/"
cd "$stage"
base="NuGetDesktop-$1-linux-$arch"
tar -czf "$output/$base.tar.gz" -C app .
PACKAGE_VERSION="$version~preview.$preview" PACKAGE_RELEASE="" nfpm package -f nfpm.yaml -p deb -t "$output/$base.deb"
PACKAGE_VERSION="$version" PACKAGE_RELEASE="0.preview.$preview" nfpm package -f nfpm.yaml -p rpm -t "$output/$base.rpm"
(cd "$output" && sha256sum "$base.deb" "$base.rpm" "$base.tar.gz" > "$base.sha256")
