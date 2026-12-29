# NuGet Desktop package managers

Install [NuGet Desktop](https://github.com/nicocossiom/nuget-desktop) on x64 or ARM64. The commands below use the project's own tap and package repositories. They require a published tap and signed Linux site.

## Homebrew

```sh
brew install --cask nicocossiom/nuget-desktop/nuget-desktop
brew upgrade --cask nuget-desktop
```

The cask selects the Intel or Apple silicon DMG and verifies its SHA-256 digest. The app is ad hoc signed and has no Apple notarization. Homebrew preserves macOS quarantine checks.

## Linux

Download the public key and compare its full fingerprint with the one published in the [application repository](https://github.com/nicocossiom/nuget-desktop#get-the-app) before trusting it. Stop if the fingerprint is missing or different. Both package formats require a recent glibc-based distribution, OpenSSL 3 and X11 or XWayland.

```sh
base=https://nicocossiom.github.io/homebrew-nuget-desktop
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

Update the cask version and both DMG digests, then update the four release filenames and hashes in `linux.sha256`. The repository build checks the pinned downloads before signing the RPMs and APT and RPM metadata. Signed RPMs differ from the unsigned GitHub downloads.

For GitHub Pages deployment, enable Actions as the Pages source. Configure the full fingerprint as `SIGNING_FINGERPRINT` and the dedicated ASCII-armored private key as the `LINUX_SIGNING_KEY` Actions secret. Restrict signing to the reviewed default branch. Dispatch **Publish signed Linux repositories** after reviewing the version change. For local-only signing, run `bash scripts/linux.sh` in a clean Ubuntu checkout with `SIGNING_FINGERPRINT` exported and the dedicated signing key available in GnuPG. Only the resulting `site` directory is public.
