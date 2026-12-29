#!/usr/bin/env bash
# Build a fresh static site using an existing signing key. Never copy key material into the site.
set -euo pipefail
export LC_ALL=C
cd "$(dirname "$0")/.."
: "${SIGNING_FINGERPRINT:?Set the full public fingerprint of the signing key}"
[[ "$SIGNING_FINGERPRINT" =~ ^[[:xdigit:]]{40}$ ]]
version=$(awk -F'"' '/^  version /{print $2}' ../Casks/nuget-desktop.rb)
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
root=$PWD
mkdir site
site=$PWD/site
temp=$(mktemp -d)
trap 'rm -rf -- "$temp"' EXIT
cd "$temp"
for arch in arm64 x64; do
    for ext in deb rpm; do
        file=NuGetDesktop-$version-linux-$arch.$ext
        if [[ -n ${RELEASE_FILES:-} ]]; then
            cp "$RELEASE_FILES/$file" "$file"
        else
            curl --fail --silent --show-error --location --retry 3 "https://github.com/nicocossiom/nuget-desktop/releases/download/v$version/$file" -o "$file"
        fi
        awk -v file="$file" '$2 == file' "$root/linux.sha256" | sha256sum --check
    done
done
gpg --batch --armor --export "$SIGNING_FINGERPRINT" > "$site/nuget-desktop.asc"
test -s "$site/nuget-desktop.asc"
mkdir "$site/apt"
for arch in arm64 x64; do
    deb=NuGetDesktop-$version-linux-$arch.deb
    rpm=NuGetDesktop-$version-linux-$arch.rpm
    if [[ $arch == x64 ]]; then debarch=amd64; rpmarch=x86_64; else debarch=arm64; rpmarch=aarch64; fi
    test "$(dpkg-deb -f "$deb" Package)" = nuget-desktop
    test "$(dpkg-deb -f "$deb" Architecture)" = "$debarch"
    test "$(dpkg-deb -f "$deb" Version)" = "$version"
    cp "$deb" "$site/apt/"
    test "$(rpm -qp --qf '%{NAME}-%{VERSION}-%{ARCH}' "$rpm")" = "nuget-desktop-$version-$rpmarch"
    rpmsign --define "_gpg_name $SIGNING_FINGERPRINT" --define "__gpg /usr/bin/gpg" --addsign "$rpm"
    repo="$site/rpm/$rpmarch"
    mkdir -p "$repo"
    cp "$rpm" "$repo/"
    createrepo_c "$repo"
    gpg --batch -u "$SIGNING_FINGERPRINT" --armor --detach-sign "$repo/repodata/repomd.xml"
done
cd "$site/apt"
apt-ftparchive packages . > Packages
gzip -n -9 -c Packages > Packages.gz
apt-ftparchive -o APT::FTPArchive::Release::Origin="NuGet Desktop" -o APT::FTPArchive::Release::Architectures="amd64 arm64" release . > "$temp/Release"
mv "$temp/Release" .
gpg --batch -u "$SIGNING_FINGERPRINT" --clearsign -o InRelease Release
gpg --batch -u "$SIGNING_FINGERPRINT" --armor --detach-sign -o Release.gpg Release
bash "$root/scripts/site.sh"
