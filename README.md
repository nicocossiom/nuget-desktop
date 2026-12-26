<p align="center">
  <img src="src/Assets/NuGetDesktop.png" width="80" alt="">
</p>
<h1 align="center">NuGet Desktop</h1>
<p align="center">Browse feeds, compare versions and publish NuGet packages from one desktop app.</p>
<p align="center">
  <a href="https://github.com/nicocossiom/nuget-desktop/releases/latest"><strong>Download</strong></a> ·
  <a href="docs/architecture.md">Architecture</a> ·
  <a href="CONTRIBUTING.md">Contributing</a> ·
  <a href="LICENSE">MIT license</a>
</p>

![Searching nuget.org for Serilog with framework and package type filters](docs/images/browse.png)

## Install

| Platform | Download |
| --- | --- |
| Windows x64 | [Installer](https://github.com/nicocossiom/nuget-desktop/releases/latest/download/NuGetDesktop-win-Setup.exe) · [Portable ZIP](https://github.com/nicocossiom/nuget-desktop/releases/latest/download/NuGetDesktop-win-Portable.zip) |
| Linux x64 | [Tar archive](https://github.com/nicocossiom/nuget-desktop/releases/latest/download/NuGetDesktop-linux-x64.tar.gz) |

Both builds include the .NET runtime. On Windows, run the installer or extract the entire ZIP. On Linux, extract the archive and run `./NuGetDesktop` in a graphical session. The [release notes](https://github.com/nicocossiom/nuget-desktop/releases/latest) include checksums and platform requirements.

## Try it

- **Find a package.** Open nuget.org and press **Ctrl+K**. Try `Tags:"logging"` or filter by target framework and package type. Open results in tabs to keep your place.
- **Check an upgrade.** Select **Compare versions** to see changes to dependencies, frameworks, metadata and archive contents. The Versions tab shows vulnerability and deprecation information when the feed provides it.
- **Inspect a build.** Drop a local `.nupkg` or `.snupkg` onto **Inspect packages** to explore its files before publishing.
- **Publish a batch.** Choose a destination, add packages and symbols, then review the resolved endpoints and version warnings. GitLab group feeds let you choose the destination project.

| Package details | Framework compatibility |
| --- | --- |
| [![Package README, install command and downloads](docs/images/package.png)](docs/images/package.png) | [![Included and computed framework targets](docs/images/frameworks.png)](docs/images/frameworks.png) |

## Connect a feed

Add a local folder, NuGet v2 feed or v3 index from the sidebar. For GitHub Packages or GitLab, open **Settings → Integrations**. Saved credentials use the operating system's credential store. You can turn off private package caching and remote images under **Settings → Package sources**.

## Build from source

With the .NET 10 SDK installed, run `dotnet run --project src`. See [Contributing](CONTRIBUTING.md) for tests and native builds.

NuGet Desktop is an independent project by Nicolás Cossío. The application is [MIT licensed](LICENSE). See [attributions](NOTICE.txt) and [grammar licenses](markdown/Grammars/NOTICES.txt) for third-party material.
