<p align="center">
  <img src="src/Assets/NuGetDesktop.png" width="80" alt="">
</p>
<h1 align="center">NuGet Desktop</h1>
<p align="center">Browse feeds, compare versions and publish NuGet packages from one desktop app.</p>
<p align="center">
  <a href="https://github.com/nicocossiom/nuget-desktop/releases/latest"><strong>Download</strong></a> ·
  <a href="https://nicocossiom.github.io/nuget-desktop/">Web preview</a> ·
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

Linux and macOS distributions include [osslsigncode](https://github.com/mtrojnar/osslsigncode) for embedded Authenticode signatures. Windows uses its built-in verifier. See [how trust is checked](docs/architecture.md#assembly-trust).

## Try it

- **Find a package.** Open nuget.org and press **Ctrl+K**. Try `Tags:"logging"` or filter by target framework and package type. Open results in tabs to keep your place.
- **Check an upgrade.** Select **Compare versions** to see changes to dependencies, frameworks, metadata and archive contents. The Versions tab shows vulnerability and deprecation information when the feed provides it.
- **Inspect a build.** Drop a `.nupkg` and its matching `.snupkg` onto **Inspect packages**. Search and extract files, preview Markdown and images, and explore assembly metadata and portable symbols.
- **Review upgrades.** Compare public signatures across versions and expand dependencies by framework. Select a member under **Types** to read bundled XML documentation or copy its signature.
- **Check package health.** Review signatures, metadata, deterministic build markers and Source Link coverage before publishing. Open **Sources** on a managed assembly to read embedded code or fetch a linked file. **Verify sources** compares file contents with compiler checksums and reports line-ending differences separately.
- **Publish a batch.** Choose a destination, add packages and symbols, then review the resolved endpoints and version warnings. GitLab group feeds let you choose the destination project.

| Package details | Framework compatibility |
| --- | --- |
| [![Package README, install command and downloads](docs/images/package.png)](docs/images/package.png) | [![Included and computed framework targets](docs/images/frameworks.png)](docs/images/frameworks.png) |

## Connect a feed

Add a local folder, NuGet v2 feed or v3 index from the sidebar. For GitHub Packages or GitLab, open **Settings → Integrations**. Saved credentials use the operating system's credential store. You can turn off private package caching and remote images under **Settings → Package sources**.

## Build from source

With the .NET 10 SDK installed, run `dotnet run --project src`. See [Contributing](CONTRIBUTING.md) for tests and native builds.

NuGet Desktop is an independent project by Nicolás Cossío. The application is [MIT licensed](LICENSE). See [attributions](NOTICE.txt) and [grammar licenses](markdown/Grammars/NOTICES.txt) for third-party material.
