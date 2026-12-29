<p align="center">
  <img src="src/Assets/NuGetDesktop.png" width="80" alt="">
</p>
<h1 align="center">NuGet Desktop</h1>
<p align="center">Find NuGet packages, compare releases and inspect what ships inside a .nupkg.</p>
<p align="center">
  <a href="https://nicocossiom.github.io/nuget-desktop/"><strong>Open the web app</strong></a> ·
  <a href="#get-the-app"><strong>Get the desktop app</strong></a> ·
  <a href="docs/architecture.md">Architecture</a> ·
  <a href="CONTRIBUTING.md">Contributing</a>
</p>
<p align="center">
  <a href="https://github.com/nicocossiom/nuget-desktop/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/nicocossiom/nuget-desktop"></a>
  <a href="https://github.com/nicocossiom/nuget-desktop/releases"><img alt="Release downloads" src="https://img.shields.io/github/downloads/nicocossiom/nuget-desktop/total"></a>
  <a href="CONTRIBUTING.md"><img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/github/license/nicocossiom/nuget-desktop"></a>
</p>

![Browsing nuget.org in dark mode with framework and package type filters](docs/images/browse.png)

## Get the app

[Open the web app](https://nicocossiom.github.io/nuget-desktop/) on desktop or mobile, or [install it from your browser](web/README.md#install-as-an-app).

**Stable x64 downloads** · [Windows installer](https://github.com/nicocossiom/nuget-desktop/releases/latest/download/NuGetDesktop-win-Setup.exe) · [Windows portable ZIP](https://github.com/nicocossiom/nuget-desktop/releases/latest/download/NuGetDesktop-win-Portable.zip) · [Linux tar archive](https://github.com/nicocossiom/nuget-desktop/releases/latest/download/NuGetDesktop-linux-x64.tar.gz) · [Checksums](https://github.com/nicocossiom/nuget-desktop/releases/latest/download/SHA256SUMS.txt)

### [1.1.0 Preview 2](https://github.com/nicocossiom/nuget-desktop/releases/tag/v1.1.0-preview.2)

| Platform | x64 (Intel or AMD) | ARM64 (Apple silicon, Snapdragon, other Arm64) |
| --- | --- | --- |
| Windows | [Installer](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-win-x64-Setup.exe) · [ZIP](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-win-x64-Portable.zip) | [Installer](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-win-arm64-Setup.exe) · [ZIP](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-win-arm64-Portable.zip) |
| Linux | [DEB](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-linux-x64.deb) · [RPM](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-linux-x64.rpm) · [Tar](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-linux-x64.tar.gz) | [DEB](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-linux-arm64.deb) · [RPM](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-linux-arm64.rpm) · [Tar](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-linux-arm64.tar.gz) |
| macOS | [Intel PKG](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-osx-x64.pkg) | [Apple silicon PKG](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/NuGetDesktop-1.1.0-preview.2-osx-arm64.pkg) |

These previews are unsigned. macOS may block the installers because they are not notarized. The RPMs have not been tested on Fedora. See [installation instructions](docs/packaging.md) and [preview checksums](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0-preview.2/SHA256SUMS.txt). All desktop downloads include the runtime.

**Use the web app** to explore public feeds or inspect local files. **Choose desktop** for private feeds, local folders, native signature checks, file extraction and publishing. The screenshots show the current web build. The stable desktop release may look different.

## Explore a package

[Open Serilog 4.3.0](https://nicocossiom.github.io/nuget-desktop/#Serilog/4.3.0) and select **Frameworks**. The highlighted targets have files in the package. The other targets can use compatible assets. Open **Dependencies** to see what your project would pull in for a particular framework.

| Framework compatibility | Package manifest |
| --- | --- |
| [![Included and compatible .NET targets](docs/images/frameworks.png)](docs/images/frameworks.png) | [![Inspecting Serilog.nuspec in the archive](docs/images/manifest.png)](docs/images/manifest.png) |

- **Find alternatives.** Try `Tags:"logging"` in **All packages**. Narrow results by source, framework, package type or prerelease status. Open candidates in tabs, save favorites and revisit recent packages.
- **Add a dependency.** Read the README and license, then copy the .NET CLI command, PackageReference, Package Manager Console command or central package management entry.
- **Review an upgrade.** Check **Versions** for vulnerability and deprecation notices when the feed provides them. **Compare versions** shows changes to public APIs, dependencies, target frameworks, metadata and files.
- **Inspect a build.** Open **Inspect packages** and select a `.nupkg` with its matching `.snupkg`. Search files, preview Markdown and images, explore assembly types and read XML documentation alongside member signatures.

## Work with your own feeds on desktop

1. **Connect a source.** Add a local folder, NuGet v2 feed or v3 index from the sidebar. For GitHub Packages or GitLab, open **Settings → Integrations**. Saved credentials use the operating system’s credential store.
2. **Check a package before shipping.** Review signatures, deterministic build markers, portable symbols and Source Link coverage. **Verify sources** compares source files with compiler checksums and reports line-ending differences separately.
3. **Publish packages and symbols.** Choose one or more destinations, review the resolved endpoints and version warnings, then check the result for each upload. For a GitLab group feed, choose the destination project.

## Use it on a phone

<img align="right" width="145" src="docs/images/mobile.png" alt="Serilog framework details in the narrow layout">

Open the menu for search and feeds. Tap the numbered button to switch, open or close tabs. On a package page, expand **Package actions and details** to inspect files, compare versions or download the package.

[Install the web app](web/README.md#install-as-an-app) and launch it once online so the inspector can finish downloading. You can then open local packages offline while the browser retains the cached files. Searching feeds still requires a connection. When an update is available, choose **Reload** or **Later**.

<br clear="right">

## Build and contribute

Install the .NET 10 SDK and run `dotnet run --project src` from the repository root. See the [contributor guide](CONTRIBUTING.md) for tests, the [browser guide](web/README.md#run-locally) for WebAssembly setup and the [architecture guide](docs/architecture.md) for how the two apps share code.

NuGet Desktop is an independent project by Nicolás Cossío. The application is [MIT licensed](LICENSE). See [attributions](NOTICE.txt) and [grammar licenses](markdown/Grammars/NOTICES.txt) for third-party material.
