/* Offline shell for the phone launcher. Prompts never pass through here (they stay in localStorage).
 * The page and its code form one version (library/build_site.py fills in the id and the lists): it is stored completely
 * or not at all, and served from the store. A newer one waits until the page has saved the open prompt and asks for it.
 * The catalog copy (feed.json, catalog-meta.json, orbs.json) always goes to the network; the page keeps its last one.
 * Pictures and films never change under their name: kept up to 32 MiB, least recently used first to go.
 * Other pages share this origin and its storage: only this launcher's own stores and folder are touched. */
const ID = 'dev', FILES = [], LATER = [];
const SHELL = `r4n-shell-${ID}`, ART = 'r4n-art-v2', LIMIT = 32 * 1024 * 1024;
const OURS = /^(r4n-shell-(v[12]|dev|[0-9a-f]{12})|r4n-art-v1)$/;
const BASE = new URL('./', location.href), at = (p) => new URL(p, BASE).href;
const SHELL_URLS = new Set(FILES.map(at)), BOOK = at('art/.used');

self.addEventListener('install', (e) => {
  e.waitUntil(caches.open(SHELL).then((c) => c.addAll(FILES.map((f) => new Request(f, { cache: 'reload' })))));
});
self.addEventListener('activate', (e) => {
  e.waitUntil(caches.keys().then((keys) => Promise.all(keys.filter((k) => k !== SHELL && OURS.test(k)).map((k) => caches.delete(k))))
    .then(() => self.clients.claim()));
});
self.addEventListener('message', (e) => {
  if (e.data === 'use-new-version') e.waitUntil(self.skipWaiting());
  if (e.data === 'keep-pictures') e.waitUntil(LATER.reduce((p, f) => p.then(() => picture(at(f))).catch(() => {}), Promise.resolve()));
});

self.addEventListener('fetch', (e) => {
  const req = e.request, url = new URL(req.url);
  if (req.method !== 'GET') return;
  if (url.origin === BASE.origin && url.pathname.startsWith(BASE.pathname)) {
    const path = url.pathname.slice(BASE.pathname.length);
    if (path === '' || path === 'index.html') e.respondWith(shell(at('./'), req));
    else if (SHELL_URLS.has(BASE.origin + url.pathname)) e.respondWith(shell(BASE.origin + url.pathname, req));
    else if (/^(art|media|stage)\/.+\.(jpg|mp4)$/.test(path)) e.respondWith(picture(BASE.origin + url.pathname));
  } else if (url.hostname === 'raw.githubusercontent.com' && req.destination === 'image') e.respondWith(picture(req.url).catch(() => fetch(req)));
});

const shell = async (url, req) => (await (await caches.open(SHELL)).match(url)) || fetch(req);

let turn = Promise.resolve();
const alone = (work) => (turn = turn.then(work, work));       // one change to the book at a time
const coming = new Map();                                  // downloads under way, shared by everyone who asks
async function picture(url) {
  const c = await caches.open(ART), hit = await c.match(url);
  if (hit) { alone(() => used(c, url)).catch(() => {}); return hit; }
  if (coming.has(url)) return (await coming.get(url)).clone();
  const load = fetch(url, { mode: 'cors', credentials: 'omit', referrerPolicy: 'no-referrer' });
  coming.set(url, load);
  try {
    const res = await load, copy = res.clone();
    if (res.ok) alone(async () => {
      // a stored picture is never written again: replacing it would lose it if the worker is stopped half way
      const b = await copy.blob(); if (b.size > LIMIT / 4 || await c.match(url)) return;
      await c.put(url, new Response(b, { headers: { 'content-type': b.type } })); await used(c, url, b.size);
    }).catch(() => {}).finally(() => coming.delete(url)); else coming.delete(url);
    return res.clone();
  } catch (e) { coming.delete(url); throw e; }
}
/** The book of sizes and last uses; makes room when a picture was added. */
async function used(c, url, size) {
  const r = await c.match(BOOK), now = Date.now(), book = r ? await r.json().catch(() => ({})) : {};
  for (const { url: u } of r ? [] : await c.keys()) if (u !== BOOK) book[u] = [(await (await c.match(u)).blob()).size, now];   // a lost book is written again
  if (!size && book[url] && now - book[url][1] < 3600e3) return;   // seen within the hour: nothing to write
  book[url] = [size || (book[url] ? book[url][0] : 0), now];
  let sum = Object.values(book).reduce((a, [s]) => a + s, 0);
  for (const [u, [s]] of Object.entries(book).sort((a, b) => a[1][1] - b[1][1])) {
    if (sum <= LIMIT) break;
    if (u !== url) { await c.delete(u); delete book[u]; sum -= s; }
  }
  await c.put(BOOK, new Response(JSON.stringify(book)));
}
