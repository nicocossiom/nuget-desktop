# NuGet Desktop

A .NET 10 and Avalonia desktop client for browsing NuGet v2 feeds, v3 indexes and local package folders, inspecting archives and manually publishing one package at a time.

## Run and test

Install the .NET 10 SDK. From the repository root run

```sh
dotnet restore
dotnet build -c Release
dotnet test tests -c Release
dotnet run --project src
```

The solution is `NuGetDesktop.slnx`. Development builds use the Avalonia desktop host for the current OS.

The test suite creates packages and destinations in temporary directories. It covers discovery within a folder, prerelease selection, framework compatibility, versions, metadata previews, byte preservation, duplicate rejection and destination restrictions. An in-memory HTTP handler checks upload requests. Avalonia Headless exercises themes, the command shortcut and the search → details → inspect → review → confirm workflow. No account or real registry is needed.

Drag from text or the space between paragraphs to select README content. Right-click to copy text, copy a web link, open it in your browser, copy an image or save its rendered PNG. Standalone Markdown video links and HTML video tags with a quoted src (including a nested source) support MP4, M4V, MOV, WebM and MKV. Click Play to stream a direct public HTTPS video, with seeking when the server supports byte ranges. Streaming playlists and websites requiring sign-in are unsupported. Package videos use the archive preview limit (128 MiB) and a temporary file removed on close. A package-relative HTML poster can be shown before playback. Right-click the playing video for playback speed. The playground includes a local MP4, a direct MDN video stream and YouTube and Vimeo playback examples. Set TEST_LIVE_VIDEO=1 when running the Markdown tests to check live playback against MDN.

With remote images enabled, YouTube previews fetch the title, channel and thumbnail through YouTube oEmbed before playback. With remote images disabled, the player retrieves metadata only after Play. Click the video to pause or resume. Double-click to enter or exit fullscreen without changing playback. Hover over the player or pause to see the title and channel, open the original web address in your browser or close playback and return to the preview. Local clips have no browser link.

Standalone public YouTube and Vimeo links use yt-dlp after Play. Install a recent yt-dlp on PATH, or accept the optional Windows download from GitHub. YouTube may need a recent Node.js or Deno installation. No login or browser cookies are used. If a provider requires authentication, blocks access or offers only unsupported streams, use Open in browser. Set TEST_HOSTED_VIDEO=youtube or vimeo to exercise a live provider with yt-dlp on PATH.

The quality menu offers supported HTTPS renditions up to 1080p and defaults to 720p when available. Switching reloads the stream at the current position. This is manual selection, not adaptive bitrate. A single MP4 has one quality. For several direct renditions, give each source a height, for example

```html
<video>
  <source src="https://example.org/demo-720.mp4" height="720">
  <source src="https://example.org/demo-360.mp4" height="360">
</video>
```

Windows builds offer a one-time libmpv download on first play. The app downloads Endpne.LibMPV.Windows 0.41.0 from NuGet.org, verifies the architecture-specific DLL against a pinned SHA-256 digest and stores it in the local application data directory under NuGetDesktop/Video. On Linux install libmpv.so.2 (libmpv2 on Debian-based systems). On macOS use brew install mpv. Use libmpv 0.40 or later. No browser engine is required.

## Package details and tag search

Badges beneath the title show included targets. Open Frameworks for computed compatibility. Hover over the relative update date for the full local timestamp. Click a tag to search its feed, or enter `Tags:"serilog"` in search. Local folders support whole-tag matches. The ? menu inserts field queries such as `Author:"Serilog"` and `PackageId:"Serilog"`. Remote providers decide which fields they support.

## Package advisories

The Versions tab includes prerelease, vulnerable and deprecated versions by default. Clear a checkbox to hide matching rows. The selected version shows feed-reported advisory severity, HTTPS advisory links and any deprecation notice. Search results can only flag vulnerabilities included in the search response. Local folders and some registries omit advisory data. No warning does not establish safety. This view does not audit transitive dependencies or send private package IDs to another registry. Set TEST_LIVE_NUGET=1 to run the optional nuget.org metadata test.

