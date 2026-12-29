# NuGet Desktop architecture

NuGet Desktop is a .NET 10 application that talks directly to package sources. A user can inspect an archive offline, browse several registries in one tab, or publish a batch to several destinations. Each path needs a different guarantee about the data it uses.

| User action | What determines the result |
| --- | --- |
| Browse | The current query and the pages loaded from each source. A recent snapshot can appear while a fresh page loads. |
| Open a version | The selected source, package ID and version. The downloaded archive must match that identity. |
| Publish | The bytes held in the dialog and the destinations the user reviewed. The app checks each destination again before writing. |

[Runtime](#runtime) · [Navigation](#navigation) · [Package reads](#package-reads) · [Caching](#caching) · [Authentication](#authentication) · [Publishing](#publishing) · [Distribution](#distribution) · [Contributor map](#contributor-map)

## Runtime

The [desktop project](../src/NuGetDesktop.csproj) and [WebAssembly project](../web/Web.csproj) compile the same Avalonia pages, styles and navigation code. The web project includes the C# sources from `src` except the native title bar and test probes. Platform-specific code handles window controls, file access, credentials and network requests.

```mermaid
flowchart TD
    Desktop["Native desktop"] --> Shared["Avalonia shell, workspace and package pages"]
    Browser["Browser or installed web app"] --> Shared
    Shared --> Catalog["Catalog and feed clients"]
    Shared --> Inspection["Archive and assembly inspection"]
    Shared --> Markdown["Markdown rendering"]
    Desktop --> Services["OS credential store, file system and publishing"]
    Browser --> Web["Browser storage, fetch and file picker"]
```

### Browser startup and offline access

[boot.js](../web/wwwroot/boot.js) checks the deployment marker and loads the runtime. It can fetch gzip sidecars on static hosts, verify the decompressed bytes against the runtime manifest and reuse verified assemblies on subsequent launches. An ordinary browser tab defers the Markdown renderer and related libraries until a package is opened. An installed app loads them during an online launch to prepare for offline inspection.

The [service worker](../web/wwwroot/service-worker.js) keeps launch files within the deployment path. Feed responses and credentials stay outside the application cache. If the version check fails, the app can open the local inspector from cached files. When the deployment changes, the user can reload immediately or keep working.

[BrowserShell](../web/BrowserShell.cs) provides the browser UI integration. The public GitHub Pages build accepts anonymous HTTPS v3 feeds that allow cross-origin requests. It supports user-selected local packages. Publishing, native trust checks and folder extraction require desktop. See [browser storage and access](../web/README.md#browser-storage-and-access) for dedicated hosts and sign-in restrictions.

### Desktop runtime

The remaining sections describe the desktop implementation unless indicated otherwise. The [desktop host](../src/NuGetDesktop.csproj) owns the window, package operations, accounts and persistence. The [inspection library](../inspection) reads archives and checks package health without UI dependencies. The [Markdown library](../markdown/Markdown.csproj) renders documents using Avalonia controls. It can run independently in the [preview app](../markdown-preview).

```mermaid
flowchart TB
    subgraph Host["Desktop host"]
        Shell["Shell · window and tabs"]
        Browse["Browse and package pages"]
        Publish["Publish dialog"]
        Catalog["Catalog · one source and login"]
        Inspector["Inspector · file tree and previews"]
        Browse --> Inspector
        Shell --> Browse
        Shell --> Publish
        Browse --> Catalog
        Publish --> Catalog
    end
    subgraph Inspection["Inspection library"]
        Archive["Archive · package bytes and manifest"]
        Health["PackageHealth · signature and build checks"]
        Health --> Assembly["AssemblyReport · PE and portable PDB"]
        Health --> Archive
    end
    Catalog -->|download| Archive
    Inspector --> Archive
    Inspector --> Health
    Publish -->|review| Health
    Inspector --> Renderer
    Catalog --> Folder["Local folder"]
    Catalog --> Registry["NuGet v2 or v3"]
    Shell --> Accounts["GitHub and GitLab APIs"]
    Shell --> Vault["OS credential store"]
    Browse -->|README and image callback| Renderer["Markdown library"]
```

[Program.cs](../src/Program.cs) starts Velopack before initializing Avalonia, loads preferences and applies the theme. [Shell](../src/Shell.cs) builds the window in C#. Files such as [Browse.cs](../src/Browse.cs) and [PackagePages.cs](../src/PackagePages.cs) define parts of that same class. They share the window's controls, clients and operation state.

When adding a feature, keep decisions about what to display in the page. [Catalog](../src/Catalog.cs) knows how to ask a source for package data. [Archive](../inspection/Archive.cs) knows how to interpret the resulting bytes. A local file dropped into the inspector can enter at `Archive` and skip registry discovery and authentication entirely.

On Windows, startup reads the **Hardware acceleration** preference before Avalonia selects a renderer. Software rendering is the default to reduce graphics memory overhead. Users can enable acceleration under **Settings → Appearance**, leave **Preferred GPU** on **Automatic** or choose a [Windows graphics adapter](../src/GraphicsAdapters.cs), then restart. The app matches the saved adapter name at startup and falls back to the first adapter if it is missing. Identically named devices share one entry. Other platforms use their Avalonia defaults.

## Navigation

The same workspace drives both layouts. Below 850 logical pixels, the menu opens the sidebar and the numbered tab button lists open documents. Resizing changes the navigation controls and preserves the tabs and their histories. Search sits below Back and Forward in the sidebar.

A tab remembers how to **reopen a page**. [Workspace.cs](../src/Workspace.cs) gives each document a history of up to 50 routes and a cursor. Each route carries its title, icon, source information and an action that reconstructs the page.

For example, open a package, go Back, then open a different package. Recording the new route discards the old forward branch. Back and Forward replay the saved action under a restoration guard so replay does not add another history entry. When reopening package details, the app resolves the source by address again. If it was removed or disabled, navigation returns to browsing.

**History belongs to the tab. Foreground work belongs to the window.** `Shell.Work` cancels the previous foreground operation and only lets the current operation reset the busy indicator. A page that awaits a request must still check cancellation before updating controls. Otherwise a slow response from an earlier tab could overwrite the visible page.

The publish dialog has its own cancellation lifetime. The [favorites watcher](../src/Library.cs) also runs independently, checking for updates at startup and every six hours while the app runs.

## Package reads

Consider searching for `Serilog` with two feeds enabled, then opening a result from the second feed.

```mermaid
sequenceDiagram
    participant UI as Browse
    participant A as Catalog A
    participant B as Catalog B
    participant P as Package page
    participant F as Feed B
    par Search each active source
        UI->>A: Search(query, offset, page size)
        A-->>UI: Batch A
    and
        UI->>B: Search(query, offset, page size)
        B-->>UI: Batch B
    end
    UI->>UI: Filter each batch and sort loaded rows
    UI->>P: Open result from B
    P->>B: Versions(package ID)
    B-->>P: Version metadata
    P->>B: OpenVersion(selected identity)
    opt Archive cache miss
        B->>F: Download selected version
        F-->>B: Package bytes
        B->>B: Check archive identity
    end
    B-->>P: Archive
```

### Why a search can change as you scroll

[Browse.cs](../src/Browse.cs) waits 350 ms after typing before starting a search. It requests a page from each source that still has results. All active sources receive the same offset. Results appear as each source responds. A page size of 25 can therefore yield up to 50 candidates from two sources before local filtering.

[Library.cs](../src/Library.cs) applies advanced criteria to loaded candidates. Sorting also operates on loaded rows. A newly fetched row can move ahead of earlier results. A filter that needs framework or package type information can trigger archive downloads even before the user opens a package. `Catalog` limits concurrent inspections to three across all catalogs.

The package page builds the framework compatibility table and dependency controls on first selection. Switching back to an already populated section reuses its controls for the current package version.

### How a package becomes a README

1. **Resolve the version.** [PackagePages.cs](../src/PackagePages.cs) gets version metadata first. The page can show available versions while the selected archive loads.
2. **Read the bytes.** [Catalog.cs](../src/Catalog.cs) uses NuGet.Protocol for service discovery. For a v3 flat container it builds the download URL from `PackageBaseAddress` and the known identity. This avoids a version-list converter that requires dynamic code under Native AOT. Local and other sources can use `FindPackageByIdResource`.
3. **Check the archive.** The app limits archive reads to 128 MiB and checks the package ID and version against the selection. That check catches a wrong download. The inspector and publish review perform a separate signature check. [Archive.cs](../inspection/Archive.cs) uses NuGet.Packaging to read the manifest, target frameworks and files without executing package assemblies.
4. **Render the document.** [ReadmeRenderer.cs](../src/ReadmeRenderer.cs) supplies the Markdown and a callback for package-relative images. [MarkdownView.cs](../markdown/MarkdownView.cs) parses it with Markdig and creates Avalonia controls. [RemoteImages.cs](../markdown/RemoteImages.cs) checks public HTTPS destinations at connection time when remote images are enabled. The renderer needs no feed credentials to resolve an embedded image.

## Inspecting a package

[Inspector](../src/Inspector.cs) builds the file tree from ZIP entry names and sizes. Selecting a file triggers its preview. Markdown goes through the same viewer as package READMEs. [AssemblyReport](../inspection/AssemblyReport.cs) reads PE and portable PDB metadata without loading the assembly into the runtime. It checks the symbol ID against the assembly before using a companion PDB.

**Check health** runs [PackageHealth](../inspection/PackageHealth.cs) on demand. Publish review runs the same checks once per input before checking each destination. NuGet verifies package integrity and certificate trust. A deterministic marker records a build setting. Source Link coverage means recorded document paths have HTTPS mappings. Neither check rebuilds the project or retrieves source files.

### API and dependency browsing

[ApiSurface](../inspection/ApiSurface.cs) decodes signatures from metadata and uses XML documentation IDs to look up summaries, parameters and return descriptions in the assembly’s sibling XML file. The inspector reads members when a type is expanded. The public view includes protected members accessible to derived classes. [AssemblySigning](../inspection/AssemblySigning.cs) reports the CLR signing flag, key token and embedded Authenticode certificate details. The strong-name fields describe assembly identity. Authenticode, strong names and the NuGet archive signature are separate mechanisms.

### Assembly trust

Opening **Signing** starts [AssemblyTrust](../inspection/AssemblyTrust.cs) on a worker thread. It reads the PE certificate directory first, so unsigned binaries need no platform helper. For a signed file, it writes a temporary copy of the selected bytes and deletes it after verification. The inspector never loads the assembly as executable code.

| Host | Verification policy |
| --- | --- |
| Windows | [WinVerifyTrust](../inspection/WindowsTrust.cs) checks the file and publisher with whole-chain revocation checking enabled. |
| Linux and macOS | `osslsigncode verify -ignore-crl` checks the digest and certificate chain offline. The inspector prefers the paired signing and timestamp root bundles from a system .NET SDK, falling back to OpenSSL defaults. Revocation is unchecked. |

Linux and macOS publishes [build a pinned helper](../tools/bundle-verifier.sh) beside the executable. Development builds without the helper also check `/usr/bin`, `/usr/local/bin` and `/opt/homebrew/bin`. The inspector passes a generated filename directly to the process, without invoking a shell. Missing tools, timeouts and verification failures never produce a verified status. Different roots and revocation policies can produce different results for the same assembly.

**Compare versions** compares externally visible declarations by assembly path in `lib/` and `ref/`. A changed signature appears as a removal and an addition. A framework or assembly move can also appear as a removal. The comparison flags candidates for review and cannot guarantee source or binary compatibility. It limits each package to 100,000 declarations and 128 MiB of assembly input.

[DependencyGraph](../src/DependencyGraph.cs) projects the selected framework’s dependencies as an expandable tree. It loads a matching version from the active feed on expansion and uses NuGet’s framework reducer for the next level. It stops at cycles or 32 levels. Independent branches can select different versions of the same dependency. A project restore can choose differently when it combines constraints from multiple paths and sources.

### Source and resource previews

[BinaryBrowser](../inspection/BinaryBrowser.cs) reads members as a type is expanded. Embedded resources are returned as bytes. The viewer can render images, text or a hexadecimal sample, and save the complete resource up to 32 MiB. It never deserializes resource objects.

For a NuGet.org assembly missing portable symbols, the inspector requests the matching symbol archive when opening the assembly or checking health. For local folders it checks for a companion file. An archive must match the package identity and a PDB must match its assembly. [SourceDocument](../inspection/SourceDocument.cs) maps document paths to URLs and reads embedded source without a network request.

Selecting a source or choosing **Verify sources** authorizes retrieval. Public requests reuse the Markdown viewer’s HTTPS transport with public-address checks, timeouts and a 2 MiB limit. For private sources the user can opt into the feed’s connected account. [InspectorBrowsers](../src/InspectorBrowsers.cs) constructs a provider API request for a recognized commit URL and disables redirects on authenticated requests. Tokens remain with the connected GitLab server or GitHub API. A registry token may lack repository read permission.

An exact hash match counts as verified. If changing only LF and CRLF produces a match, the inspector reports that separately. An unavailable file or unsupported checksum remains unverified.

### Memory and extraction

Local inspection reopens the file for each operation and checks its length and modification time. Publishing retains a byte snapshot so the reviewed bytes are the ones uploaded. Health analysis reuses a decompression buffer across binaries. The Windows startup probe supports an isolated inspector run with `NUGET_DESKTOP_MEMORY_PROBE=1` and `NUGET_INSPECT_PROBE` set to the absolute package path. Its samples cover startup, file tree, health and back navigation.

[PackageFiles](../inspection/PackageFiles.cs) extracts folders into fresh directories, rejects unsafe paths and limits expanded output to 256 MiB. Binary previews are limited to 32 MiB each. Health analysis reports partial results when it reaches 256 binary entries or 128 MiB of binary input.

## Caching

The app separates short-lived query results from files worth keeping across restarts. A cached archive can make a second visit fast even when the version list needs refreshing.

| Data | Lifetime | Scope |
| --- | --- | --- |
| Search pages and counts | 30 seconds | In memory, per catalog and query |
| Version metadata | 60 seconds | In memory, per catalog and package ID |
| Archive bytes | 90 seconds | In memory, per catalog and identity |
| Framework and type facts | 5 minutes | In memory, per catalog and identity |
| Opened packages | 7 days for nuget.org, 1 hour for other remote feeds | On disk, by source address, authentication mode, user and identity |
| nuget.org landing page | 24 hours | On disk, by page size |
| Eligible images | 24 hours | On disk, by URL |

[ReadCache.cs](../src/ReadCache.cs) shares a budget of 512 entries and an estimated 24 MiB across the window. An entry larger than half the byte budget bypasses the cache. Local sources and callers requesting a fresh catalog bypass these application caches.

[PackageDisk.cs](../src/PackageDisk.cs) targets 256 MiB. The anonymous, unfiltered first page of nuget.org races a saved snapshot against the live request. If the snapshot wins, a successful live response replaces it. Opening a package follows a separate path through version lookup and `OpenVersion`. Downloading archives just to evaluate a search filter does not populate the persistent package cache.

> **Private package data**
>
> Disk copies are unencrypted. Users can disable caching for other remote sources separately in **Settings → Package sources**. Signing out clears private copies and shared cached images. Clearing the cache advances a generation counter so queued writes from the previous generation cannot repopulate it.

## Authentication

A **source** identifies a registry or folder. An **account** identifies a signed-in user. A **catalog** combines one source with the login used for a particular request. This distinction matters when two accounts can read different packages at the same address.

[Shell.Effective](../src/Shell.cs) chooses the authentication mode. `Shell.Client` resolves the login and checks whether an existing catalog can be reused. The same selection logic drives the credential description in Settings.

```mermaid
flowchart TD
    Start{"Automatic mode?"}
    Start -->|No| Explicit["Use the selected mode"]
    Start -->|Yes| Token{"Connected GitLab token for this server?"}
    Token -->|Yes| GitLab["GitLab account"]
    Token -->|No| Config{"Matching NuGet.Config credentials?"}
    Config -->|Yes| NuGet["NuGet.Config"]
    Config -->|No| OAuth{"Connected GitLab OAuth session?"}
    OAuth -->|Yes| GitLab
    OAuth -->|No| Anonymous["Anonymous"]
```

With a GitLab OAuth session and matching NuGet credentials, registry requests use the configured credentials. GitLab API discovery can still use the signed-in account. [GitHub Packages](../src/GitHub.cs) uses an explicit account binding for an owner's feed. If an explicitly required login is unavailable, [OpenCatalog](../src/Sources.cs) reports the missing credential.

### What survives closing the app

| Store | Contents | Who uses it |
| --- | --- | --- |
| [Application profile](../src/Sources.cs) | Source definitions, UI preferences, favorites and history under `NuGetDesktop` in local application data | NuGet Desktop |
| [Credential vault](../src/CredentialVault.cs) | Remembered credentials scoped to a profile and account or source | NuGet Desktop through Windows Credential Manager, [macOS Keychain](../src/MacVault.cs) or [Linux Secret Service](../src/LinuxVault.cs) |
| User-level NuGet.Config | Sources and, on Windows, encrypted credentials written through confirmed integration setup | NuGet clients such as Visual Studio and the .NET SDK |

Ordinary source edits stay in the application profile. If the OS vault is unavailable, a session login lasts until the app closes. Signing out leaves separately configured NuGet credentials in place. Repository-level NuGet settings can override user-level sources.

### Why renewal can require a reconnect

[GitLab token rotation](../src/TokenRotation.cs) runs while the app is open. Before asking GitLab to rotate a token, the app records that the account may need to reconnect. GitLab can invalidate the old token even if the response never reaches the desktop. Blindly retrying would reuse a potentially invalid credential.

On success the app stores the replacement, updates matching encrypted Windows NuGet entries and invalidates cached reads. If the outcome is uncertain, the persisted state lets the app ask the user to reconnect after a restart.

## Publishing

The dialog holds up to **256 MiB of selected archives** in memory. Review and upload use those same bytes. Replacing a file on disk after review cannot silently change what gets sent.

```mermaid
stateDiagram-v2
    [*] --> Editing
    Editing --> Reviewing: Review files and targets
    Reviewing --> Editing: Blocker or changed selection
    Reviewing --> Reviewed: Checks passed
    Reviewed --> Editing: Files, target or key changed
    Reviewed --> Sending: Publish with required consent
    Sending --> Results: Record individual outcomes
```

[PublishDialog.cs](../src/PublishDialog.cs) implements this with a revision number. Editing the batch increments `revision` and clears consent. Review captures the current revision and destination before awaiting network calls. It can set `approved` only if both are still current. Publish requires a ready dialog, `approved == revision` and any required consent.

### What review checks

| Destination | Package upload | Symbols |
| --- | --- | --- |
| Local folder | Write a temporary file, then move it into place without overwriting an existing file | Separate file, also protected against overwrite |
| NuGet v2 | Derive the upload URL from the service address | Unsupported by the v2 path |
| NuGet v3 | Discover `PackagePublish/2.0.0` | Require `SymbolPackagePublish/4.9.0` |
| GitLab group | [Choose a project](../src/GroupFeeds.cs) for the upload, keeping the group as the browsing source | Check the selected project's symbol endpoint |

Review uses a fresh catalog for every destination. A duplicate package version blocks publication. An older version or an uncertain version check can require acknowledgment. [PublishingTools.cs](../src/PublishingTools.cs) also reports missing package metadata and dependency issues. A different upload origin requires explicit consent.

### What can still fail after review

Another user could publish the same version while the dialog is open. A registry could also change its advertised upload URL. [Catalog.Publish](../src/Catalog.cs) resolves the endpoint and checks the version again before writing. It rejects a changed endpoint or a newly adverse version result. HTTP uploads disable automatic redirects. Basic credentials are scoped to the source origin, and the NuGet API key is handled separately. For GitHub Packages, the app verifies the HTTPS host and exact owner path before sending the account token as the API key.

**A batch can partially succeed.** Each file and destination has its own outcome. If a package fails, its matching symbols are skipped. Earlier successes remain published. After a timeout, check publishing history and the registry before retrying because the server may have accepted the upload.

## Distribution

[The packaging script](../tools/package.ps1) builds on the target operating system with Native AOT by default. When adding a dependency, exercise its code path in a published build. A passing test under the regular .NET runtime can miss a dynamic-code requirement, as the v3 download path illustrates.

[DesktopServices.cs](../src/DesktopServices.cs) checks for updates at startup on eligible installed builds. The Windows release uses Velopack with public GitHub Releases. The x64 build uses the `win` channel and ARM64 uses `win-arm64`. After downloading an update, the app checks the user's preference again on exit. Custom builds opt in with `-UpdateFeed`. The [packaging workflow](../.github/workflows/desktop-packages.yml) builds on matching x64 and ARM64 runners for all three desktop platforms. The Microsoft Store build excludes Velopack and relies on Store updates. Linux tar installations are updated manually. [APT and DNF](../distribution/README.md#linux) can update installations from the signed package repositories. [The Linux packaging script](../tools/package-linux.sh) wraps the same published application with a command, icon and desktop launcher.

## Contributor map

| Change | Start here | Regression coverage |
| --- | --- | --- |
| Responsive layout | [Shell](../src/Shell.cs) | [Responsive tests](../tests/ResponsiveTests.cs) |
| Web startup and offline access | [Loader](../web/wwwroot/boot.js) and [service worker](../web/wwwroot/service-worker.js) | [Startup](../web/startup.browser.test.mjs) and [PWA](../web/pwa.browser.test.mjs) |
| Tab behavior and history | [Workspace](../src/Workspace.cs) · [Title bar](../src/TitleBar.cs) | [Workspace tests](../tests/WorkspaceTests.cs) |
| Search and package details | [Browse](../src/Browse.cs) · [Package pages](../src/PackagePages.cs) | [Desktop tests](../tests/Desktop.cs) |
| README layout or selection | [Markdown view](../markdown/MarkdownView.cs) · [Selection](../markdown/Selection.cs) | [Renderer tests](../markdown-tests/MarkdownViewTests.cs) |
| Cache eviction or sign-out | [Package disk](../src/PackageDisk.cs) | [Cache tests](../tests/PackageDiskTests.cs) |
| Account selection and renewal | [GitHub](../src/GitHub.cs) · [GitLab](../src/GitLab.cs) · [Rotation](../src/TokenRotation.cs) | [GitHub](../tests/GitHubTests.cs) · [GitLab](../tests/GitLab.cs) · [Rotation](../tests/Rotation.cs) |
| Upload rules | [Publish dialog](../src/PublishDialog.cs) · [Catalog](../src/Catalog.cs) | [Publishing tests](../tests/Publishing.cs) |

See [Contributing](../CONTRIBUTING.md) for local setup, headless tests and platform build commands.
