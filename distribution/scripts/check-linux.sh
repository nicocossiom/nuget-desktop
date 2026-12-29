#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../site"
key="$PWD/nuget-desktop.asc"
gpgv --keyring <(gpg --dearmor < "$key") apt/InRelease
sudo rpm --import "$key"
for arch in x86_64 aarch64; do
    gpg --verify "rpm/$arch/repodata/repomd.xml.asc" "rpm/$arch/repodata/repomd.xml"
    rpmkeys --checksig "rpm/$arch/"*.rpm | grep 'signatures OK'
    dnf -q --disablerepo='*' --repofrompath="nuget-desktop,file://$PWD/rpm/$arch" --forcearch="$arch" repoquery nuget-desktop | grep '^nuget-desktop-'
done
echo "deb [arch=amd64,arm64 signed-by=$key] file:$PWD/apt ./" > "$RUNNER_TEMP/desktop.list"
options=(-o "Dir::Etc::sourcelist=$RUNNER_TEMP/desktop.list" -o Dir::Etc::sourceparts=- -o APT::Sandbox::User=root)
sudo apt-get "${options[@]}" update
apt-cache "${options[@]}" policy nuget-desktop | grep 'Candidate: [0-9]'
