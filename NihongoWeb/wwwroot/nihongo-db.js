// IndexedDB key-value persistence module for NihongoWeb static app.
// Resolves writes strictly on tx.oncomplete so mobile browsers (iOS Safari / Android Chrome)
// finish flushing to disk before any page reload.

const DB_NAME = 'NihongoWebDB';
const DB_VERSION = 1;
const STORE_NAME = 'kv';

let dbPromise = null;

function openDb() {
    if (dbPromise) return dbPromise;

    dbPromise = new Promise((resolve, reject) => {
        if (typeof indexedDB === 'undefined') {
            reject(new Error('IndexedDB unavailable'));
            return;
        }

        const request = indexedDB.open(DB_NAME, DB_VERSION);
        request.onupgradeneeded = () => {
            const db = request.result;
            if (!db.objectStoreNames.contains(STORE_NAME)) {
                db.createObjectStore(STORE_NAME);
            }
        };
        request.onsuccess = () => {
            const db = request.result;
            db.onclose = () => { dbPromise = null; };
            db.onversionchange = () => {
                db.close();
                dbPromise = null;
            };
            resolve(db);
        };
        request.onerror = () => {
            dbPromise = null;
            reject(request.error);
        };
    });

    return dbPromise;
}

export async function getItem(key) {
    try {
        const db = await openDb();
        return await new Promise((resolve, reject) => {
            const tx = db.transaction(STORE_NAME, 'readonly');
            const store = tx.objectStore(STORE_NAME);
            const req = store.get(key);
            req.onsuccess = () => resolve(req.result ?? null);
            req.onerror = () => reject(req.error);
        });
    } catch {
        try {
            return window.localStorage.getItem(`nihongo_kv_${key}`);
        } catch {
            return null;
        }
    }
}

export async function setItem(key, value) {
    try {
        const db = await openDb();
        await new Promise((resolve, reject) => {
            const tx = db.transaction(STORE_NAME, 'readwrite');
            const store = tx.objectStore(STORE_NAME);
            store.put(value, key);
            tx.oncomplete = () => resolve();
            tx.onerror = () => reject(tx.error || new Error('IndexedDB transaction failed'));
            tx.onabort = () => reject(tx.error || new Error('IndexedDB transaction aborted'));
        });
        return { ok: true, backend: 'indexeddb', error: null };
    } catch (idbErr) {
        try {
            window.localStorage.setItem(`nihongo_kv_${key}`, value);
            return { ok: true, backend: 'localstorage', error: null };
        } catch (lsErr) {
            return {
                ok: false,
                backend: 'none',
                error: `IndexedDB: ${idbErr?.message || idbErr}; localStorage: ${lsErr?.message || lsErr}`
            };
        }
    }
}

export async function removeItem(key) {
    try {
        const db = await openDb();
        await new Promise((resolve, reject) => {
            const tx = db.transaction(STORE_NAME, 'readwrite');
            const store = tx.objectStore(STORE_NAME);
            store.delete(key);
            tx.oncomplete = () => resolve();
            tx.onerror = () => reject(tx.error);
            tx.onabort = () => reject(tx.error);
        });
    } catch {
        try {
            window.localStorage.removeItem(`nihongo_kv_${key}`);
        } catch {
            // ignore
        }
    }
}

export async function clearAll() {
    try {
        const db = await openDb();
        await new Promise((resolve, reject) => {
            const tx = db.transaction(STORE_NAME, 'readwrite');
            const store = tx.objectStore(STORE_NAME);
            store.clear();
            tx.oncomplete = () => resolve();
            tx.onerror = () => reject(tx.error);
            tx.onabort = () => reject(tx.error);
        });
    } catch {
        // ignore
    }
}
