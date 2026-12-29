import { test } from "node:test";
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { createRequire } from "node:module";
import { readFile } from "node:fs/promises";
import { extname, join } from "node:path";

const { chromium, webkit } = createRequire(new URL("./obj/smoke/package.json", import.meta.url))("playwright-core");
const root = process.env.WEB_ROOT ?? "web/bin/site/wwwroot";
const scope = "/nuget-desktop/";
const types = { ".html":"text/html", ".js":"text/javascript", ".wasm":"application/wasm", ".gz":"application/gzip",
    ".svg":"image/svg+xml", ".png":"image/png", ".webmanifest":"application/manifest+json", ".txt":"text/plain" };

// A real loopback origin is needed for service worker installation and offline navigation.
for (const channel of (process.env.PWA_BROWSERS ?? "chrome").split(",")) test("Installed app shell on " + channel, async t => {
    const server = createServer(async (req, res) => {
        const path = new URL(req.url, "http://localhost").pathname;
        const file = path.slice(scope.length) || "index.html";
        if (!path.startsWith(scope) || !/^(?:_framework\/)?[\w.-]+$/.test(file)) return res.writeHead(404).end();
        try {
            const body = await readFile(join(root, file));
            res.writeHead(200, { "Content-Type": types[extname(file)] ?? "application/octet-stream" }).end(body);
        } catch { res.writeHead(404).end(); }
    });
    await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
    t.after(() => { if (server.listening) server.close(); });
    const base = "http://127.0.0.1:" + server.address().port + scope;
    const engine = channel === "webkit" ? webkit : chromium;
    const mobile = channel !== "msedge";
    const context = await engine.launchPersistentContext("", {
        channel: channel === "webkit" ? undefined : channel,
        viewport: mobile ? { width: 320, height: 640 } : { width: 1152, height: 760 },
        isMobile: mobile, hasTouch: mobile
    });
    t.after(() => context.close());
    const page = await context.newPage();
    const errors = [];
    page.on("pageerror", e => errors.push(e.message));
    if (channel === "webkit") await page.addInitScript(() =>
        Object.defineProperty(navigator, "standalone", { value: true }));
    await page.goto(base);
    const ready = async () => {
        await page.locator("#loading").waitFor({ state: "detached", timeout: 30000 });
        await page.locator("canvas").first().waitFor();
    };
    await ready();
    await page.waitForFunction(async () => navigator.serviceWorker.controller &&
        !!await caches.match("./version.txt", {cacheName: "NuGetDesktop:shell:/nuget-desktop/"}), null, {timeout: 20000});
    assert.equal(await page.evaluate(async () => (await navigator.serviceWorker.ready).scope), base);
    if (channel !== "webkit") {
        const cdp = await context.newCDPSession(page);
        const manifest = await cdp.send("Page.getAppManifest");
        assert.deepEqual(manifest.errors, []);
        const app = JSON.parse(manifest.data);
        assert.equal(new URL(app.start_url, manifest.url).href, base);
        assert.equal(new URL(app.scope, manifest.url).href, base);
        assert.equal(app.display, "standalone");
        assert.deepEqual((await cdp.send("Page.getInstallabilityErrors")).installabilityErrors, []);
    }
    // Exercise the post-install warmup without installing an app in the user's OS.
    if (channel !== "webkit") await page.evaluate(() => window.dispatchEvent(new Event("appinstalled")));
    await page.waitForFunction(async () => {
        const cache = await caches.open("NuGetDesktop:wasm:/nuget-desktop/");
        return (await cache.keys()).some(r => r.url.includes("TextMateSharp.Grammars"));
    });
    await page.evaluate(() => globalThis.nugetLoadRendering());
    assert.equal(await page.evaluate(() => globalThis.nugetOfflineLaunch()), false);
    if (process.env.PWA_CAPTURE) await page.screenshot({path: process.env.PWA_CAPTURE + channel + ".png"});
    // Shut down the origin as well. A browser can report online while its worker is offline.
    server.close();
    server.closeAllConnections();
    await context.setOffline(true);
    await page.reload({waitUntil:"domcontentloaded"});
    await ready();
    assert.equal(await page.evaluate(() => globalThis.nugetOfflineLaunch()), true);
    await page.evaluate(() => globalThis.nugetLoadRendering());
    assert.deepEqual(errors, []);
    assert.equal(await page.evaluate(() => navigator.serviceWorker.controller?.scriptURL), base + "service-worker.js");
    assert.equal(await page.evaluate(() => fetch("./unrelated").then(() => true, () => false)), false);
    if (process.env.PWA_CAPTURE) await page.screenshot({path: process.env.PWA_CAPTURE + channel + "-offline.png"});
});
