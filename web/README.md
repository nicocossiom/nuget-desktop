# NuGet Desktop browser experiment

The browser target compiles the desktop sources and styles directly. It hosts Shell as a single Avalonia view. The window frame, updates and desktop tab strip stay on desktop. Middle-click a result to open another browser tab. A link ending in `#Serilog/4.0.0` opens that package version.

## Run locally

Use .NET 10 with the `wasm-tools` workload. From the worktree root, run

```powershell
dotnet publish web -c Release -o web/bin/site
python -m http.server 8080 --bind 127.0.0.1 --directory web/bin/site/wwwroot
```

Open [the local explorer](http://127.0.0.1:8080/). The Python server is for functional testing and does not negotiate precompressed assets. For transfer measurements, serve the generated gzip or Brotli variants with the corresponding Content-Encoding header and original MIME type. For GitHub Pages use the contents of wwwroot as a static artifact, preserving the _framework directory. No API server or credentials are required.

## Scope

- Public nuget.org only. The browser handles networking. The NuGet provider sends anonymous GETs and buffers metadata for synchronous JSON parsing. Package downloads use the shared bounded archive reader.
- Favorites, recent items and preferences last for the current tab. Local inspection reads a single file through the browser picker. It does not upload that file.
- Publishing, feed administration, disk caching, system integration, native trust checks, automatic companion symbol downloads, folder extraction and embedded video are excluded. External README images are off.
- The desktop and web projects use the same assembly name for XAML resources and inspection internals. Keep Avalonia and NuGet package versions in sync. The web project is deliberately outside the desktop solution so desktop builds do not need the WebAssembly toolchain.

## Validation notes

Chrome on Windows loaded the Release build from a local static host. Initial resources transferred about 8.7 MB with Brotli and 11.3 MB with gzip, excluding cross-origin feed responses. Actual hosting compression can differ. The app supports package links on startup and middle-click, while in-app navigation uses its own back and forward controls. Code blocks and source previews use plain text without TextMate. The publisher still reports trimming and native interop warnings for desktop APIs, so verify additional workflows before releasing.
