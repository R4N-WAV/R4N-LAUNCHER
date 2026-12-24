// The built phone site in Chromium, at its real path below another origin's root.
//   node --test tests/web/site.test.mjs     (needs playwright, and python with pillow and numpy for the build)
// Software rendering is allowed here on purpose: these tests are about behaviour, not evidence of a graphics card.
import { describe, test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import http from 'node:http';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { createHash } from 'node:crypto';

const require = createRequire(import.meta.url), { chromium } = require('playwright');
const ROOT = path.resolve(import.meta.dirname, '../..'), OLD = path.join(import.meta.dirname, 'site-1.2.1'), P = '/R4N-LAUNCHER/';
const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.webmanifest': 'application/manifest+json', '.png': 'image/png', '.jpg': 'image/jpeg', '.ico': 'image/x-icon' };
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'site-')), NEW = path.join(tmp, 'new'), NEWER = path.join(tmp, 'newer');
let browser;

const release = (version, channel = 'stable') => ({ version, channel, publishedUtc: '2026-12-01T00:00:00Z', releaseNotes: 'Notes', releaseUrl: 'https://github.com/x' });
const feed = (sequence = 5, cry = '1.6.0') => {
  const map = JSON.parse(fs.readFileSync(path.join(ROOT, 'library/library.json')));
  return { schema: 1, sequence, generatedUtc: '2026-12-22T08:00:00Z', expiresUtc: '2036-01-01T00:00:00Z',
    products: Object.keys(map.groups).map((id) => ({ productId: id, displayName: id.slice(4).toUpperCase(), category: 'Test', description: 'About it', releases: [release(id === 'r4n.cry' ? cry : '1.0.0'), release('0.9.0-beta.2', 'beta')] })) };
};

before(async () => {
  execFileSync('python3', [path.join(ROOT, 'library/build_site.py'), '--out', NEW]);
  fs.cpSync(NEW, NEWER, { recursive: true });                              // the next version: same files, another id
  const id = fs.readdirSync(path.join(NEW, 'v'))[0], next = 'f'.repeat(12);
  fs.renameSync(path.join(NEWER, 'v', id), path.join(NEWER, 'v', next));
  for (const f of ['index.html', 'sw.js']) fs.writeFileSync(path.join(NEWER, f), fs.readFileSync(path.join(NEW, f), 'utf8').replaceAll(id, next));
  browser = await chromium.launch();
});
after(async () => { await browser.close(); fs.rmSync(tmp, { recursive: true }); });

