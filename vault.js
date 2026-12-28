// IndexedDB stores CryptoKey objects through structured cloning. Each replacement
// gets a fresh non-exportable key. The key and ciphertext commit atomically.
const dbName = "NuGetDesktop.credentials.v1";
const storeName = "logins";
const utf8 = new TextEncoder();
const wakeKey = dbName + ".changed";
let channel;
try { channel = new BroadcastChannel(dbName); } catch { /* use storage events */ }

function publicPreview() {
    return location.hostname.replace(/\.$/, "").endsWith(".github.io");
}

function available() {
    // Separate project paths on a shared Pages host are not separate origins.
    return isSecureContext && crypto.subtle && globalThis.indexedDB &&
        !publicPreview();
}

function open() {
    return new Promise((resolve, reject) => {
        if (!available()) return reject();
        const request = indexedDB.open(dbName, 1);
        request.onupgradeneeded = () => request.result.createObjectStore(storeName);
        request.onerror = () => reject();
        request.onblocked = () => reject();
        request.onsuccess = () => resolve(request.result);
    });
}

async function transaction(mode, action) {
    const db = await open();
    try {
        return await new Promise((resolve, reject) => {
            const tx = db.transaction(storeName, mode);
            tx.onabort = () => reject();
            const request = action(tx.objectStore(storeName));
            tx.oncomplete = () => resolve(request.result);
        });
    } finally { db.close(); }
}

function announce() {
    // No account details or secrets cross the channel.
    if (channel) channel.postMessage("changed");
    else {
        try { localStorage.setItem(wakeKey, crypto.randomUUID()); } catch { /* best effort */ }
    }
}

function bind(id, iv) {
    return { name: "AES-GCM", iv, additionalData: utf8.encode(dbName + "/" + id) };
}

async function save(id, json) {
    try {
        if (!available()) return false;
        const key = await crypto.subtle.generateKey({name: "AES-GCM", length: 256}, false, ["encrypt", "decrypt"]);
        const iv = crypto.getRandomValues(new Uint8Array(12));
        const data = await crypto.subtle.encrypt(bind(id, iv), key, utf8.encode(json));
        await transaction("readwrite", store => store.put({id, key, iv, data}, id));
        announce();
        return true;
    } catch { return false; }
}

async function forget(id) {
    try {
        await transaction("readwrite", store => store.delete(id));
        announce();
        return true;
    } catch { return false; }
}

async function read() {
    try {
        const records = await transaction("readonly", store => store.getAll());
        const results = [];
        for (const {id, key, iv, data} of records) {
            try {
                const plain = await crypto.subtle.decrypt(bind(id, iv), key, data);
                results.push(JSON.parse(new TextDecoder().decode(plain)));
            } catch { /* A damaged record must not block other accounts. */ }
        }
        return JSON.stringify(results);
    } catch { return ""; }
}

function watch(refresh) {
    if (channel) channel.onmessage = () => refresh();
    else window.addEventListener("storage", event => { if (event.key === wakeKey) refresh(); });
    window.addEventListener("pageshow", event => { if (event.persisted) refresh(); });
}

export const vault = { publicPreview, save, forget, read, watch };
