<p align="center">
  <img src="src/Assets/NuGetDesktop.png" width="80" alt="">
</p>
<h1 align="center">NuGet Desktop</h1>
<p align="center">Search public and private feeds, compare versions, inspect builds and publish NuGet packages.</p>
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

| Desktop 1.1.0 | x64 (Intel or AMD) | ARM64 (Apple silicon or Arm PCs) |
| --- | --- | --- |
| Windows | [Installer](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-win-x64-Setup.exe) · [Portable ZIP](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-win-x64-Portable.zip) | [Installer](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-win-arm64-Setup.exe) · [Portable ZIP](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-win-arm64-Portable.zip) |
| Linux | [DEB](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-linux-x64.deb) · [RPM](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-linux-x64.rpm) · [Tar.gz](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-linux-x64.tar.gz) | [DEB](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-linux-arm64.deb) · [RPM](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-linux-arm64.rpm) · [Tar.gz](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-linux-arm64.tar.gz) |
| macOS | [Intel DMG](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-osx-x64.dmg) | [Apple silicon DMG](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/NuGetDesktop-1.1.0-osx-arm64.dmg) |

The desktop downloads include the .NET runtime. On macOS, open the DMG and drag **NuGet Desktop** into **Applications**. Windows installers are unsigned and macOS may block the unnotarized app. Extract portable archives in full before launching.

[Release notes](https://github.com/nicocossiom/nuget-desktop/releases/tag/v1.1.0) · [SHA-256 checksums](https://github.com/nicocossiom/nuget-desktop/releases/download/v1.1.0/SHA256SUMS.txt) · [Installation and build instructions](docs/packaging.md)

### Install with a package manager

On macOS, add this repository as a Homebrew tap and install the cask.

```sh
brew tap nicocossiom/nuget-desktop https://github.com/nicocossiom/nuget-desktop.git
brew install --cask nicocossiom/nuget-desktop/nuget-desktop
```

On Linux, [add the signed APT or DNF repository](distribution/README.md#linux) once. Then use `sudo apt install nuget-desktop` or `sudo dnf install nuget-desktop` and get updates with the rest of your system.

## What you can do

### Find packages and compare versions

Search several feeds at once. Filter by framework, package type, tags or prerelease status. Keep candidates open in tabs, save favorites and return to recently viewed packages.

- **Check compatibility.** See which frameworks ship in the package, which can use compatible assets and which dependencies each target requires.
- **Review upgrades.** Compare public APIs, dependencies, metadata and files between versions. Check for vulnerability and deprecation notices when the feed provides them.
- **Add a dependency.** Copy a .NET CLI command, a PackageReference, a Package Manager Console command or a central package management entry.

| Framework support | Package contents |
| --- | --- |
| [![Included and compatible frameworks for Serilog](docs/images/frameworks.png)](docs/images/frameworks.png) | [![File tree and syntax-highlighted NuGet manifest](docs/images/manifest.png)](docs/images/manifest.png) |

### Inspect packages and symbols

Open a downloaded or local `.nupkg` alongside its `.snupkg`. Search the archive, read the manifest and README, and browse assembly types, member signatures and XML documentation. On desktop, extract files, check signatures and review deterministic build markers. Source Link and portable PDB support let you read embedded or linked source files and verify them against compiler checksums.

### Connect GitHub and GitLab

The desktop app connects to GitHub Packages, GitLab.com and self-managed GitLab servers. Find feeds by GitHub user or organization, or search GitLab groups and projects. Choose whether to remember an account in the operating system’s credential store. GitLab also supports automatic renewal of dedicated tokens while the app is running.

| GitHub Packages | GitLab |
| --- | --- |
| [![Connect GitHub with optional publishing access](docs/images/github.png)](docs/images/github.png) | [![Choose a GitLab server and token renewal preferences](docs/images/gitlab.png)](docs/images/gitlab.png) |

### Manage feeds and NuGet credentials

Add local folders, NuGet v2 feeds and v3 service indexes. Import or export source lists, test connections, and choose how each feed authenticates. Desktop can reuse matching credentials from your existing NuGet configuration.

For saved app logins, NuGet Desktop uses Windows Credential Manager, macOS Keychain or Linux Secret Service. Linux requires `libsecret` and an unlocked keyring in the desktop session.

**Set up for NuGet** adds a supported GitHub or GitLab feed to your user’s `NuGet.Config` and backs up existing settings. Windows encrypts the token for your user. On macOS and Linux, setup installs a [NuGet credential provider](https://learn.microsoft.com/en-us/nuget/reference/extensibility/nuget-cross-platform-plugins) in `~/.nuget/plugins/netcore/CredentialProvider.NuGetDesktop`. It requires the .NET 10 runtime or later and retrieves a separate token from the system vault for the exact feed URL. Signing out of the app leaves external access in place.

| Private feed credentials | Windows NuGet setup |
| --- | --- |
| [![Edit a private feed and test its credentials](docs/images/credentials.png)](docs/images/credentials.png) | [![Review the destination and permissions before saving a GitHub feed for the Windows user](docs/images/nuget-setup.png)](docs/images/nuget-setup.png) |

### Publish packages and symbols

Queue multiple packages and symbols for one or more destinations. For a GitLab group feed, choose the project that should receive the upload. Review package health, version conflicts, missing dependencies and upload destinations before sending. Publishing history records the outcome for each file and destination.

<p align="center">
  <a href="docs/images/publishing.png"><img src="docs/images/publishing.png" width="760" alt="Publishing review showing dependencies missing from a local staging feed"></a>
</p>

### Browse on the web or on your phone

<img align="right" width="136" src="docs/images/mobile.png" alt="Framework compatibility on a phone">

The [web app](https://nicocossiom.github.io/nuget-desktop/) supports public feeds, version comparisons and local file inspection. On smaller screens, the menu opens search and feeds, and the numbered button switches tabs.

[Install the web app](web/README.md#install-as-an-app) and launch it online once to cache the inspector. Local files can then be opened offline while the browser retains the cached app. Feed searches require a connection. Use the desktop app for private accounts, NuGet configuration and publishing.

<br clear="right">

## Build and contribute

Install the .NET 10 SDK and run `dotnet run --project src` from the repository root. See the [contributor guide](CONTRIBUTING.md) for tests, the [browser guide](web/README.md#run-locally) for WebAssembly setup and the [architecture guide](docs/architecture.md) for how the two apps share code.

NuGet Desktop is an independent project by Nicolás Cossío. The application is [MIT licensed](LICENSE). See [attributions](NOTICE.txt) and [grammar licenses](markdown/Grammars/NOTICES.txt) for third-party material.
