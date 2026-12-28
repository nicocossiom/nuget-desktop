# NuGet Desktop browser experiment

[Open the public preview](https://nicocossiom.github.io/nuget-desktop/). GitHub Pages supports anonymous feeds only. Use the desktop app or a dedicated host for authenticated access.

The browser build compiles the desktop sources and styles directly. It shares the app tab strip, settings, search, Markdown renderer and package inspector. The browser replaces the native window frame.

Right-click a package or feed and choose **Open in new tab**, or middle-click it. App tabs share a running instance and its sign-ins. Turn on **Settings → Appearance → Use browser tabs** for separate instances. Existing app tabs stay accessible until closed. Links ending in `#Serilog/4.0.0` open that package version. Links to other feeds require the same enabled source in the destination browser.

## Run locally

Use .NET 10 with the `wasm-tools` workload. From the worktree root, run

```powershell
dotnet publish web -c Release -o web/bin/site
python -m http.server 8080 --bind 127.0.0.1 --directory web/bin/site/wwwroot
```

Open [the local explorer](http://127.0.0.1:8080/). The Python server is for functional testing and does not negotiate precompressed assets. For transfer measurements, serve the generated gzip or Brotli variants with the corresponding Content-Encoding header and original MIME type. For GitHub Pages use the contents of wwwroot as a static artifact, preserving the _framework directory. No API server or credentials are required.

## Browser storage and access

- Add an HTTPS NuGet v3 index from the sidebar. The feed and its service endpoints must accept cross-origin requests from the app. A successful account connection does not guarantee registry access. In particular, GitHub Packages may block the Authorization header during preflight.
- Settings, source addresses, favorites and recent package IDs are saved in local storage for this browser origin and path. Use a dedicated origin for hosting. Avoid secrets in source URLs and names. Other tabs merge changes when saving. Reload to see changes from another tab.
- **Remember on this device** is checked by default for GitHub, GitLab and custom feed credentials. Uncheck it on shared devices. Saved logins are available after reload and across browser tabs. Sign out in Integrations or choose Forget credentials and save the source. This removes the local copy, but does not revoke a token at the provider.
- IndexedDB holds each encrypted login with its own non-exportable AES-256-GCM key. A fresh key and random IV are generated on every save. This allows automatic unlocking. Anyone with access to the browser profile can use remembered accounts, and code running on the same origin can request decryption. Host the app on a dedicated HTTPS origin. Use a dedicated custom domain for GitHub Pages. On *.github.io, account connections and credential entry are disabled. When IndexedDB is blocked on a dedicated host, new connections are session-only. Localhost is a secure context. Reserve the same local port for this app only.
- Local file selection supports multiple packages and matching symbol files. Local files are read in this tab.
- The web experiment is read-only. Publishing, installed NuGet configuration, automatic token renewal, disk caching, native signature checks, automatic companion symbol downloads, folder extraction and embedded video remain outside this build. External README images are opt-in.

## Validation

With Chrome and Node installed, run the isolated vault test from the worktree root.

```powershell
npm.cmd install --prefix web/obj/smoke --no-save --ignore-scripts playwright-core@1.66.1
node --test web/vault.browser.test.mjs
```

Run `node --test web/preferences.test.mjs` to check merging across tabs and unavailable storage. Check the Release build in Chrome by browsing nuget.org, adding a CORS-enabled v3 feed, switching themes, opening package tabs in both modes and inspecting a local package. The publisher still reports trimming and native interop warnings for desktop APIs.
