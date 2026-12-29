# Desktop preview packages

Download the [unsigned preview packages and SHA256SUMS.txt](https://github.com/nicocossiom/nuget-desktop/releases/tag/v1.1.0-preview.1). Stable Windows and Linux downloads remain on the [stable release page](https://github.com/nicocossiom/nuget-desktop/releases/latest).

Compare the checksum of your download with its entry in `SHA256SUMS.txt`. Run `shasum -a 256 NuGetDesktop-*.pkg` on macOS or `sha256sum --ignore-missing -c SHA256SUMS.txt` on Linux in the download directory. To build locally, run the build commands from the repository root on the target operating system.

## macOS

Choose `osx-arm64` for Apple silicon or `osx-x64` for Intel and open the downloaded `.pkg`. The preview is not notarized and macOS may block installation. The [web app](https://nicocossiom.github.io/nuget-desktop/) works without the installer.

### Build a macOS installer

Use a native .NET 10 SDK and PowerShell 7.4 or newer on the Mac that matches your target. Install the Xcode command line tools and Homebrew, then run

```sh
brew install cmake openssl@3
pwsh ./tools/package.ps1 -Version 1.1.0-preview.1
```

Look for the `.pkg` under `artifacts/osx-arm64/packages-1.1.0-preview.1/` on Apple silicon or `artifacts/osx-x64/packages-1.1.0-preview.1/` on Intel. The [macOS installation workflow](../.github/workflows/macos.yml) exercises test installers on both architectures.

## Linux x64

The experimental packages target recent Debian, Ubuntu and Fedora systems with glibc 2.38 or newer, OpenSSL 3 and an X11 or XWayland session.

Choose the command for your distribution from the directory containing the download.

| Distribution | Install | Remove |
| --- | --- | --- |
| Debian or Ubuntu | `sudo apt install ./NuGetDesktop-1.1.0-preview.1-linux-x64.deb` | `sudo apt remove nuget-desktop` |
| Fedora | `sudo dnf install ./NuGetDesktop-1.1.0-preview.1-linux-x64.rpm` | `sudo dnf remove nuget-desktop` |

Open **NuGet Desktop** in the application menu or run `nuget-desktop`. The packages install the app under `/opt/nuget-desktop`. Install a newer package manually to update.

The [preview workflow](../.github/workflows/preview.yml) installs and removes the DEB on Ubuntu 24.04 and checks the RPM contents and digests. A local build also opened under Ubuntu 26.04 with WSLg. Installation on Debian and Fedora remains untested.

### Build Linux packages

Build on a system compatible with your target. Newer build hosts can raise the minimum library versions.

Install the .NET 10 SDK, Clang, CMake, Make, curl, OpenSSL and zlib development headers and [nFPM](https://github.com/goreleaser/nfpm/releases/tag/v2.49.2) on your PATH. Start with an empty publish directory. Everything in it goes into both packages.

```sh
version=1.1.0-preview.1
dotnet publish src -c Release -r linux-x64 --self-contained \
  -p:PublishAot=true -p:WithAutomation=false -p:DebugType=none \
  -p:Version="$version" -o artifacts/linux-x64/app
bash tools/package-linux.sh "$version" artifacts/linux-x64/app artifacts/linux-x64/packages
cd artifacts/linux-x64/packages
sha256sum -c NuGetDesktop-*.sha256
```