/** A site that can change its version, go offline, and count what is asked of it. */
async function site(t, dir = NEW) {
  const s = { dir, feed: feed(), status: 200, delay: 0, asked: [] };
  const server = http.createServer(async (q, r) => {
    const u = decodeURIComponent(q.url.split('?')[0]); s.asked.push(u);
    if (!u.startsWith(P)) return void r.writeHead(200, { 'content-type': 'text/html' }).end('another app');
    const f = u.slice(P.length) || 'index.html';
    if (f === 'feed.json') { if (s.delay) await new Promise((k) => setTimeout(k, s.delay)); return void r.writeHead(s.status, { 'content-type': 'application/json' }).end(JSON.stringify(s.feed)); }
    const file = path.join(s.dir, f);
    if (!fs.existsSync(file) || !fs.statSync(file).isFile()) return void r.writeHead(404).end();
    r.writeHead(200, { 'content-type': TYPES[path.extname(f)] || 'application/octet-stream', 'cache-control': 'max-age=600' }).end(s.dir === OLD && f === 'app.js' ? fs.readFileSync(file, 'utf8').replace("location.protocol === 'https:'", 'true') : fs.readFileSync(file));   // 1.2.1 went offline-capable over https only
  });
  await new Promise((k) => server.listen(0, '127.0.0.1', k));
  s.origin = `http://127.0.0.1:${server.address().port}`; s.url = s.origin + P;
  t.after(() => { server.closeAllConnections(); server.close(); });
  return s;
}
async function phone(t, s, { gl = 'soft', sw = 'block', ...o } = {}) {
  const c = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true, serviceWorkers: sw, ...o });
  t.after(() => c.close());
  await c.addInitScript((gl) => {
    const g = HTMLCanvasElement.prototype.getContext;
    HTMLCanvasElement.prototype.getContext = function (k, a) { return gl === 'none' ? null : (window.gl = g.call(this, k, a && { ...a, failIfMajorPerformanceCaveat: false })); };
    window.frames3d = 0; const d = WebGL2RenderingContext.prototype.clear; WebGL2RenderingContext.prototype.clear = function (m) { window.frames3d++; return d.call(this, m); };
    window.draws = 0; const e = WebGL2RenderingContext.prototype.drawElements; WebGL2RenderingContext.prototype.drawElements = function (...x) { window.draws++; return e.apply(this, x); };
  }, gl);
  c.errors = []; c.on('weberror', (e) => c.errors.push(e.error().message));
  t.after(() => assert.deepEqual(c.errors, []));
  return c;
}
async function open(c, url) { const p = await c.newPage(); await p.goto(url); return p; }
/** At least one frame, then `quiet` ms without another. Not waitForFunction: it does not await a promise, so it would pass at once. */
const settled = async (p, quiet = 1000) => assert.ok(await p.evaluate((quiet) => new Promise((k) => {
  const start = performance.now(); let n = -1, since = 0;
  const look = () => { const now = performance.now(); if (window.frames3d !== n) { n = window.frames3d; since = now; } if (n > 0 && now - since >= quiet) k(true); else if (now - start > 30000) k(false); else setTimeout(look, 50); }; look();
}), quiet), 'it never came to rest');
const stored = (p, k = 'r4n.prompts.v1') => p.evaluate((k) => localStorage.getItem(k), k);
const guid = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const prompt = (n, title, body, pinned = false) => ({ id: guid(n), title, body, pinned, createdUtc: '2026-12-01T00:00:00.000Z', editedUtc: `2026-12-0${n}T00:00:00.000Z`, deletedUtc: null });
const seed = (c, prompts) => c.addInitScript((v) => { if (location.protocol !== 'http:') return; if (!localStorage.getItem('seeded')) { localStorage.setItem('seeded', 1); localStorage.setItem('r4n.prompts.v1', v); } }, typeof prompts === 'string' ? prompts : JSON.stringify({ schema: 1, prompts }));

/** Presses Reload: every open page follows. When the browser keeps the old worker (seen under load), the page says to close
 *  and open it again; then that has to work, with nothing lost. */
async function handOver(t, c, from, pages, urls) {
  const moved = Promise.all(pages.map((p) => p.waitForNavigation({ timeout: 25000 }))).then(() => true, () => false);
  await from.click('#freshGo');
  if (await Promise.race([moved, from.waitForFunction(() => /Close this page everywhere/.test(document.getElementById('toastText')?.textContent || ''), null, { timeout: 25000 }).then(() => false, () => moved)])) return pages;
  t.diagnostic('the old worker stayed: closed and opened again');
  for (const p of pages) await p.close();
  await new Promise((k) => setTimeout(k, 1500));
  const again = []; for (const u of urls) again.push(await open(c, u));
  return again;
}

describe('the phone site', { concurrency: 3 }, () => {
test('Library: four sections, real sphere draws, no idle frames', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url);
  await p.waitForFunction(() => document.querySelectorAll('.orb').length === 15); await settled(p, 3000);
  assert.deepEqual(await p.$$eval('#orbs section', (l) => l.map((x) => [x.querySelector('h2').textContent, x.querySelectorAll('.orb').length])), [['Mixing', 3], ['Instrument', 3], ['Effect', 5], ['Tools & Applications', 4]]);
  assert.equal(await p.evaluate(() => location.hash), '#/library');
  const g = await p.evaluate(() => ({ mode: document.documentElement.dataset.balls, canvases: document.querySelectorAll('canvas').length, hit: getComputedStyle(document.querySelector('canvas')).pointerEvents, hidden: document.querySelector('canvas').getAttribute('aria-hidden'), px: document.querySelector('canvas').width * document.querySelector('canvas').height, draws: window.draws }));
  assert.deepEqual([g.mode, g.canvases, g.hit, g.hidden], ['3d', 1, 'none', 'true']); assert.ok(g.px <= 3e6 && g.draws > 0);
  const n = await p.evaluate(() => window.frames3d); await p.waitForTimeout(3000); assert.equal(await p.evaluate(() => window.frames3d), n);
});

