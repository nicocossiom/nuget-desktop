# NuGet Desktop package managers

Install [NuGet Desktop](https://github.com/nicocossiom/nuget-desktop) on x64 or ARM64. The commands below use the project's own tap and package repositories. The app and distribution files share a repository.

## Homebrew

```sh
brew tap nicocossiom/nuget-desktop https://github.com/nicocossiom/nuget-desktop.git
brew install --cask nicocossiom/nuget-desktop/nuget-desktop
brew upgrade --cask nuget-desktop
```

The cask selects the Intel or Apple silicon DMG and verifies its SHA-256 digest. The app is ad hoc signed and has no Apple notarization. Homebrew preserves macOS quarantine checks.

## Linux

Download the public key and compare its full fingerprint with the [project key](nuget-desktop.asc) fingerprint `3A1B 0737 08A5 9F13 6119 FCE9 9238 817A 1D48 609D` before trusting it. Stop if the fingerprint is missing or different. Both package formats require a recent glibc-based distribution, OpenSSL 3 and X11 or XWayland.

```sh
base=https://nicocossiom.github.io/nuget-desktop/packages
curl -fsSLo nuget-desktop.asc "$base/nuget-desktop.asc"
gpg --show-keys --fingerprint nuget-desktop.asc
```

### Ubuntu and Debian

```sh
sudo install -d -m 0755 /etc/apt/keyrings
sudo install -m 0644 nuget-desktop.asc /etc/apt/keyrings/
curl -fsSLo nuget-desktop.sources "$base/nuget-desktop.sources"
sudo install -m 0644 nuget-desktop.sources /etc/apt/sources.list.d/
sudo apt update
sudo apt install nuget-desktop
```

Use `sudo apt upgrade` for updates. To remove the app, run `sudo apt remove nuget-desktop`. Remove the source and key files above to stop using this repository.

### Fedora

```sh
sudo install -m 0644 nuget-desktop.asc /etc/pki/rpm-gpg/
curl -fsSLo nuget-desktop.repo "$base/nuget-desktop.repo"
sudo install -m 0644 nuget-desktop.repo /etc/yum.repos.d/
sudo dnf install nuget-desktop
```

Check the fingerprint again when DNF asks to trust the key. Use `sudo dnf upgrade nuget-desktop` for updates and `sudo dnf remove nuget-desktop` to uninstall. Remove the repository and key files above to stop using this repository.

## Maintainers

The [desktop release workflow](../.github/workflows/release.yml) generates the Homebrew cask and Linux download pins on a distribution branch, signs and verifies the repositories, and updates only `packages/` on the existing Pages site. Review the [promotion steps](../CONTRIBUTING.md#release-a-desktop-version). Signed RPMs differ from the unsigned GitHub downloads.

The **Build signed Linux repositories** workflow runs manually from main. It uses the dedicated signing key in the `LINUX_SIGNING_KEY` Actions secret and the full `SIGNING_FINGERPRINT` variable. The public key must match [nuget-desktop.asc](nuget-desktop.asc). Download the resulting artifact and deploy only its contents under `packages/` on the existing `gh-pages` branch. Preserve that directory when deploying the web app. Never publish the signing keyring.
