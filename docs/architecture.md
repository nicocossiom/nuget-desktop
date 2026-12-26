# Architecture

NuGet Desktop runs as a single Avalonia desktop process. There is no application server. A user can inspect a local archive without an account or a network connection.

```mermaid
flowchart LR
    UI[Window and tabs] --> C[Catalog]
    UI --> P[Publish review]
    P --> C
    C --> L[Local folders]
    C --> N[NuGet v2 and v3]
    C --> Cache[Memory and disk caches]
    UI --> I[GitHub and GitLab]
    I --> V[OS credential store]
    C --> A[Package archive]
    A --> M[Markdown and file previews]
```

## From search to package details

1. [Program](../src/Program.cs) initializes Velopack, loads preferences and applies the theme. [Shell](../src/Shell.cs) owns the window, active operations and account state. Its partial classes group behavior by screen. [Workspace](../src/Workspace.cs) handles tabs and navigation history.
2. [Browse](../src/Browse.cs) turns the selected sources, text and filters into searches. Each [Catalog](../src/Catalog.cs) represents one source and its credential context. The client uses NuGet.Protocol for service discovery and metadata. Some filters operate on the loaded batch, so their results can change as more rows arrive.
3. [PackagePages](../src/PackagePages.cs) opens a specific version. [Archive](../src/Archive.cs) reads its manifest and entries using NuGet.Packaging. Archive reads are limited to 128 MiB. The inspector previews files without loading package assemblies into the process.
4. [MarkdownView](../markdown/MarkdownView.cs) builds native Avalonia controls from Markdown. The renderer is a separate project with its own [playground](../markdown-preview) and [tests](../markdown-tests). It can load package-relative images through a callback. [RemoteImages](../markdown/RemoteImages.cs) restricts network images to public HTTPS destinations.

## State and credentials

[Preferences](../src/Sources.cs) stores UI settings, source definitions, favorites and history in the user's local application data directory under `NuGetDesktop`. The app imports NuGet sources. Ordinary source edits stay in the app. Integration setup can also write user-level NuGet settings on Windows after confirmation. A repository's own NuGet configuration can override them.

[CredentialVault](../src/CredentialVault.cs) separates credentials by profile and account or source. It uses Windows Credential Manager, macOS Keychain or Linux Secret Service. If storage is unavailable, the user can connect for the current session. Signing out of the app leaves separately configured NuGet credentials in place.

[GitLab](../src/GitLab.cs) handles group and project discovery. [TokenRotation](../src/TokenRotation.cs) checks renewal while the app runs and records a reconnect requirement before sending a rotation request. [GitHub](../src/GitHub.cs) binds an account to an owner-specific package source.

[ReadCache](../src/ReadCache.cs) shares short-lived reads. [PackageDisk](../src/PackageDisk.cs) stores package copies and images on disk. Cached files are unencrypted. Users can disable caching or clear the cache in Package sources.

## Publishing

[PublishDialog](../src/PublishDialog.cs) keeps selected archives in memory, up to 256 MiB per batch. A GitLab group resolves to a project before review. The review checks versions, symbol availability, dependency metadata and the upload endpoint. Changing the selection invalidates approval. A different upload origin requires explicit consent.

Before an upload, the catalog resolves the destination again and rejects a changed URL. Uploads are independent. If a batch partially succeeds, check publishing history and the registry before retrying. There is no distributed rollback.

## Packaging and updates

[The packaging script](../tools/package.ps1) publishes on the target OS. Release builds use Native AOT by default. [DesktopServices](../src/DesktopServices.cs) checks the build's configured Velopack feed on startup when updates are enabled. The Windows release uses public GitHub Releases. After a successful download the app checks the preference again on exit. The Linux tar archive is updated manually.

For development and verification, see [Contributing](../CONTRIBUTING.md).