for (const [width, height] of [[320, 568], [390, 844], [768, 1024], [1440, 900]]) test(`layout at ${width}`, async (t) => {
  const s = await site(t), c = await phone(t, s, { viewport: { width, height } }), p = await open(c, s.url);
  await p.waitForSelector('.orb'); await p.click('#showNames');
  for (const big of [false, true]) {
    if (big) await p.addStyleTag({ content: 'html{font-size:32px}' }).catch(() => {}), await p.evaluate(() => { document.documentElement.style.fontSize = '32px'; });
    const r = await p.evaluate(() => { const o = [...document.querySelectorAll('.orb')].map((b) => { const r = b.getBoundingClientRect(), n = b.querySelector('.orb-name span').getBoundingClientRect(); return [r.width, r.height, n.left >= r.left - 1 && n.right <= r.right + 1 && n.bottom <= r.bottom + 1]; }); return { wide: document.documentElement.scrollWidth, o }; });
    assert.deepEqual(await p.$$eval('.tab', (l) => l.filter((b) => { const r = b.getBoundingClientRect(), n = b.querySelector('span').getBoundingClientRect(); return r.width < 44 || r.height < 44 || n.left < r.left || n.right > r.right; }).map((b) => b.dataset.tab)), []);
    assert.ok(r.wide <= width, `sideways scrolling: ${r.wide}`); assert.ok(r.o.every(([w, h, inside]) => w >= 44 && h >= 44 && inside), JSON.stringify(r.o));
  }
});

test('names: hover, focus, Escape; touch press, scroll cancels', async (t) => {
  const s = await site(t), c = await phone(t, s, { hasTouch: false, isMobile: false, viewport: { width: 1000, height: 800 } }), p = await open(c, s.url);
  await p.waitForSelector('[data-id="r4n.cry"]');
  const shown = () => p.$eval('[data-id="r4n.cry"] .orb-name', (e) => +getComputedStyle(e).opacity), b = p.locator('[data-id="r4n.cry"]');
  assert.equal(await shown(), 0);
  await b.hover(); await p.waitForTimeout(200); assert.equal(await shown(), 1);
  await b.focus(); await p.keyboard.press('Escape'); await p.waitForTimeout(200); assert.equal(await shown(), 0);
  await p.mouse.move(2, 2); await p.keyboard.press('Tab'); await p.keyboard.press('Shift+Tab'); await p.waitForTimeout(200); assert.equal(await shown(), 1);
  assert.match(await p.locator('#about-r4n\\.cry').textContent(), /latest 1\.6\.0/);
  await p.keyboard.press('Enter'); assert.equal(await p.evaluate(() => location.hash), '#/product/r4n.cry');
});

test('routes: old links, broken escapes, origin tab, scroll and focus on Back', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url + '#/prompts');
  const where = () => p.evaluate(() => [location.hash, document.querySelector('.tab[aria-current]').dataset.tab]);
  await p.waitForFunction(() => localStorage.getItem('r4n.catalog.v1'));
  assert.deepEqual(await where(), ['#/prompts', 'prompts']);
  for (const [h, want] of [['#/product/r4n.cry', ['#/product/r4n.cry', 'updates']], ['#/product/%E0%A4%A', ['#/updates', 'updates']], ['#/tool/%', ['#/library', 'library']], ['#/tool/r4n.cry', ['#/library', 'library']], ['#/prompt/%E0%A4%A', ['#/prompts', 'prompts']], ['#/nonsense', ['#/nonsense', 'prompts']], ['#/tool/tool.arai', ['#/tool/tool.arai', 'library']]]) {
    await p.evaluate((h) => { location.hash = h; }, h); await p.waitForTimeout(60); assert.deepEqual(await where(), want, h);
  }
  await p.click('[data-tab=library]'); await p.evaluate(() => scrollTo(0, 700)); await p.waitForTimeout(100);
  const y = await p.evaluate(() => { document.querySelector('[data-id="r4n.ringo"]').click(); return 700; });
  assert.deepEqual(await where(), ['#/product/r4n.ringo', 'library']); assert.equal(await p.evaluate(() => scrollY), 0);
  await p.click('[aria-label=Back]'); await p.waitForTimeout(100);
  assert.deepEqual(await p.evaluate(() => [location.hash, scrollY, document.activeElement.dataset.id]), ['#/library', y, 'r4n.ringo']);
});

