// PWA Service Worker for NihongoWeb (Blazor WebAssembly static app on Cloudflare)
// Uses network-first for HTML & Blazor boot JS so app updates & mobile reloads never stall on stale cache.

const CACHE_NAME = 'nihongoweb-pwa-v8';

self.addEventListener('install', () => {
    self.skipWaiting();
});

self.addEventListener('activate', (event) => {
    event.waitUntil(
        caches.keys()
            .then((keys) => Promise.all(
                keys.filter((k) => k !== CACHE_NAME).map((k) => caches.delete(k))
            ))
            .then(() => self.clients.claim())
    );
});

self.addEventListener('fetch', (event) => {
    const req = event.request;
    if (req.method !== 'GET') return;

    const url = new URL(req.url);
    if (url.origin !== self.location.origin) return;

    // Navigation & entry/boot scripts: always network-first, fallback to cache only when offline
    const isEntryOrBoot =
        req.mode === 'navigate' ||
        url.pathname === '/' ||
        url.pathname.endsWith('/index.html') ||
        url.pathname === '/manifest.webmanifest' ||
        url.pathname === '/_framework/blazor.webassembly.js' ||
        url.pathname === '/_framework/dotnet.js';

    if (isEntryOrBoot) {
        event.respondWith(
            fetch(req)
                .then((res) => {
                    if (res && res.ok) {
                        const copy = res.clone();
                        const cacheKey = req.mode === 'navigate' ? '/index.html' : req;
                        caches.open(CACHE_NAME).then((c) => c.put(cacheKey, copy)).catch(() => {});
                    }
                    return res;
                })
                .catch(() => caches.match(req.mode === 'navigate' ? '/index.html' : req))
        );
        return;
    }

    // Immutable hashed WASM/assets & static files: cache-first
    event.respondWith(
        caches.match(req).then((cached) => {
            if (cached) return cached;

            return fetch(req).then((res) => {
                if (res && res.ok && res.type === 'basic') {
                    const copy = res.clone();
                    caches.open(CACHE_NAME).then((c) => c.put(req, copy)).catch(() => {});
                }
                return res;
            });
        })
    );
});