## Markdown development

The native `MarkdownView` component in `markdown/` has no dependency on the desktop shell, package feeds or desktop automation. The playground shows the Markdown source beside the native Avalonia preview. Edit the sample or open a file by passing its path. Toggle **Show source** to expand the preview. TextMateSharp highlights code using case-insensitive language IDs, aliases and file extensions. Markdown fences also accept common variants such as py3, python2, nodejs, pwsh and language-ts. The component embeds additional offline grammars for Kotlin (kt, kts), Scala (sc), GraphQL (gql, graphqls), TOML, Terraform (tf, tfvars), Bicep (bicepparam), HCL, HTTP (rest), Protocol Buffers (protobuf, proto3) and dotenv (env). NuGet.Config, nuspec, MSBuild project files, XAML and AXAML use XML highlighting. Appsettings.json uses JSON with comments. See `markdown/Grammars/NOTICES.txt` for sources and licenses. Unknown labels fall back to plain text. The preview never reads image paths from disk. The desktop app supplies an archive-only image reader.

```sh
dotnet test markdown-tests
dotnet run --project markdown-preview
dotnet run --project markdown-preview -- README.md
dotnet run --project markdown-preview -- --png preview.png black 480
dotnet run --project markdown-preview -- --compare comparison.png dark 1200
dotnet run --project markdown-preview -- --compare-editor editor.png light 1440
```

The capture commands render the first 1080 pixels using headless Skia. Use `--png` for NuGet Desktop alone, `--compare` or its alias `--compare-editor` for the source and preview together. Append a Markdown file path to replace the bundled sample. Run `dotnet test tests` for the package and theme integration checks.

## Try it locally

1. Put a regular `.nupkg` in a folder and create a second empty folder. Add both by absolute path using **Add source**.
2. Packages load automatically from enabled sources at startup. Choose **All packages** for a centered search form. In results, use the fixed filter panel to select a package type. Servers with SearchQueryService 3.5 support native type filtering. Other sources may require downloading candidates to read their manifests. Sort by relevance, downloads or recently updated within the loaded results or current page. Missing publication dates are requested on demand. Open **All feeds** to choose any combination of enabled feeds, then select **Apply**. Use **Ctrl+F** or **Cmd+F** to focus search. Typing sends the query to the selected feeds after a 350 ms pause. Enter searches immediately. **Exact ID** looks up a full package ID and returns the newest version allowed by the prerelease setting. Reset clears the query and filters within the current feed selection. Settings → Package sources lets you switch between a flat list and collapsible Remote and Local groups. Enabled HTTPS feeds use the host’s /favicon.ico when available. Package cards request HTTPS icon URLs advertised by their feed. Icon requests omit credentials and cookies and do not follow redirects. Use **Esc** to cancel. Choose 10, 25 (default), 50 or 100 results per source from the paginated view dropdown. Expand framework families to select multiple targets, match all or any, and include compatible targets or require direct matches. Infinite scrolling automatically requests the next 25 results per selected source when one screen remains. It checks again after each batch, including when you reach the end while a feed is still loading. Use the page icon at the top to switch to numbered pages. The app remembers the mode. Totals use local counts or the search endpoint’s totalHits. With multiple feeds, the largest feed determines the number of pages. Framework filtering downloads candidates on the current page and uses NuGet.Frameworks to check compatibility. A filtered page can be empty even when later pages have matches.
3. Open a result and select a version. The app downloads that version in memory to show the embedded metadata, icon, README, dependencies and frameworks. Use the Versions tab to compare and open other releases. In Dependencies, click a package ID to open the newest matching stable release on the same feed, or a matching prerelease when there is no stable match. If no version matches, choose another enabled source. Back or Alt+Left restores your original package, version, tab and scroll position. Switch install tabs to copy a snippet or choose **Download** to save the archive.
4. Choose **Inspect files** on a package or **Inspect packages** in the sidebar. Drop or choose one or more `.nupkg` or `.snupkg` files, then select **Inspect**. The list lasts for this session. Removing entries leaves files on disk. Select its nuspec, a text file or a managed DLL in the tree. Assembly references are read with PEReader without loading package code. Use **Back** or **Alt+Left** to return to the same package and tab.
5. From the inspector choose **Publish…** and select the second folder. Alternatively, open the destination feed and choose **Publish package** or drop a `.nupkg` there to preselect it. Dropping on **All packages** or dropping multiple files opens **Inspect packages**. Review the ID, version and exact destination. **Confirm publish** checks again for duplicates and writes the reviewed bytes. Use a new version for updates. The server or local filesystem checks write access during the upload. Choose **View feed** to refresh the destination.