test('applications in the bottom menu: they open here, keep running, and say when they cannot', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url + '#/library'); await p.waitForSelector('.orb');
  assert.deepEqual(await p.$$eval('.tab span', (l) => l.map((e) => e.textContent)), ['Library', 'Prompts', 'Gallery', 'Sample', 'Updates']);
  assert.ok(!s.asked.some((u) => /^\/(audio-gallery|SAMPLE)/.test(u)), 'nothing is loaded before its tab is pressed');
  const here = () => p.evaluate(() => { const f = [...document.querySelectorAll('#apps iframe')].filter((f) => f.getClientRects().length); return { hash: location.hash, tab: document.querySelector('.tab[aria-current]').dataset.tab, frames: f.map((f) => [f.title, new URL(f.src).pathname]), header: document.querySelector('.top').getClientRects().length }; });
  await p.click('[data-tab=gallery]'); await p.waitForSelector('#apps iframe.ready');
  assert.deepEqual(await here(), { hash: '#/gallery', tab: 'gallery', frames: [['Audio Gallery', '/audio-gallery/']], header: 0 });
  const box = await p.evaluate(() => { const f = document.querySelector('#apps iframe').getBoundingClientRect(), n = document.querySelector('.tabs').getBoundingClientRect(); return [f.top, f.left, f.width, Math.round(f.bottom - n.top)]; });
  assert.deepEqual(box, [0, 0, 390, 0], 'the whole screen above the menu');
  await p.evaluate(() => { document.querySelector('#apps iframe').contentWindow.mark = 'still running'; });
  await p.click('[data-tab=sample]'); await p.waitForSelector('#apps iframe.ready[title=SAMPLE]');
  assert.deepEqual((await here()).frames, [['SAMPLE', '/SAMPLE/']]);
  await p.click('[data-tab=library]'); assert.deepEqual((await here()).frames, []); assert.equal((await here()).header, 1);
  await p.goBack(); assert.equal((await here()).tab, 'sample'); await p.goBack(); assert.equal((await here()).tab, 'gallery');
  assert.equal(await p.evaluate(() => document.querySelector('#apps iframe[title="Audio Gallery"]').contentWindow.mark), 'still running');
  assert.equal(s.asked.filter((u) => u === '/audio-gallery/').length, 1);
  // its page in the Library leads to the tab
  await p.click('[data-tab=library]'); await p.click('[data-id="tool.sample"]'); await p.click('#view-tool .open .btn'); assert.equal((await here()).hash, '#/sample');
  // a fresh start on the tab without a connection
  const q = await open(c, s.url + '#/library'); await q.waitForSelector('.orb'); await c.setOffline(true); await q.click('[data-tab=gallery]');
  await q.waitForSelector('#apps .no-app:not([hidden])'); assert.match(await q.textContent('#apps .no-app'), /Audio Gallery could not be opened/);
  await c.setOffline(false); await q.click('#apps .no-app button'); await q.waitForSelector('#apps iframe.ready'); assert.ok(await q.locator('#apps .no-app').isHidden());
});

test('applications: pages, links, nothing about installing', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url + '#/library');
  await p.waitForSelector('.orb');
  for (const [id, url] of [['tool.audio-gallery', 'https://r4n-wav.github.io/audio-gallery/'], ['tool.sample', 'https://r4n-wav.github.io/SAMPLE/'], ['tool.arai', null]]) {
    await p.click(`[data-id="${id}"]`); await p.waitForSelector('#view-tool .shot img');
    const v = p.locator('#view-tool'), a = v.locator('.open a');
    assert.equal(await a.count(), url ? 1 : 0);
    if (url) assert.deepEqual([await a.getAttribute('href'), await a.getAttribute('rel'), await a.getAttribute('target')], [url, 'noopener noreferrer', '_blank']);
    else assert.ok(await v.getByRole('button', { name: 'Link unavailable' }).isDisabled());
    assert.doesNotMatch(await v.textContent(), /\b(install|repair|latest|update)\b/i);
    await v.locator('.shot').first().click(); assert.ok(await p.locator('#viewer').isVisible());
    assert.ok(await p.$eval('#viewerImage', (i) => i.decode().then(() => i.naturalWidth > 300))); await p.keyboard.press('Escape');
    if (!url) {                                       // an address of one's own: checked, kept here only
      await v.locator('summary').click();
      for (const bad of ['http://a.example/', 'https://a.example/?token=1', 'https://a@b.example/', 'javascript:alert(1)']) { await p.fill('#ownLink', bad); await v.getByRole('button', { name: 'Save' }).click(); assert.match(await p.textContent('#ownLinkWhy'), /Not saved/); }
      await p.fill('#ownLink', 'https://arai.example.com/'); await v.getByRole('button', { name: 'Save' }).click(); assert.equal(await a.getAttribute('href'), 'https://arai.example.com/');
    }
    await p.click('[aria-label=Back]'); await p.waitForSelector(`[data-id="${id}"]`);
  }
  assert.ok(!s.asked.some((u) => /audio-gallery\/$|SAMPLE|arai\.example/.test(u) && !u.startsWith(P)));
});

