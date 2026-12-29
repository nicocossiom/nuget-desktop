import { test } from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { readFile } from "node:fs/promises";
import { extname, join } from "node:path";

const { chromium } = createRequire(new URL("./obj/smoke/package.json", import.meta.url))("playwright-core");
const root = process.env.WEB_ROOT ?? "web/bin/site/wwwroot";
const types = { ".html":"text/html", ".js":"text/javascript", ".wasm":"application/wasm", ".gz":"application/gzip", ".svg":"image/svg+xml" };

for (const gzip of [true, false]) test("Cold start " + (gzip ? "with gzip" : "without sidecars"), async () => {
    const browser = await chromium.launch({ channel: "chrome", headless: true });
    try {
        const page = await browser.newPage({ viewport: { width: 375, height: 720 } });
        const files = new Set();
        let probes = 0;
        let updated = false;
        let bootBytes = 0;
        await page.addInitScript(() => {
            window.progressSeen = false;
            new MutationObserver(() => {
                if (document.querySelector("progress")?.value > 0) window.progressSeen = true;
            }).observe(document, { subtree: true, attributes: true });
        });
        const errors = [];
        page.on("pageerror", error => errors.push(error.message));
        await page.route("**/*", async route => {
            const url = new URL(route.request().url());
            if (!url.href.startsWith("https://example.github.io/nuget-desktop/")) return route.abort();
            const file = url.pathname.slice("/nuget-desktop/".length) || "index.html";
            try {
                if (!gzip && file.endsWith(".gz")) {
                    probes++;
                    return route.fulfill({ status:404 });
                }
                let body = await readFile(join(root, file));
                if (updated && file === "version.txt") body = Buffer.from(("A".repeat(64) + "\n").repeat(8));
                bootBytes += body.length;
                files.add(file);
                await route.fulfill({ body, contentType: types[extname(file)] });
            } catch { await route.fulfill({ status:404 }); }
        });
        await page.goto("https://example.github.io/nuget-desktop/", { waitUntil: "domcontentloaded" });
        if (gzip && process.env.CAPTURE_STARTUP) {
            await page.waitForFunction(() => window.progressSeen);
            await page.screenshot({path: process.env.CAPTURE_STARTUP});
        }
        await page.waitForSelector("#loading", { state:"detached", timeout:15000 });
        await page.waitForSelector("canvas");
        assert.ok(await page.evaluate(() => window.progressSeen));
        console.log("Cold boot response bytes", bootBytes);
        if (gzip) {
            assert.ok(bootBytes < 12_000_000);
            assert.ok(![...files].some(f => f.endsWith(".wasm")));
        } else {
            assert.equal(probes, 1);
            assert.ok(bootBytes < 28_000_000);
        }
        assert.ok(![...files].some(f => f.includes("TextMateSharp.Grammars")));
        await page.evaluate(() => globalThis.nugetLoadRendering());
        assert.ok([...files].some(f => f.includes("TextMateSharp.Grammars")));
        files.clear();
        bootBytes = 0;
        await page.reload({ waitUntil: "domcontentloaded" });
        await page.waitForSelector("#loading", { state: "detached", timeout: 15000 });
        await page.waitForSelector("canvas");
        await page.evaluate(() => globalThis.nugetLoadRendering());
        console.log("Warm reload response bytes", bootBytes);
        assert.deepEqual([...files].filter(f => f.includes(".wasm")), []);
        if (gzip) {
            // A damaged entry must be replaced without fetching the other assemblies again.
            const damaged = await page.evaluate(async () => {
                const cache = await caches.open("NuGetDesktop:wasm:/nuget-desktop/");
                const key = (await cache.keys()).find(r => r.url.includes("/NuGetDesktop."));
                await cache.put(key, new Response("corrupted"));
                return new URL(key.url).pathname.split("/").pop();
            });
            files.clear();
            await page.reload({ waitUntil: "domcontentloaded" });
            await page.waitForSelector("#loading", { state: "detached", timeout: 20000 });
            await page.evaluate(() => globalThis.nugetLoadRendering());
            assert.deepEqual([...files].filter(f => f.includes(".wasm")), ["_framework/" + damaged + ".gz"]);
        }
        updated = true;
        await page.evaluate(() => window.dispatchEvent(new Event("online")));
        await page.locator("#update").waitFor({ timeout: 3000 });
        if (gzip) {
            await page.locator("#later").click();
        } else {
            await Promise.all([page.waitForEvent("domcontentloaded"), page.locator("#reload").click()]);
            await page.waitForSelector("#loading", { state: "detached", timeout: 20000 });
        }
        assert.ok(await page.locator("#update").isHidden());
        assert.deepEqual(errors, []);
    } finally { await browser.close(); }
});