The custom title bar includes global search on Windows, Linux and macOS. macOS places close, minimize and zoom controls on the left. Windows and Linux place their controls on the right. **Ctrl+K** on Windows and Linux or **Cmd+K** on macOS opens the command palette. When browsing a subset of feeds, it offers that scope first and all packages second. Click outside to dismiss it. Escape clears a nonempty query and closes the panel when empty. Type `>` to filter commands, use the arrows and press Enter. Settings → Appearance offers System and eight palettes. Use the theme accent, choose one of seven presets or open the multicolor swatch to preview, name and save a custom color using the spectrum, hue slider or #RRGGBB field. Match the app logo to the accent and control text selection highlighting independently. Installed shortcut icons keep the blue folder. Settings → About links to the original NuGet logo and its CC BY 2.0 license. See [NOTICE.txt](NOTICE.txt) for attribution.

## Sources and publishing

NuGet.Configuration discovers sources from the configuration hierarchy of the launch directory. Source changes are app-local. NuGet.Config and its package source mappings are untouched. Browsing searches the selected enabled feeds independently of restore mappings. Preferences, favorites and recent package identities are stored in `NuGetDesktop/preferences.json` beneath the platform's LocalApplicationData directory. Bookmarks include the source address and version.

Use HTTPS index URLs without credentials, fragments or query parameters. NuGet Desktop detects credentials automatically. It uses a connected GitLab account for matching registries, then credentials from NuGet.Config for the exact URL, then anonymous access. In **Settings → Package sources**, the line under each remote feed shows the current credential source. Select **Manage access** to enter or replace a username and password or token, use an available account, or disable authentication. Saving a change away from a manual login removes its app credential. Forgetting it restores automatic access. NuGet.Config is never modified. The Remember checkbox saves feed and GitLab credentials using Windows Credential Manager, macOS Keychain or Linux Secret Service. On Linux, install libsecret-1.so.0 (libsecret-1-0 on Ubuntu) and run a Secret Service provider such as GNOME Keyring in your desktop session. If the platform store is unavailable, new credentials stay in memory and the app displays a warning. A failed removal or replacement of an existing login is reported separately. Sign out of GitLab under Integrations to clear its shared account. **Test connection** tries a search. It does not check write permissions.

For GitLab, browse a group index or use a project index such as `https://gitlab.example/api/v4/projects/123/packages/nuget/index.json` for publishing. Choose a project where you have write access. From a group feed, select **Publish package** or drop an archive. Use **Find projects** to search the group and its subgroups. Select a project, check its role and destination, then review and confirm. Direct writes to the group endpoint are blocked.

**Settings → Integrations → GitLab** connects to GitLab.com or a self-hosted HTTPS origin. Enter a personal access token with API access or register a public OAuth application with the api scope and exact redirect URI `http://127.0.0.1:51789/callback/`. Enter its application ID and choose **Sign in with browser**. OAuth uses PKCE. The app refreshes OAuth tokens and lets you disconnect each account. Explicit source logins take precedence over GitLab sessions. Use **Find groups** or **Find projects** to add registries. A reported role is advisory. Project rules and package protections still apply.

