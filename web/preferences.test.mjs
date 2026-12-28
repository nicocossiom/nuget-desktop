import { test } from "node:test";
import assert from "node:assert/strict";
import { preferences } from "./wwwroot/preferences.js";

test("independent tabs preserve feeds, history, favorites and appearance", () => {
    const data = new Map();
    globalThis.localStorage = { getItem: key => data.get(key) ?? null, setItem: (key,v) => data.set(key,v) };
    const first = preferences("test"), second = preferences("test");
    const a = { Sources: [], Favorites: [], Recent: [], Visits: {}, UseBrowserTabs: false };
    assert.ok(first.save(JSON.stringify(a)));
    const b = JSON.parse(second.load());
    const visit = (state, id, date) => {
        const packageRef = { Address: "feed", Id: id, Version: "1" };
        state.Recent.push(packageRef);
        state.Favorites.push(packageRef);
        state.Visits[["feed", id, "1"].join("\n")] = date;
        state.Sources.push({Address: id});
    };
    visit(a, "first", "2026-01-01");
    visit(b, "second", "2026-01-02");
    a.UseBrowserTabs = true;
    first.save(JSON.stringify(a));
    second.save(JSON.stringify(b));
    let stored = JSON.parse(data.get("test"));
    assert.deepEqual(stored.Recent.map(x=>x.Id), ["second", "first"]);
    assert.equal(stored.Sources.length, 2);
    assert.equal(stored.Favorites.length, 2);
    assert.equal(stored.UseBrowserTabs, true);
    a.Favorites = [];
    first.save(JSON.stringify(a));
    assert.deepEqual(JSON.parse(data.get("test")).Favorites, b.Favorites);
});

test("disabled storage does not block launch", () => {
    globalThis.localStorage = { getItem() { throw new Error("disabled"); } };
    const tab = preferences("disabled");
    assert.equal(tab.load(), null);
    assert.equal(tab.save("{}"), false);
});
