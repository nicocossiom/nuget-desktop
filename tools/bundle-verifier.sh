#!/usr/bin/env bash
# Build the standalone verifier on the target host. Never run this during app startup.
set -euo pipefail
out=$1
rid=$2
case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) host=linux-x64 ;;
    Linux-aarch64) host=linux-arm64 ;;
    Darwin-x86_64) host=osx-x64 ;;
    Darwin-arm64) host=osx-arm64 ;;
    *) echo "Unsupported verifier build host" >&2; exit 1 ;;
esac
[[ "$host" == "$rid" ]] || { echo "Build $rid on a matching host" >&2; exit 1; }

version=2.13
digest=ee95638b8bec0c019ddf28cb14988645abbd180dcd017536338b7d0d5eaaea96
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
source_dir="$work/osslsigncode-$version"
notices="$out/third-party/osslsigncode"
mkdir -p "$notices"
archive="$notices/osslsigncode-$version.tar.gz"
if [[ ! -f "$archive" ]]; then
    curl -fsSL --retry 3 "https://codeload.github.com/mtrojnar/osslsigncode/tar.gz/refs/tags/$version" -o "$work/source.tar.gz"
    archive="$work/source.tar.gz"
fi
actual=$(cmake -E sha256sum "$archive")
[[ "${actual%% *}" == "$digest" ]] || { echo "Invalid osslsigncode source checksum" >&2; exit 1; }
tar -xzf "$archive" -C "$work"
options=(-DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=OFF -DCMAKE_SKIP_RPATH=ON)
if [[ "$rid" == osx-* ]]; then
    openssl=$(brew --prefix openssl@3)
    options+=("-DOPENSSL_ROOT_DIR=$openssl" -DOPENSSL_USE_STATIC_LIBS=TRUE)
    cp "$openssl/LICENSE.txt" "$notices/OpenSSL-LICENSE.txt"
fi
cmake -S "$source_dir" -B "$work/build" "${options[@]}"
cmake --build "$work/build" --target osslsigncode --parallel 2
exe="$work/build/osslsigncode"
if [[ "$rid" == osx-* ]] && otool -L "$exe" | grep -Eq 'lib(crypto|ssl)|/opt/homebrew|/usr/local/'; then
    echo "Unexpected external macOS verifier dependency" >&2; exit 1
fi
"$exe" --version
install -m 755 "$exe" "$out/osslsigncode"
cp "$source_dir"/{COPYING,LICENSE}.txt "$notices/"
cp "$0" "$notices/"
if [[ "$archive" == "$work/source.tar.gz" ]]; then
    cp "$archive" "$notices/osslsigncode-$version.tar.gz"
fi