The client checks for duplicates and uses the feed type detected by NuGet.Protocol. For v3 it resolves the HTTPS PackagePublish/2.0.0 resource. For v2 it uploads to the feed URL with a trailing slash, or to /api/v2/package/ for a bare host. V2 servers may require a separate upload API key. Remote symbol uploads require a v3 index advertising SymbolPackagePublish/4.9.0. Review the endpoint before confirming, especially if its host differs. Basic upload credentials are limited to the source authority. An optional upload API key is sent to the reviewed endpoint. Upload redirects are disabled. After a timeout or cancellation, check the destination before retrying.

## Application icon

Edit `src/Assets/NuGetDesktop.svg` and run `dotnet run --project tools/Icon` from the repository root to regenerate the PNG, multi-resolution Windows ICO and macOS ICNS. The generated assets are checked in so normal builds do not need the renderer.

## Packaging

Use PowerShell 7.4 or later on a matching native host. Choose a fresh release version for each build.

```powershell
./tools/package.ps1 -Version 0.1.51
```

Native AOT is the default for platform-specific Release publishes and for this script. Install the matching native toolchain (Visual Studio C++ on Windows, Clang and zlib headers on Linux, or Xcode on macOS). Build on the target OS. Run with `-Jit` for a self-contained managed fallback or use `-p:PublishAot=false` for a manual publish. The Lite build remains framework-dependent. Development builds use the managed runtime.

The script publishes into `artifacts/<rid>/app-<version>-native` or `app-<version>-jit`. Velopack creates local packages in `artifacts/<rid>/packages`. No releases are uploaded.

NuGet.Protocol 6.14 constructs a private JSON converter dynamically when accessing flat containers. The app uses the feed's advertised PackageBaseAddress resource directly for version-specific downloads and duplicate checks. Credentials are scoped to the original source authority and scheme. Local and registration-only sources still use their NuGet providers. Compiler warnings remain in dependencies, including reflection, runtime code generation and location-based lookup of certificate bundles. The app does not verify signature trust.

The startup probe builds include a loopback-only registry check. Run the probe executable with `--registry-probe <result-file>` to verify authenticated retrieval, duplicate handling and the upload body with a disposable synthetic package. This never publishes to an external server.

## Debug symbols

Open a .snupkg to inspect its portable PDB document list and method count. Use **Download symbols** on NuGet.org packages or when a matching .snupkg sits in the root of a local feed. NuGet.org availability is checked when you request the download. To publish symbols, choose the .snupkg separately after publishing the matching package. Remote destinations must advertise SymbolPackagePublish/4.9.0. The server decides whether the symbols are valid and whether they already exist.

## Verification and limits

- Run `dotnet test NuGetDesktop.slnx` for the core, headless UI and Markdown suites. Test native builds on each target OS, including credential storage, before distributing them.
- Standard archives up to 128 MiB are buffered in memory. Preview limits are 256 KiB for text, 1 MiB for icons and manifests, and 16 MiB for managed assemblies. Validation covers structure and core metadata. It does not establish signature trust or guarantee server acceptance.
- The native Avalonia README view renders Markdig headings, rich text, lists, quotes, tables, code blocks with independent Wrap and Copy code buttons, and bundled raster images. Public HTTPS raster images load by default without cookies or feed credentials. Image hosts can see your IP address. Disable this in Settings → Package sources → Remote README images. Unsupported or failed downloads show a compact image icon with the caption in its tooltip. Static SVG badges are rasterized without external references or scripts. Mermaid fences use Mermaider with a Source toggle and fall back to code if rendering fails. Drag across paragraphs and use Ctrl/Cmd+C to copy. HTML is never executed. The preview limits rendering to 3,000 nodes and 6 megapixels of images, with up to 24 remote requests per document and 2 MiB per image. Computed compatibility covers the framework choices in the search UI and modern platform targets. It is an estimate based on NuGet.Frameworks. Progress is indeterminate.
- Future work includes credential providers, other provider integrations, batch publishing, feed copy, comparison, guarded unlist/delete, signing and installed update controls.

## Browsing performance