test('checking: moves only while it runs; a newer version glints once; failures keep the last catalog', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url);
  await p.waitForFunction(() => document.querySelectorAll('.orb').length === 15); await settled(p);
  const frames = () => p.evaluate(() => window.frames3d);
  s.delay = 900; s.feed = feed(6, '1.7.0'); let n = await frames();
  await p.click('[aria-label="Check for updates"]'); await p.waitForTimeout(600);
  assert.match(await p.textContent('#libStatus'), /^Checking/); assert.ok(await frames() > n + 3);
  await p.waitForFunction(() => /^Checked .* 1 newer version published/.test(document.getElementById('libStatus').textContent));
  await p.evaluate(() => document.querySelector('[data-id="r4n.cry"]').scrollIntoView()); await settled(p);
  assert.equal(JSON.parse(await stored(p, 'r4n.view.v1')).seen['r4n.cry'], '1.7.0');
  s.delay = 0;
  for (const [change, text] of [[() => { s.status = 429; }, /HTTP 429/], [() => { s.status = 200; s.feed = { ...feed(7), schema: 9 }; }, /not readable/], [() => { s.feed = feed(4, '9.0.0'); }, /older than the one on this phone/]]) {
    change(); await p.click('[aria-label="Check for updates"]'); await p.waitForFunction((r) => new RegExp(r).test(document.getElementById('libStatus').textContent), text.source);
    assert.equal(JSON.parse(await stored(p, 'r4n.catalog.v1')).feed.sequence, 6);
  }
  await settled(p);
});

test('reduced motion: words instead of movement', async (t) => {
  const s = await site(t), c = await phone(t, s, { reducedMotion: 'reduce' }), p = await open(c, s.url);
  await p.waitForFunction(() => document.querySelectorAll('.orb').length === 15); await settled(p);
  // starting the check may redraw once, late on a slow machine; then a whole second without a frame while it still runs
  s.delay = 8000; await p.click('[aria-label="Check for updates"]'); await p.waitForFunction(() => /^Checking/.test(document.getElementById('libStatus').textContent));
  await settled(p); assert.match(await p.textContent('#libStatus'), /^Checking/);
});

test('no 3D: still pictures and working buttons; a lost view comes back, three losses wait for the producer', async (t) => {
  const s = await site(t);
  const a = await open(await phone(t, s, { gl: 'none' }), s.url); await a.waitForSelector('.orb .disc img');
  assert.ok(await a.$eval('.orb .disc img', (i) => i.decode().then(() => i.getBoundingClientRect().width > 80)));
  await a.click('[data-id="r4n.cry"]'); assert.ok(await a.locator('#view-product .disc').isVisible());
  const p = await open(await phone(t, s), s.url); await p.waitForFunction(() => document.querySelectorAll('.orb').length === 15); await settled(p);
  for (let k = 1; k <= 3; k++) {
    await p.evaluate(() => { window.x = window.gl.getExtension('WEBGL_lose_context'); window.x.loseContext(); });
    await p.waitForFunction(() => document.documentElement.dataset.balls === 'still'); assert.ok(await p.locator('.orb .disc').first().isVisible());
    await p.waitForTimeout(50); await p.evaluate(() => window.x.restoreContext());
    if (k < 3) { await p.waitForFunction(() => document.documentElement.dataset.balls === '3d'); await settled(p); }
  }
  await p.waitForTimeout(200); assert.equal(await p.evaluate(() => document.documentElement.dataset.balls), 'still');
  await p.click('#retry3d'); await p.waitForFunction(() => document.documentElement.dataset.balls === '3d'); await settled(p);
});

