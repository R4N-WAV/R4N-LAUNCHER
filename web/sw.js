/* Offline shell for the phone launcher. Prompts never pass through here (they stay in localStorage).
 * The page and its files: network first, cached copy when offline. The catalog copy (feed.json,
 * catalog-meta.json) always goes to the network; the page keeps its own last verified copy.
 * Covers are commit-pinned raw.githubusercontent.com URLs, so a cached cover never goes stale. */
const SHELL = 'r4n-shell-v2', ART = 'r4n-art-v1';
const FILES = ['./', 'index.html', 'style.css', 'app.js', 'manifest.webmanifest', 'icons/favicon.png', 'icons/favicon-32.png', 'icons/favicon.ico', 'icons/icon-180.png', 'icons/icon-192.png', 'icons/icon-512.png'];

self.addEventListener('install', (e) => {
  e.waitUntil(caches.open(SHELL).then((c) => c.addAll(FILES)).then(() => self.skipWaiting()));
});
self.addEventListener('activate', (e) => {
  e.waitUntil(caches.keys().then((keys) => Promise.all(keys.filter((k) => k !== SHELL && k !== ART).map((k) => caches.delete(k))))
    .then(() => self.clients.claim()));
});
self.addEventListener('fetch', (e) => {
  const req = e.request;
  if (req.method !== 'GET') return;
  const url = new URL(req.url);
  if (url.origin === location.origin) {
    if (/\/(feed|catalog-meta)\.json$/.test(url.pathname)) return;   // straight to the network
    e.respondWith(fetch(req).then((res) => {
      if (res.ok) { const copy = res.clone(); caches.open(SHELL).then((c) => c.put(req, copy)); }
      return res;
    }).catch(() => caches.match(req, { ignoreSearch: true }).then((r) => r || (req.mode === 'navigate' ? caches.match('index.html') : Response.error()))));
  } else if (url.hostname === 'raw.githubusercontent.com' && req.destination === 'image') {
    e.respondWith(caches.open(ART).then((c) => c.match(req).then((hit) => hit || fetch(req).then((res) => { c.put(req, res.clone()); return res; }))));
  }
});
