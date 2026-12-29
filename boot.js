// Each Release build stamps the entry modules and runtime manifest with their content hashes.
const shellName = "NuGetDesktop:shell:" + new URL("./", location.href).pathname;

function readVersion(text) {
    const hashes = text.trim().split(/\s+/);
    return hashes.length === 8 && hashes.every(hash => /^[a-f0-9]{64}$/i.test(hash)) ? hashes : null;
}

async function version() {
    try {
        const response = await fetch("./version.txt", { cache: "no-store", signal: AbortSignal.timeout(4000) });
        if (!response.ok) return null;
        return readVersion(await response.text());
    } catch { return null; }
}

function watchUpdates(current) {
    const banner = document.getElementById("update");
    let dismissed;
    async function check() {
        if (document.hidden) return;
        const latest = (await version())?.join("");
        if (!latest || latest === current || latest === dismissed) return;
        banner.hidden = false;
        document.getElementById("reload").onclick = () => location.reload();
        document.getElementById("later").onclick = () => {
            dismissed = latest;
            banner.hidden = true;
        };
    }
    document.addEventListener("visibilitychange", check);
    window.addEventListener("online", check);
    setInterval(check, 15 * 60 * 1000);
}

// Only populate the shell after this release has actually launched.
async function prepareOffline(hashes, modules, runtimeScripts) {
    const scope = new URL("./", location.href);
    await navigator.serviceWorker.register("./service-worker.js", { scope: scope.href, updateViaCache: "none" });
    const cache = await caches.open(shellName);
    const previous = await cache.match("./version.txt");
    if ((await previous?.text())?.trim().split(/\s+/).join("") === hashes.join("")) return;

    const paths = [
        "./index.html", "./boot.js", "./app.webmanifest", "./icon.svg", "./icon-192.png",
        "./icon-512.png", "./maskable-512.png", "./apple-touch-icon.png", "./version.txt",
        "./_framework/avalonia.js", "./_framework/storage.js", ...modules,
        ...runtimeScripts.map(path => path + "?v=" + hashes[0])
    ];
    const requests = paths.map(path => new Request(new URL(path, scope), {
        cache: path.includes("?v=") ? "force-cache" : "no-cache", credentials: "omit"
    }));
    await cache.addAll(requests);
    const keep = new Set(requests.map(request => request.url));
    for (const old of await cache.keys()) {
        if (!keep.has(old.url)) await cache.delete(old);
    }
}

const loading = document.getElementById("loading");
try {
    let hashes = await version();
    const offline = !hashes && !!navigator.serviceWorker?.controller;
    if (offline) {
        const cache = await caches.open(shellName).catch(() => null);
        const saved = await cache?.match("./version.txt");
        if (saved) hashes = readVersion(await saved.text());
    }
    globalThis.nugetOfflineLaunch = () => offline && !!hashes;
    const modules = ["./_framework/dotnet.js", "./main.js", "./preferences.js", "./vault.js"];
    const urls = modules.map((path, i) => hashes ? path + "?v=" + hashes[i] : path);
    const [{ dotnet }, { start }, { preferences }, { vault }] = await Promise.all(urls.map(url => import(url)));
    const scripts = await start({ dotnet, preferences, vault });
    loading.remove();
    if (hashes) {
        watchUpdates(hashes.join(""));
        if (!offline && "serviceWorker" in navigator)
            prepareOffline(hashes, urls, scripts).catch(error => console.warn("Offline launch unavailable", error));
        // Prepare the optional inspector for installed apps without enlarging ordinary browser startup.
        const prepareInspector = () => globalThis.nugetLoadRendering().catch(() => {});
        window.addEventListener("appinstalled", prepareInspector);
        if (matchMedia("(display-mode: standalone)").matches || navigator.standalone) prepareInspector();
    }
} catch (error) {
    loading.querySelector("progress").remove();
    loading.querySelector("#count").remove();
    loading.querySelector('[role="status"]').textContent = "Could not start NuGet Desktop.";
    const retry = loading.querySelector("button");
    retry.hidden = false;
    retry.onclick = () => location.reload();
    console.error(error);
}