test('fifty visits to a page and back leave nothing behind', async (t) => {
  const s = await site(t), c = await phone(t, s);
  await c.addInitScript(() => { window.live = 0; for (const [n, d] of [['createTexture', 1], ['deleteTexture', -1]]) { const f = WebGL2RenderingContext.prototype[n]; WebGL2RenderingContext.prototype[n] = function (...a) { window.live += d; return f.apply(this, a); }; } });
  const p = await open(c, s.url); await p.waitForFunction(() => document.querySelectorAll('.orb').length === 15); await settled(p);
  const cdp = await c.newCDPSession(p), at = [];
  for (let k = 1; k <= 50; k++) {
    await p.evaluate((i) => document.querySelectorAll('.orb')[i].click(), k % 15); await p.waitForTimeout(30);
    await p.evaluate(() => document.querySelector('[aria-label=Back]').click()); await p.waitForFunction(() => location.hash === '#/library');
    if (k === 20 || k === 50) { await settled(p); await cdp.send('HeapProfiler.collectGarbage'); const m = await cdp.send('Runtime.getHeapUsage'), d = await cdp.send('Memory.getDOMCounters'); at.push([m.usedSize, d.nodes, await p.evaluate(() => window.live)]); }
  }
  console.log('heap, nodes, textures after 20 and 50:', JSON.stringify(at));
  assert.ok(at[1][0] < at[0][0] * 1.15 + 3e5 && at[1][1] <= at[0][1] * 1.1 && at[1][2] <= 30);
  await p.click('[data-tab=prompts]'); assert.equal(await p.evaluate(() => window.live), 0);
});

test('150 entries: one canvas within its limits, only what is near is drawn, still at the end', async (t) => {
  const s = await site(t), c = await phone(t, s); const one = s.feed.products[0];
  for (let i = 0; s.feed.products.length < 147; i++) s.feed.products.push({ ...one, productId: `r4n.stress${i}`, displayName: `Stress ${i}` });
  await c.addInitScript(() => { window.live = 0; for (const [n, d] of [['createTexture', 1], ['deleteTexture', -1]]) { const f = WebGL2RenderingContext.prototype[n]; WebGL2RenderingContext.prototype[n] = function (...a) { window.live += d; return f.apply(this, a); }; } });
  const p = await open(c, s.url); await p.waitForFunction(() => document.querySelectorAll('.orb').length === 150); await settled(p);
  const most = [];
  for (let k = 0; k < 12; k++) { await p.evaluate((k) => scrollTo(0, k / 11 * document.documentElement.scrollHeight), k); await settled(p, 300); most.push(await p.evaluate(() => { const c = document.querySelector('canvas'); const d = window.draws; return { px: c.width * c.height, live: window.live, d }; })); }
  assert.equal(await p.locator('canvas').count(), 1); assert.ok(most.every((m) => m.px <= 3e6 && m.live <= 36), JSON.stringify(most));   // 36 pictures of 256 px are 12 MiB
  const n = await p.evaluate(() => [window.frames3d, window.draws]), last = await p.evaluate(() => { const b = [...document.querySelectorAll('.orb')].pop().getBoundingClientRect(); return b.top < innerHeight; }); assert.ok(last);
  await p.waitForTimeout(1500); assert.deepEqual(await p.evaluate(() => [window.frames3d, window.draws]), n);
  t.diagnostic(`frames ${n[0]}, sphere and shadow draws ${n[1]}, pixels at most ${Math.max(...most.map((m) => m.px))}, pictures at most ${Math.max(...most.map((m) => m.live))}`);
});

