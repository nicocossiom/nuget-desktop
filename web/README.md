# NuGet Desktop browser experiment

[Open the public preview](https://nicocossiom.github.io/nuget-desktop/). GitHub Pages supports anonymous feeds only. Use the desktop app or a dedicated host for authenticated access.

The browser build compiles the desktop sources and styles directly. It shares the app tab strip, settings, search, Markdown renderer and package inspector. The browser replaces the native window frame.

Right-click a package or feed and choose **Open in new tab**, or middle-click it. App tabs share a running instance and its sign-ins. Turn on **Settings → Appearance → Use browser tabs** for separate instances. Existing app tabs stay accessible until closed. Links ending in `#Serilog/4.0.0` open that package version. Links to other feeds require the same enabled source in the destination browser.

## Install as an app

Open the HTTPS site in a regular browser window. Local development on localhost also works.

- On Windows and Linux, use the install action in Chrome or Edge.
- On macOS, use Safari’s Add to Dock or the Chromium install action.
- On Android, choose Install app or Add to Home screen from the browser menu.
- On iPhone and iPad, use Share → Add to Home Screen in Safari. Leave Open as Web App enabled when offered.

Launch the installed app once online and allow the package inspector to download. The service worker saves launch files under this site’s path. The app opens the local inspector when the version check is unavailable. Feed search, remote packages and account services require a connection. Browser storage limits, private browsing and clearing site data can remove offline access.

## Run locally

Use .NET 10 with the `wasm-tools` workload. From the worktree root, run

```powershell
dotnet publish web -c Release -o web/bin/site
python -m http.server 8080 --bind 127.0.0.1 --directory web/bin/site/wwwroot
```

Open [the local explorer](http://127.0.0.1:8080/). Keep the existing `packages/` directory on the `gh-pages` branch when deploying the web app. It serves the signed Linux repositories. For GitHub Pages, preserve the `_framework` directory and both `.wasm` and `.wasm.gz` files from the Release output. The loader can use the SDK’s gzip files even on a static server without content negotiation. It verifies the decompressed bytes against the runtime manifest and falls back to the original files when needed. No API server or credentials are required.

Keep `version.txt` alongside `index.html`. The app checks it when the tab becomes visible, comes back online or has been open for 15 minutes. A change offers Reload or Later. The browser caches verified WebAssembly files per site path, removes obsolete entries and fetches missing or damaged files as needed. This cache excludes registry data and credentials. Keep the manifest, service worker, icons and scripts in the same directory structure as the Release output.

Below 850 logical pixels, the hamburger opens navigation and the numbered button lists tabs. Use the list to create, select or close tabs. Resizing preserves open tabs.

In a regular browser tab, the first package opened downloads the Markdown, diagram, SVG and syntax highlighting libraries. Package search can start without them. The loader uses the .NET 10 runtime’s internal lazy assembly API, so rerun the browser tests when upgrading the SDK.

## Browser storage and access

- Add an HTTPS NuGet v3 index from the sidebar. The feed and its service endpoints must accept cross-origin requests from the app. A successful account connection does not guarantee registry access. In particular, GitHub Packages may block the Authorization header during preflight.
- Settings, source addresses, favorites and recent package IDs are saved in local storage for this browser origin and path. Use a dedicated origin for hosting. Avoid secrets in source URLs and names. Other tabs merge changes when saving. Reload to see changes from another tab.
- **Remember on this device** is checked by default for GitHub, GitLab and custom feed credentials. Uncheck it on shared devices. Saved logins are available after reload and across browser tabs. Sign out in Integrations or choose Forget credentials and save the source. This removes the local copy, but does not revoke a token at the provider.
- IndexedDB holds each encrypted login with its own non-exportable AES-256-GCM key. A fresh key and random IV are generated on every save. This allows automatic unlocking. Anyone with access to the browser profile can use remembered accounts, and code running on the same origin can request decryption. Host the app on a dedicated HTTPS origin. Use a dedicated custom domain for GitHub Pages. On *.github.io, account connections and credential entry are disabled. When IndexedDB is blocked on a dedicated host, new connections are session-only. Localhost is a secure context. Reserve the same local port for this app only.
- Local file selection supports multiple packages and matching symbol files. Local files are read in this tab.
- The web experiment is read-only. Publishing, installed NuGet configuration, automatic token renewal, disk caching, native signature checks, automatic companion symbol downloads, folder extraction and embedded video remain outside this build. External README images are opt-in.

## Validation

After building the Release site above, run these tests from the worktree root with Chrome and Node installed.

```powershell
npm.cmd install --prefix web/obj/smoke --no-save --ignore-scripts playwright-core@1.66.1
node --test web/vault.browser.test.mjs web/startup.browser.test.mjs web/pwa.browser.test.mjs
```

The PWA test uses a loopback project subpath, checks Chromium installability and shuts down the HTTP server before testing offline launch. It simulates installation events without installing into the operating system. Set `PWA_BROWSERS=chrome,msedge,webkit` to include Edge and Playwright WebKit when available.

The startup test serves the local Release files to Chrome through intercepted requests at a project subpath. It counts cold-start response body bytes with and without gzip files, excludes feed traffic and checks deferred loading. Set `WEB_ROOT` to test another published wwwroot.

Run `node --test web/preferences.test.mjs` to check merging across tabs and unavailable storage. Check the Release build in Chrome by browsing nuget.org, adding a CORS-enabled v3 feed, switching themes, opening package tabs in both modes and inspecting a local package. The publisher still reports trimming and native interop warnings for desktop APIs.
