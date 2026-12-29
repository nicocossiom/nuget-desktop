const loading = document.getElementById("loading");
const status = loading.querySelector('[role="status"]');
const progress = loading.querySelector("progress");
const count = document.getElementById("count");

// Static hosts may serve .wasm without negotiating the SDK's precompressed files.
let gzipAvailable;
async function compressed(url, integrity) {
    try {
        // Reuse the first request as a probe, so an uncompressed deployment only gets one 404.
        let response;
        if (!gzipAvailable) {
            const first = fetch(url + ".gz");
            gzipAvailable = first.then(r => r.ok, () => false);
            response = await first;
        } else if (await gzipAvailable) {
            response = await fetch(url + ".gz");
        } else {
            return fetch(url, { integrity });
        }
        if (!response.ok) throw new Error(response.statusText);
        const stream = response.body.pipeThrough(new DecompressionStream("gzip"));
        const bytes = await new Response(stream).arrayBuffer();
        if (!await verified(bytes, integrity)) throw new Error("Unexpected assembly hash");
        return wasm(bytes);
    } catch {
        return fetch(url, { integrity });
    }
}

// Cache only runtime-manifest assemblies. The browser may deny storage or evict entries.
async function openCache() {
    try { return await caches.open("NuGetDesktop:wasm:" + new URL(".", import.meta.url).pathname); }
    catch { return null; }
}

async function verified(bytes, integrity) {
    const hash = await crypto.subtle.digest("SHA-256", bytes);
    return "sha256-" + btoa(String.fromCharCode(...new Uint8Array(hash))) === integrity;
}

function wasm(bytes) {
    return new Response(bytes, { headers: { "Content-Type": "application/wasm" } });
}

async function assembly(cache, url, integrity, gzip) {
    if (cache) {
        try {
            const cached = await cache.match(url);
            if (cached) {
                const bytes = await cached.arrayBuffer();
                if (await verified(bytes, integrity)) return wasm(bytes);
                await cache.delete(url);
            }
        } catch { /* Continue without cache access. */ }
    }
    const response = await (gzip ? compressed(url, integrity) : fetch(url, { integrity }));
    if (cache && response.ok) {
        try { await cache.put(url, response.clone()); }
        catch { /* Quota exhaustion must not block startup. */ }
    }
    return response;
}

async function prune(cache, resources) {
    const current = new Set([resources.assembly, resources.coreAssembly, resources.lazyAssembly, resources.wasmNative]
        .flat().map(asset => new URL(asset.name, new URL("./_framework/", import.meta.url)).href));
    for (const request of await cache.keys()) {
        if (!current.has(request.url)) await cache.delete(request);
    }
}

export async function start({ vault, preferences, dotnet }) {
    const cache = await openCache();
    globalThis.nugetVault = vault;
    const store = preferences("NuGetDesktop:" + location.pathname + ":v1");
    globalThis.nugetLoad = store.load;
    globalThis.nugetSave = store.save;
    globalThis.nugetRoute = () => location.hash.slice(1);
    globalThis.nugetOpen = (address, id, version) => {
        const source = id && address === "https://api.nuget.org/v3/index.json" ? "" : "/" + encodeURIComponent(address);
        window.open("#" + id + "/" + version + source, "_blank", "noopener");
    };

    // Avalonia handles context menus and middle clicks inside its canvas.
    const app = document.getElementById("app");
    app.addEventListener("contextmenu", event => event.preventDefault());
    app.addEventListener("mousedown", event => { if (event.button === 1) event.preventDefault(); });

    // Keep NuGetDesktop.Markdown eager because package icons use its RemoteImages helper.
    const rendering = new Set([
        "TextMateSharp.Grammars.wasm", "TextMateSharp.wasm", "Onigwrap.wasm", "Markdig.wasm",
        "Mermaider.wasm", "Svg.Custom.wasm", "Svg.Model.wasm", "Svg.Skia.wasm", "ShimSkiaSharp.wasm", "ExCSS.wasm"
    ]);
    let deferred = [];
    let useGzip = false;
    let startupFiles = 0;
    status.textContent = "Loading app files…";
    const runtime = await dotnet
        .withOnConfigLoaded(config => {
            useGzip = config.debugLevel === 0 && !!globalThis.DecompressionStream && !!globalThis.crypto?.subtle;
            const resources = config.resources;
            deferred = resources.assembly.filter(asset => rendering.has(asset.virtualPath));
            resources.lazyAssembly = [...(resources.lazyAssembly ?? []), ...deferred];
            resources.assembly = resources.assembly.filter(asset => !rendering.has(asset.virtualPath));
            // The runtime reports only scheduled downloads in its running total.
            startupFiles = resources.assembly.length + resources.coreAssembly.length + resources.wasmNative.length;
        })
        .withResourceLoader((type, name, url, integrity) => {
            if (name.endsWith(".wasm") && integrity?.startsWith("sha256-") && globalThis.crypto?.subtle)
                return assembly(cache, url, integrity, useGzip);
        })
        .withModuleConfig({
            onDownloadResourceProgress(done, total) {
                total = Math.max(startupFiles, total);
                progress.max = total;
                progress.value = done;
                count.textContent = done + " / " + total;
            }
        }).create();

    // The .NET 10 runtime resolves lazy assemblies by their unfingerprinted names.
    let pending;
    globalThis.nugetLoadRendering = async () => {
        pending ??= Promise.all(deferred.map(asset => runtime.INTERNAL.loadLazyAssembly(asset.virtualPath)));
        try { await pending; }
        catch (error) {
            pending = undefined;
            if (!navigator.onLine) throw new Error("Connect once to download the package inspector.");
            throw error;
        }
    };

    progress.value = progress.max;
    status.textContent = "Starting NuGet Desktop…";
    count.textContent = "";
    await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
    const resources = runtime.getConfig().resources;
    if (cache) prune(cache, resources).catch(() => {});
    return [...resources.jsModuleNative, ...resources.jsModuleRuntime].map(asset => "./_framework/" + asset.name);
}