test('prompts: exact text, two tabs, a full store, damaged data', async (t) => {
  const s = await site(t), c = await phone(t, s), body = 'ஒன்று\r\n\r\n  two 🎹  \r\nthree\n';
  await seed(c, [prompt(1, 'தமிழ்', body, true), prompt(2, 'B', 'b')]);
  const p = await open(c, s.url + `#/prompt/${guid(1)}`), before = await stored(p);
  await p.click('.icon-btn.text'); assert.equal(await stored(p), before);                      // opened and closed: not a byte differs
  await p.evaluate((h) => { location.hash = h; }, `#/prompt/${guid(1)}`);
  await p.evaluate(() => { const b = document.getElementById('edBody'); b.value = b.value.replace('two', 'zwei'); b.dispatchEvent(new Event('input')); });
  const q = await open(c, s.url + `#/prompt/${guid(2)}`);                                       // another tab saves in between
  await q.fill('#edBody', 'b from tab two'); await q.click('.icon-btn.text');
  await p.click('.icon-btn.text');
  let db = JSON.parse(await stored(p)).prompts; assert.deepEqual(db.map((x) => x.body), [body.replace('two', 'zwei'), 'b from tab two']);
  // full: the page stays, the text stays, and it says so
  await p.evaluate((h) => { location.hash = h; }, `#/prompt/${guid(1)}`); await p.waitForTimeout(50);
  await p.evaluate(() => { Storage.prototype.setItem = () => { throw new DOMException('full', 'QuotaExceededError'); }; });
  await p.fill('#edBody', 'unsaved'); await p.click('[data-tab=library]');
  assert.deepEqual([await p.evaluate(() => location.hash), await p.inputValue('#edBody')], [`#/prompt/${guid(1)}`, 'unsaved']); assert.match(await p.textContent('#toastText'), /Not saved/);
  await p.evaluate(() => history.back()); await p.waitForTimeout(100); assert.equal(await p.inputValue('#edBody'), 'unsaved'); assert.ok(await p.locator('#view-editor').isVisible());
  // damaged: shown, never written over; the copy is exact
  const d = await phone(t, s); await seed(d, '{"schema":1,"prompts":[{"id'); const r = await open(d, s.url + '#/prompts');
  assert.ok(await r.locator('#promptBlocked').isVisible()); assert.ok(await r.locator('#newPrompt').isHidden());
  await r.evaluate(() => { location.hash = '#/prompt/new'; }); await r.fill('#edBody', 'x'); await r.waitForTimeout(500); assert.equal(await stored(r), '{"schema":1,"prompts":[{"id');
});

test('prompts: export and import twice, pin, delete, undo', async (t) => {
  const s = await site(t), c = await phone(t, s, { isMobile: false }); await c.addInitScript(() => { delete Navigator.prototype.canShare; });
  await seed(c, [prompt(1, 'A', 'a\r\n🥁'), prompt(2, 'B', 'b')]); const p = await open(c, s.url + '#/prompts');
  await p.click('[aria-label="Import and export"]'); const [dl] = await Promise.all([p.waitForEvent('download'), p.click('[data-act=export]')]), f = await dl.path(), out = JSON.parse(fs.readFileSync(f));
  assert.deepEqual([out.format, out.version, out.prompts.map((x) => x.body)], ['r4n-prompts', 1, ['b', 'a\r\n🥁']]);
  const before = await stored(p); const file = path.join(tmp, 'in.json');
  fs.copyFileSync(f, file); await p.setInputFiles('#importFile', file); await p.waitForFunction(() => /2 already here/.test(document.getElementById('toastText').textContent)); assert.equal(await stored(p), before);
  out.prompts[0].body = 'other'; fs.writeFileSync(file, JSON.stringify(out));
  for (const text of [/1 kept as copies/, /2 already here/]) { await p.setInputFiles('#importFile', file); await p.waitForFunction((r) => new RegExp(r).test(document.getElementById('toastText').textContent), text.source); }
  assert.equal(JSON.parse(await stored(p)).prompts.length, 3);
  await p.click('.row >> nth=0'); await p.click('#edPin'); await p.click('#edDelete'); await p.click('#toastAction');
  assert.equal(JSON.parse(await stored(p)).prompts.filter((x) => !x.deletedUtc).length, 3); assert.equal(await p.locator('.pin').count(), 1);
});

