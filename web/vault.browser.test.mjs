import { test } from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

// Keep browser testing dependencies outside the static app and publish output.
const { chromium } = createRequire(new URL("./obj/smoke/package.json", import.meta.url))("playwright-core");

test("Chrome stores encrypted logins and notifies other tabs without sharing secrets", async () => {
    const browser = await chromium.launch({channel: "chrome", headless: true});
    try {
        const context = await browser.newContext();
        await context.route(/^https:\/\/(vault\.test|example\.github\.io)\//, route => route.request().url().endsWith("/vault.js")
            ? route.fulfill({ path: fileURLToPath(new URL("./wwwroot/vault.js", import.meta.url)), contentType: "text/javascript" })
            : route.fulfill({ body: "<body></body>", contentType: "text/html" }));
        const pages = await context.newPage();
        await pages.goto("https://example.github.io/nuget-desktop/");
        assert.deepEqual(await pages.evaluate(async () => {
            const { vault } = await import("./vault.js");
            return [vault.publicPreview(), await vault.save("test", "{}"), await vault.read()];
        }), [true, false, ""]);
        const page = await context.newPage();
        const other = await context.newPage();
        for (const tab of [page, other]) {
            await tab.goto("https://vault.test/");
            await tab.evaluate(async () => {
                globalThis.vault = (await import("/vault.js")).vault;
                globalThis.events = 0;
                vault.watch(() => events++);
            });
        }
        await page.evaluate(async () => {
            const assert = (ok, message) => { if (!ok) throw new Error(message); };
            const id = "feed/https://example.invalid/index.json";
            const json = JSON.stringify({Kind:"feed", Address:id.slice(5), User:"sample", Secret:"sample-token"});
            assert(await vault.save(id, json), "saved");
            const db = await new Promise((resolve,reject) => {
                const request = indexedDB.open("NuGetDesktop.credentials.v1");
                request.onsuccess = () => resolve(request.result);
                request.onerror = () => reject(request.error);
            });
            try {
                const record = await new Promise((resolve,reject) => {
                    const request = db.transaction("logins").objectStore("logins").get(id);
                    request.onsuccess = () => resolve(request.result);
                    request.onerror = () => reject(request.error);
                });
                assert(record.key.algorithm.name === "AES-GCM" && record.key.algorithm.length === 256, "AES-256-GCM");
                assert(record.key.extractable === false, "non-exportable key");
                assert(!new TextDecoder().decode(record.data).includes("sample-token"), "encrypted record");
                assert(!JSON.stringify(localStorage).includes("sample-token"), "no plaintext preference");
                assert(JSON.parse(await vault.read())[0].Secret === "sample-token", "restored");
                await new Promise((resolve,reject) => {
                    const tx = db.transaction("logins","readwrite");
                    new Uint8Array(record.data)[0] ^= 1;
                    tx.objectStore("logins").put(record, id);
                    tx.oncomplete = resolve;
                    tx.onabort = reject;
                });
                assert(await vault.read() === "[]", "corrupted record skipped");
                assert(await vault.save(id, json), "reconnected");
                assert(await vault.forget(id), "forgotten");
                assert(await vault.read() === "[]", "empty after deletion");
            } finally { db.close(); }
        });
        await other.waitForFunction(() => events === 3, null, {timeout: 5000});
        await other.evaluate(() => Object.defineProperty(window, "indexedDB", {get() { throw new Error("blocked"); }}));
        assert.equal(await other.evaluate(() => vault.save("test", "{}")), false);
        assert.equal(await other.evaluate(() => vault.read()), "");
    } finally { await browser.close(); }
});
