# Desktop preview packages

Build from the repository root on the target operating system. These instructions produce local, unsigned packages. The [stable release](https://github.com/nicocossiom/nuget-desktop/releases/latest) lists the published downloads.

## macOS

Use a native .NET 10 SDK and PowerShell 7.4 or newer on the Mac that matches your target. Install the Xcode command line tools and Homebrew, then run

```sh
brew install cmake openssl@3
pwsh ./tools/package.ps1 -Version 1.1.0-preview.1
```

Look for the `.pkg` under `artifacts/osx-arm64/packages-1.1.0-preview.1/` on Apple silicon or `artifacts/osx-x64/packages-1.1.0-preview.1/` on Intel. The [macOS installation workflow](../.github/workflows/macos.yml) exercises test installers on both architectures.

## Linux x64

The experimental packages target recent Debian, Ubuntu and Fedora systems with glibc 2.38 or newer, OpenSSL 3 and an X11 or XWayland session. Build on a system compatible with your target. Newer build hosts can raise the minimum library versions.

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

Choose the command for your distribution from the output directory.

| Distribution | Install | Remove |
| --- | --- | --- |
| Debian or Ubuntu | `sudo apt install ./NuGetDesktop-1.1.0-preview.1-linux-x64.deb` | `sudo apt remove nuget-desktop` |
| Fedora | `sudo dnf install ./NuGetDesktop-1.1.0-preview.1-linux-x64.rpm` | `sudo dnf remove nuget-desktop` |

Open **NuGet Desktop** in the application menu or run `nuget-desktop`. The packages install the app under `/opt/nuget-desktop`. Install a newer package manually to update.

For the first preview, Ubuntu 26.04 under WSLg resolved the DEB dependencies in an APT simulation and opened the extracted application. The RPM metadata and digests were checked. Full installation and removal on Debian, Ubuntu and Fedora remain untested.
