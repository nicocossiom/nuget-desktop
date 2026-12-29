# Install or build desktop packages

The [releases page](https://github.com/nicocossiom/nuget-desktop/releases/latest) lists published downloads. Compare your download with the SHA-256 values in the release. Extract portable archives in full. Windows installers are unsigned. The macOS app is ad hoc signed and has no Apple notarization.

To build from source, run the commands below from the repository root on a matching x64 or ARM64 host with the .NET 10 SDK. Local packages are unsigned and do not check for updates by default.

## Windows

For Store builds and submission steps, see [Microsoft Store packaging](microsoft-store.md).

Open **Settings → System → About** and check **System type**. Choose the ARM64 download for an Arm processor or x64 for Intel or AMD. Run the installer or launch `NuGetDesktop.exe` from the extracted portable ZIP.

To build locally, use native PowerShell 7.4 or newer and Visual Studio C++ build tools for the machine's architecture.

```powershell
./tools/package.ps1 -Version 1.1.0
```

Find the installer and portable ZIP under `artifacts/win-x64` or `artifacts/win-arm64`. Extract the whole ZIP before launching.

## macOS

Choose the Apple silicon or Intel disk image to match your Mac. Open the `.dmg`, drag **NuGet Desktop** to the **Applications** shortcut, eject the disk image and launch the app from Applications. macOS may block the app because it is not notarized.

To build locally, use a native .NET 10 SDK and PowerShell 7.4 or newer on the Mac that matches your target. Install the Xcode command line tools and Homebrew, then run

```sh
brew install cmake openssl@3
pwsh ./tools/package.ps1 -Version 1.1.0
```

Look for the `.dmg` under `artifacts/osx-arm64/packages-1.1.0/` on Apple silicon or `artifacts/osx-x64/packages-1.1.0/` on Intel. The [macOS installation workflow](../.github/workflows/macos.yml) mounts each disk image, copies the app to Applications and runs the installed app on both architectures.

## Linux

Run `uname -m`. Choose `linux-x64` for `x86_64` or `linux-arm64` for `aarch64`. The examples below use x64. On ARM64, replace `linux-x64` with `linux-arm64` in the filenames and publish command. For a portable copy, extract the whole tar archive into a new directory and run `./NuGetDesktop` there.

The Linux packages target recent Debian, Ubuntu and Fedora systems with glibc 2.38 or newer, OpenSSL 3 and an X11 or XWayland session.

Run the command for your distribution in the directory containing the download.

| Distribution | Install | Remove |
| --- | --- | --- |
| Debian or Ubuntu | `sudo apt install ./NuGetDesktop-1.1.0-linux-x64.deb` | `sudo apt remove nuget-desktop` |
| Fedora | `sudo dnf install ./NuGetDesktop-1.1.0-linux-x64.rpm` | `sudo dnf remove nuget-desktop` |

Open **NuGet Desktop** in the application menu or run `nuget-desktop`. The packages install the app under `/opt/nuget-desktop`. Install a newer package manually to update.

The [packaging workflow](../.github/workflows/desktop-packages.yml) installs and removes the DEB on Ubuntu 24.04 for each architecture and checks the RPM contents and digests. A local build also opened under Ubuntu 26.04 with WSLg. Installation on Debian and Fedora remains untested.

### Build Linux packages

The Linux packaging script expects a version of the form `X.Y.Z`. Build on a system compatible with your target. Newer build hosts can raise the minimum library versions.

Install the .NET 10 SDK, Clang, CMake, Make, binutils, curl, OpenSSL and zlib development headers and [nFPM](https://github.com/goreleaser/nfpm/releases/tag/v2.49.2) on your PATH. Start with an empty publish directory. Everything in it goes into both packages.

```sh
version=1.1.0
dotnet publish src -c Release -r linux-x64 --self-contained \
  -p:PublishAot=true -p:WithAutomation=false -p:DebugType=none \
  -p:Version="$version" -o artifacts/linux-x64/app
bash tools/package-linux.sh "$version" artifacts/linux-x64/app artifacts/linux-x64/packages
cd artifacts/linux-x64/packages
sha256sum -c NuGetDesktop-*.sha256
```