Remote browsing uses a per-window memory cache with a 512-entry limit and a 24 MiB estimated budget shared across catalogs. Search results and counts live for 30 seconds, version metadata for one minute, small archives for 90 seconds and framework/type facts for five minutes. Catalogs are scoped to the source and login. Search or Enter forces a fresh search. Edits to sources, GitLab sign-in changes and successful publication clear browsing caches. Connection tests and publish checks use fresh clients. Local folder reads bypass the result cache.

Scrolling realizes rows near the viewport. If a filtered batch has no matches, use Check next batch to continue without silently scanning the entire feed. Opening Versions loads the remaining deprecation metadata on demand. A remote framework filter can still require full archive downloads on first use.

Run the reproducible local benchmark with `dotnet run --project tools/bench -c Release`. It generates 50 synthetic 1 MiB packages in a temporary directory, then reports median elapsed time and mean managed allocations over seven warm runs. It excludes network and UI time.

For a smaller portable Windows build on computers with the .NET 10 x64 runtime, run `pwsh -File tools/lite.ps1 -Version 0.1.47`. Extract the full ZIP before launching. The standard installer remains self-contained.

### Persistent package cache

Under Settings → Package sources, Package cache is enabled by default for nuget.org. The last unfiltered first page of anonymous nuget.org results can appear immediately for up to 24 hours while the app checks the feed. A failed refresh leaves the cached results marked as such. Search terms and filtered pages are not saved to disk.

The app checks version metadata before opening an archive. Opened nuget.org versions can be reused for seven days. Other remote feeds, including GitLab, also use disk caching by default. Disable Cache other remote packages to opt out. This stores unencrypted archives on this device for reuse for up to one hour, scoped to the source, sign-in method and username. Leave it off for confidential packages. Local folders are always read directly. The cache is not an offline authorization mechanism or a signature check.

Files live in the package-cache-v1 directory beside the preferences file. The 256 MiB budget applies to completed entries. Expired entries are removed at startup and on writes. Use Clear cache to discard stored results and packages, including after a feed replaces an existing version. Turning off either cache switch clears the disk cache as well.

Signing out of GitLab, replacing an existing GitLab account or editing a source clears all non-nuget.org archive copies.

### Windows startup experiment

Run `pwsh -File tools/startup.ps1` from the repository root to publish isolated self-contained JIT and Native AOT probes and compare three launches with a synthetic local package. Requires the Visual Studio C++ toolchain. Use `-SkipBuild -Online -Runs 1` to check public nuget.org with the same binaries. Probe builds omit desktop automation and use isolated preferences. Times start at process creation. The final timing indicates when Inspect files becomes available, and working set is sampled one second later. The probe does not assess every Markdown feature or validate private registry workflows. Native AOT still reports dependency warnings.

### Linux startup experiment

Run `bash tools/startup-linux.sh` on x64 Linux with a graphical session (WSLg works), Python 3, .NET 10 SDK with Native AOT support, Clang and zlib development headers. It copies source into a temporary build directory and runs both builds against a local test package, alternating launch order. Keep the printed directory path for a follow-up run with `PROBE_DIR=/path/from/output SKIP_BUILD=1 ONLINE=1 RUNS=1 bash tools/startup-linux.sh`. This contacts nuget.org, opens the first result and checks that Inspect files becomes available. Each launch uses an isolated profile. Payload sizes exclude debug symbols.

## Optional GitLab download check

Sign in with the GitLab CLI on the target host. Set the following environment variables for a package already available through both feeds.

- `NUGET_TEST_GITLAB_GROUP` holds the HTTPS group NuGet index URL.
- `NUGET_TEST_GITLAB_PROJECT` holds the numeric project ID.
- `NUGET_TEST_GITLAB_PACKAGE` and `NUGET_TEST_GITLAB_VERSION` identify the existing package.

Run `dotnet test tests --filter GroupDownloadMatchesProject`. The test uses the app's NuGet client to download both copies and compare their SHA-256 hashes. It makes no registry changes.

## License

Copyright © 2026 Nicolás Cossío. Released under the [MIT License](LICENSE). See [NOTICE.txt](NOTICE.txt) and the [grammar notices](markdown/Grammars/NOTICES.txt) for third-party credits and licenses.
