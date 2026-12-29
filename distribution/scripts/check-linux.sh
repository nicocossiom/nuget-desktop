#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../site"
key="$PWD/nuget-desktop.asc"
grep -Fx 'baseurl=https://nicocossiom.github.io/homebrew-nuget-desktop/rpm/$basearch/' nuget-desktop.repo
grep -Fx 'repo_gpgcheck=1' nuget-desktop.repo
grep -Fx 'gpgcheck=1' nuget-desktop.repo
grep -Fx 'Signed-By: /etc/apt/keyrings/nuget-desktop.asc' nuget-desktop.sources
grep -Fq "$SIGNING_FINGERPRINT" index.html
gpg --dearmor < "$key" > "$RUNNER_TEMP/desktop.gpg"
gpgv --keyring "$RUNNER_TEMP/desktop.gpg" apt/InRelease
rpm --dbpath "$RUNNER_TEMP/rpmdb" --import "$key"
for arch in x86_64 aarch64; do
    gpgv --keyring "$RUNNER_TEMP/desktop.gpg" "rpm/$arch/repodata/repomd.xml.asc" "rpm/$arch/repodata/repomd.xml"
    rpmkeys --dbpath "$RUNNER_TEMP/rpmdb" --checksig "rpm/$arch/"*.rpm | grep 'signatures OK'
    dnf -q --releasever=42 --disablerepo='*' --repofrompath="nuget-desktop,file://$PWD/rpm/$arch" --forcearch="$arch" repoquery nuget-desktop | grep '^nuget-desktop-'
done
sed -e "s|^URIs: .*|URIs: file:$PWD/apt/|" -e "s|^Signed-By: .*|Signed-By: $key|" nuget-desktop.sources > "$RUNNER_TEMP/desktop.sources"
options=(-o "Dir::Etc::sourcelist=$RUNNER_TEMP/desktop.sources" -o Dir::Etc::sourceparts=- -o APT::Sandbox::User=root -o APT::Architectures::=amd64 -o APT::Architectures::=arm64)
sudo apt-get "${options[@]}" update
for arch in amd64 arm64; do
    apt-cache "${options[@]}" policy "nuget-desktop:$arch" | grep 'Candidate: [0-9]'
done
