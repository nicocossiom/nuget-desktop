#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../site"
base=https://nicocossiom.github.io/nuget-desktop/packages
cat > nuget-desktop.sources <<EOF
Types: deb
URIs: $base/apt/
Suites: ./
Architectures: amd64 arm64
Signed-By: /etc/apt/keyrings/nuget-desktop.asc
EOF
cat > nuget-desktop.repo <<EOF
[nuget-desktop]
name=NuGet Desktop
baseurl=$base/rpm/\$basearch/
enabled=1
gpgcheck=1
repo_gpgcheck=1
gpgkey=file:///etc/pki/rpm-gpg/nuget-desktop.asc
EOF
cat > index.html <<EOF
<!doctype html>
<html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>NuGet Desktop packages</title>
<style>body{font:18px/1.6 system-ui;max-width:42rem;margin:10vh auto;padding:1rem;color-scheme:light dark}code{overflow-wrap:anywhere}</style>
<h1>NuGet Desktop packages</h1>
<p><a href="https://github.com/nicocossiom/nuget-desktop/blob/main/distribution/README.md">Install with Homebrew, APT or DNF</a></p>
<p>Release signing key fingerprint<br><code>$SIGNING_FINGERPRINT</code></p>
<p><a href="nuget-desktop.asc">Public key</a> · <a href="nuget-desktop.sources">APT source</a> · <a href="nuget-desktop.repo">DNF repository</a></p></html>
EOF