test('upgrade of the installed 1.2.1 page: scoped, offline, draft, prompts, neighbours', async (t) => {
  const s = await site(t, OLD), c = await phone(t, s, { sw: 'allow' }), first = await open(c, s.url + '#/prompts'); let p = first, q;
  await p.evaluate(() => navigator.serviceWorker.ready); await p.reload();
  await p.evaluate(async () => { const n = await caches.open('audio-gallery-v3'); await n.put('/audio-gallery/x', new Response('theirs')); await caches.open('r4n-something-else'); });
  await p.click('#newPrompt'); await p.fill('#edTitle', 'Kept'); await p.fill('#edBody', 'draft 🎹\n\n'); await p.waitForTimeout(450);
  const hash = await p.evaluate(() => location.hash), id = hash.split('/')[2];
  await p.evaluate(() => { localStorage.setItem('r4n.mine.v1', '{"r4n.cry":"1.5.0"}'); });
  s.dir = NEW;                                                             // published
  const fresh = p.waitForSelector('#fresh:not([hidden])', { timeout: 15000 }); await p.reload(); await fresh;
  assert.equal(await p.inputValue('#edBody'), 'draft 🎹\n\n');
  q = await open(c, s.url + '#/library'); await q.waitForSelector('.orb');
  await p.fill('#edBody', 'draft 🎹\n\nmore'); [p, q] = await handOver(t, c, p, [p, q], [s.url + hash, s.url + '#/library']); await p.waitForFunction(() => document.getElementById('edBody').value);
  assert.equal(await p.evaluate(() => location.hash), hash); assert.equal(await p.inputValue('#edBody'), 'draft 🎹\n\nmore');
  const names = await p.evaluate(() => caches.keys()); assert.deepEqual(names.filter((n) => !/^r4n-(shell-[0-9a-f]{12}|art-v2)$/.test(n)).sort(), ['audio-gallery-v3', 'r4n-something-else']); assert.equal(names.filter((n) => n.startsWith('r4n-shell-')).length, 1);
  assert.equal(await p.evaluate(async () => (await (await caches.open('audio-gallery-v3')).match('/audio-gallery/x')).text()), 'theirs');
  await p.evaluate(async () => { (await navigator.serviceWorker.ready).active.postMessage('keep-pictures'); }); const later = JSON.parse(fs.readFileSync(path.join(NEW, 'sw.js'), 'utf8').match(/LATER = (\[.*?\]);/)[1]); assert.ok(later.length > 15);
  const kept = (l) => p.evaluate(async (l) => { const k = (await (await caches.open('r4n-art-v2')).keys()).map((r) => r.url); return l.filter((f) => !k.some((u) => u.endsWith('/' + f))).length; }, l);
  for (let k = 0; await kept(later); k++) { assert.ok(k < 80, `${await kept(later)} pictures are not kept`); await p.waitForTimeout(250); }
  await c.setOffline(true); await p.close(); await q.close();              // the phone is restarted without a connection
  let o = await open(c, s.url); await o.waitForFunction(() => document.querySelectorAll('.orb').length === 15); await settled(o);
  await o.click('[data-id="tool.sample"]'); await o.locator('#view-tool .shot img').first().scrollIntoViewIfNeeded(); await o.waitForFunction(() => { const i = document.querySelector('#view-tool .shot img'); return i.complete && i.naturalWidth > 0; }, null, { timeout: 10000 });
  await o.evaluate(() => { location.hash = '#/product/r4n.cry'; }); await o.waitForSelector('#view-product:not([hidden])'); assert.match(await o.textContent('#view-product'), /Update to 1\.6\.0/);
  await o.evaluate((h) => { location.hash = h; }, `#/prompt/${id}`); assert.equal(await o.inputValue('#edBody'), 'draft 🎹\n\nmore');
  // the next version, with two tabs: one asks, both save and follow, the store is replaced
  await c.setOffline(false); s.dir = NEWER; let w = await open(c, s.url + '#/library'); await w.waitForSelector('#fresh:not([hidden])', { timeout: 15000 });
  await o.fill('#edBody', 'typed in the other tab'); [w, o] = await handOver(t, c, w, [w, o], [s.url + '#/library', s.url + `#/prompt/${id}`]);
  await o.waitForFunction(() => document.getElementById('edBody').value === 'typed in the other tab');
  assert.deepEqual((await o.evaluate(() => caches.keys())).filter((n) => n.startsWith('r4n-shell-')), ['r4n-shell-' + 'f'.repeat(12)]);
  await w.goto(s.origin + '/audio-gallery/'); assert.match(await w.textContent('body'), /another app/);
});
});
