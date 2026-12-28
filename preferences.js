const equal = (a, b) => JSON.stringify(a) === JSON.stringify(b);
const visitKey = b => [b.Address, b.Id, b.Version].join("\n");

// Apply only edits made in this tab, using the last local snapshot as the baseline.
function merge(previous, current, stored) {
    for (const [key, value] of Object.entries(current)) {
        const old = previous[key];
        if (equal(old, value)) continue;
        if (old && stored[key] && !Array.isArray(value) && typeof value === "object" && value) {
            for (const k of Object.keys(old)) if (!(k in value)) delete stored[key][k];
            for (const [k,v] of Object.entries(value)) if (!equal(old[k],v)) stored[key][k] = v;
        } else if (old && stored[key] && ["Sources", "Favorites", "Recent"].includes(key)) {
            const id = key === "Sources" ? item => item.Address : visitKey;
            const before = new Map(old.map(item => [id(item), item]));
            const latest = new Map(stored[key].map(item => [id(item), item]));
            const local = value.map(item => equal(before.get(id(item)), item) ? latest.get(id(item)) : item).filter(Boolean);
            const addedElsewhere = stored[key].filter(item => !before.has(id(item)) && !value.some(v => id(v) === id(item)));
            stored[key] = local.concat(addedElsewhere);
        } else stored[key] = value;
    }
    if (stored.Recent && stored.Visits) {
        const date = item => Date.parse(stored.Visits[visitKey(item)]) || 0;
        stored.Recent = stored.Recent.sort((a,b) => date(b) - date(a)).slice(0,100);
        const keys = new Set(stored.Recent.map(visitKey));
        for (const k of Object.keys(stored.Visits)) if (!keys.has(k)) delete stored.Visits[k];
    }
    return stored;
}

export function preferences(key) {
    let previous = {};
    return {
        load() {
            try {
                const json = localStorage.getItem(key);
                previous = JSON.parse(json) ?? {};
                return json;
            } catch { return null; }
        },
        save(json) {
            try {
                const current = JSON.parse(json);
                const stored = JSON.parse(localStorage.getItem(key)) ?? {};
                localStorage.setItem(key, JSON.stringify(merge(previous, current, stored)));
                previous = current;
                return true;
            } catch { return false; }
        }
    };
}
