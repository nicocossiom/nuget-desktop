// Only the launch files populated by boot.js are eligible for offline use.
// Registry requests, downloads and the runtime's integrity-checked WASM cache stay separate.
const scope = self.registration.scope;
const shell = "NuGetDesktop:shell:" + new URL(scope).pathname;

self.addEventListener("activate", event => event.waitUntil(self.clients.claim()));

self.addEventListener("fetch", event => {
    const request = event.request;
    if (request.method !== "GET" || !request.url.startsWith(scope) || request.headers.has("Authorization")) return;
    const url = new URL(request.url);
    const path = url.pathname.slice(new URL(scope).pathname.length);
    const launch = path === "" || path === "index.html";
    if (!launch && !/^(?:app\.webmanifest|[\w-]+\.(?:png|svg|js)|_framework\/[\w.-]+\.js)$/.test(path)) return;
    event.respondWith(serve(request, launch ? new URL("index.html", scope).href : request.url));
});

async function serve(request, key) {
    const cache = await caches.open(shell).catch(() => null);
    const cached = await cache?.match(key);
    if (!cached) return fetch(request);
    if (!self.navigator.onLine || new URL(key).searchParams.has("v")) return cached;
    try {
        const response = await fetch(request);
        return response.status >= 500 ? cached : response;
    } catch { return cached; }
}
