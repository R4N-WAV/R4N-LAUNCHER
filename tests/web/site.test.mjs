// The built phone site in Chromium, at its real path below another origin's root.
//   node --test tests/web/site.test.mjs     (needs playwright, and python with pillow and numpy for the build)
// The films are H.264, which Playwright's Chromium cannot decode (the pages then show their stills, tested here too). With
// Google Chrome installed the films themselves are tested; CI sets NEED_CHROME so that they cannot be left out there.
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
const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.webmanifest': 'application/manifest+json', '.png': 'image/png', '.jpg': 'image/jpeg', '.ico': 'image/x-icon', '.mp4': 'video/mp4', '.woff2': 'font/woff2' };
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'site-')), NEW = path.join(tmp, 'new'), NEWER = path.join(tmp, 'newer');
let browser, chrome = null;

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
  try { chrome = await chromium.launch({ channel: 'chrome' }); } catch (e) { if (process.env.NEED_CHROME) throw e; }
});
after(async () => { await browser.close(); if (chrome) await chrome.close(); fs.rmSync(tmp, { recursive: true }); });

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
async function phone(t, s, { sw = 'block', on = browser, ...o } = {}) {
  const c = await on.newContext({ viewport: { width: 393, height: 852 }, deviceScaleFactor: 3, hasTouch: true, isMobile: true, serviceWorkers: sw, ...o });
  t.after(() => c.close());
  c.errors = []; c.on('weberror', (e) => c.errors.push(e.error().message));
  t.after(() => assert.deepEqual(c.errors, []));
  return c;
}
async function open(c, url) { const p = await c.newPage(); await p.goto(url); return p; }
/** The Library is up, and the page in front has its sharp picture and no film any more. */
const settled = (p) => p.waitForFunction(() => { const s = document.querySelector('.slide:not([inert])'); return document.querySelectorAll('.slide').length >= 15 && s && s.querySelector('.still') && !document.querySelector('video'); }, null, { timeout: 15000 });
const front = (p) => p.evaluate(() => { const l = document.getElementById('stage').getBoundingClientRect().left; return [...document.querySelectorAll('.slide')].filter((s) => Math.abs(s.getBoundingClientRect().left - l) < 2).map((s) => s.dataset.id); });
const choose = async (p, id) => { await p.click(`.name[data-id="${id}"]`); await p.waitForFunction((id) => document.querySelector('.slide:not([inert])').dataset.id === id, id); };
/** A finger that goes across the picture, as the browser gets it from the screen. */
const swipe = async (p, cdp, from = 340, to = 60) => {
  const touch = (type, x) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: type === 'touchEnd' ? [] : [{ x, y: 300 }] });
  await touch('touchStart', from); const n = 14; for (let k = 1; k <= n; k++) { await touch('touchMove', from + (to - from) * k / n); await p.waitForTimeout(8); } await touch('touchEnd');
};
const details = async (p, id) => { await choose(p, id); await p.click('.slide:not([inert]) .details'); };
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
test('Library: a page per plug-in and application, in the desktop order; nothing runs while nothing moves', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url); await settled(p);
  assert.deepEqual(await p.$$eval('.slide', (l) => l.map((x) => x.dataset.id.replace(/^(r4n|tool)\./, ''))), ['anbu', 'mq5', 'neethi', 'isai', 'thudi', 'x', 'cry', 'ih1', 'kural', 'ninaivu', 'ringo', 'arai', 'atelier', 'audio-gallery', 'sample']);
  assert.equal(await p.evaluate(() => location.hash), '#/library');
  assert.deepEqual(await p.evaluate(() => [document.querySelectorAll('canvas').length, document.querySelectorAll('.slide:not([inert])').length, document.querySelectorAll('.name[aria-current]').length]), [0, 1, 1]);
  const cdp = await c.newCDPSession(p); await cdp.send('Performance.enable'); await p.waitForTimeout(1500);
  const work = async () => Object.fromEntries((await cdp.send('Performance.getMetrics')).metrics.map((m) => [m.name, m.value]));
  const a = await work(); await p.waitForTimeout(3000); const b = await work();
  assert.ok(b.ScriptDuration - a.ScriptDuration < .005 && b.LayoutCount === a.LayoutCount, `script ${b.ScriptDuration - a.ScriptDuration} s, layouts ${b.LayoutCount - a.LayoutCount}`);
});

for (const [width, height] of [[320, 568], [393, 852], [430, 932], [852, 393], [768, 1024], [1440, 900]]) test(`layout at ${width} x ${height}`, async (t) => {
  const s = await site(t), c = await phone(t, s, { viewport: { width, height } }), p = await open(c, s.url); await settled(p);
  for (const big of [false, true]) {
    if (big) await p.evaluate(() => { document.documentElement.style.fontSize = '32px'; });
    for (const id of ['r4n.mq5', 'tool.audio-gallery', 'tool.arai']) {
      await p.evaluate((id) => document.querySelector(`.name[data-id="${id}"]`).click(), id); await p.waitForFunction((id) => document.querySelector('.slide:not([inert])').dataset.id === id, id);
      const r = await p.evaluate(() => {
        const v = document.querySelector('.slide:not([inert])'), box = (e) => e.getBoundingClientRect(), st = box(v), w = box(v.querySelector('.words')), n = box(document.getElementById('names'));
        return { wide: document.documentElement.scrollWidth, tall: document.documentElement.scrollHeight, words: [w.left >= st.left - 1, w.right <= st.right + 1, w.bottom <= n.top + 1, w.top >= 0], reach: v.querySelector('.words').scrollHeight,
          small: [...v.querySelectorAll('.acts .btn'), ...document.querySelectorAll('.name, .tab, .icon-btn')].filter((b) => box(b).width < 44 || box(b).height < 44).map((b) => b.className), over: [...v.querySelectorAll('.acts .btn, h2')].filter((b) => box(b).left < st.left || box(b).right > st.right + 1).map((b) => b.textContent) };
      });
      assert.ok(r.wide <= width && r.tall <= height + 1, `the page scrolls: ${JSON.stringify(r)}`); assert.deepEqual([r.words, r.small, r.over], [[true, true, true, true], [], []], `${id} ${big}`);
    }
  }
  assert.deepEqual(await p.$$eval('.tab', (l) => l.filter((b) => { const r = b.getBoundingClientRect(), n = b.querySelector('span').getBoundingClientRect(); return n.left < r.left || n.right > r.right; }).map((b) => b.dataset.tab)), []);
});

test('swiping, the arrow keys and the names all lead to a page; it is remembered', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url); await settled(p);
  const cdp = await c.newCDPSession(p);
  await swipe(p, cdp);
  await p.waitForFunction(() => document.querySelector('.slide:not([inert])').dataset.id === 'r4n.mq5'); await p.waitForTimeout(500); assert.deepEqual(await front(p), ['r4n.mq5']);
  await p.focus('#stage'); await p.keyboard.press('ArrowRight'); await p.waitForFunction(() => document.querySelector('.slide:not([inert])').dataset.id === 'r4n.neethi');
  await choose(p, 'tool.sample'); assert.deepEqual(await front(p), ['tool.sample']); await settled(p); await p.waitForTimeout(700);
  assert.ok(await p.evaluate(() => { const n = document.querySelector('.name[aria-current]').getBoundingClientRect(); return n.left >= 0 && n.right <= innerWidth; }));
  await p.reload(); await settled(p); assert.deepEqual(await front(p), ['tool.sample']);
  await p.setViewportSize({ width: 852, height: 393 }); await p.waitForTimeout(200); assert.deepEqual(await front(p), ['tool.sample']);
});

test('everything as a list: sections, search, and back to the page that was opened', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url); await settled(p);
  await p.click('[aria-label="Search and list"]'); await p.waitForSelector('.pick');
  assert.deepEqual(await p.$$eval('#allList section', (l) => l.map((x) => [x.querySelector('h2').textContent, x.querySelectorAll('.pick').length])), [['Mixing', 3], ['Instrument', 3], ['Effect', 5], ['Tools & Applications', 4]]);
  await p.fill('#findPlugin', 'zzz'); assert.ok(await p.locator('#noOrbs').isVisible()); await p.click('#clearFind');
  await p.fill('#findPlugin', 'kural'); assert.equal(await p.locator('.pick').count(), 1); await p.click('.pick'); assert.equal(await p.evaluate(() => location.hash), '#/product/r4n.kural');
  await p.click('[aria-label=Back]'); assert.equal(await p.evaluate(() => location.hash), '#/all'); assert.equal(await p.evaluate(() => document.activeElement.dataset.id), 'r4n.kural');
  await p.click('[aria-label=Back]'); await settled(p); assert.deepEqual(await front(p), ['r4n.kural']);
});

test('routes: old links, broken escapes, origin tab, scroll and focus on Back', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url + '#/prompts');
  const where = () => p.evaluate(() => [location.hash, document.querySelector('.tab[aria-current]').dataset.tab]);
  await p.waitForFunction(() => localStorage.getItem('r4n.catalog.v1'));
  assert.deepEqual(await where(), ['#/prompts', 'prompts']);
  for (const [h, want] of [['#/product/r4n.cry', ['#/product/r4n.cry', 'updates']], ['#/product/%E0%A4%A', ['#/updates', 'updates']], ['#/tool/%', ['#/library', 'library']], ['#/tool/r4n.cry', ['#/library', 'library']], ['#/prompt/%E0%A4%A', ['#/prompts', 'prompts']], ['#/nonsense', ['#/nonsense', 'prompts']], ['#/tool/tool.arai', ['#/tool/tool.arai', 'library']]]) {
    await p.evaluate((h) => { location.hash = h; }, h); await p.waitForTimeout(60); assert.deepEqual(await where(), want, h);
  }
  await p.click('[data-tab=library]'); await details(p, 'r4n.ringo');
  assert.deepEqual(await where(), ['#/product/r4n.ringo', 'library']); assert.equal(await p.evaluate(() => scrollY), 0);
  await p.click('[aria-label=Back]'); await p.waitForTimeout(100);
  assert.deepEqual(await p.evaluate(() => [location.hash, document.activeElement.textContent, document.activeElement.closest('.slide').dataset.id]), ['#/library', 'Details', 'r4n.ringo']); assert.deepEqual(await front(p), ['r4n.ringo']);
});

test('applications in the bottom menu: they open here, keep running, and say when they cannot', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url + '#/library'); await settled(p);
  assert.deepEqual(await p.$$eval('.tab span', (l) => l.map((e) => e.textContent)), ['Library', 'Prompts', 'Gallery', 'Sample', 'Updates']);
  assert.ok(!s.asked.some((u) => /^\/(audio-gallery|SAMPLE)/.test(u)), 'nothing is loaded before its tab is pressed');
  const here = () => p.evaluate(() => { const f = [...document.querySelectorAll('#apps iframe')].filter((f) => f.getClientRects().length); return { hash: location.hash, tab: document.querySelector('.tab[aria-current]').dataset.tab, frames: f.map((f) => [f.title, new URL(f.src).pathname]), header: document.querySelector('.top').getClientRects().length }; });
  await p.click('[data-tab=gallery]'); await p.waitForSelector('#apps iframe.ready');
  assert.deepEqual(await here(), { hash: '#/gallery', tab: 'gallery', frames: [['Audio Gallery', '/audio-gallery/']], header: 0 });
  const box = await p.evaluate(() => { const f = document.querySelector('#apps iframe').getBoundingClientRect(), n = document.querySelector('.tabs').getBoundingClientRect(); return [f.top, f.left, f.width, Math.round(f.bottom - n.top)]; });
  assert.deepEqual(box, [0, 0, 393, 0], 'the whole screen above the menu');
  await p.evaluate(() => { document.querySelector('#apps iframe').contentWindow.mark = 'still running'; });
  await p.click('[data-tab=sample]'); await p.waitForSelector('#apps iframe.ready[title=SAMPLE]');
  assert.deepEqual((await here()).frames, [['SAMPLE', '/SAMPLE/']]);
  await p.click('[data-tab=library]'); assert.deepEqual((await here()).frames, []); assert.equal((await here()).header, 1);
  await p.goBack(); assert.equal((await here()).tab, 'sample'); await p.goBack(); assert.equal((await here()).tab, 'gallery');
  assert.equal(await p.evaluate(() => document.querySelector('#apps iframe[title="Audio Gallery"]').contentWindow.mark), 'still running');
  assert.equal(s.asked.filter((u) => u === '/audio-gallery/').length, 1);
  // its page in the Library leads to the tab
  await p.click('[data-tab=library]'); await details(p, 'tool.sample'); await p.click('#view-tool .open .btn'); assert.equal((await here()).hash, '#/sample');
  // a fresh start on the tab without a connection
  const q = await open(c, s.url + '#/library'); await settled(q); await c.setOffline(true); await q.click('[data-tab=gallery]');
  await q.waitForSelector('#apps .no-app:not([hidden])'); assert.match(await q.textContent('#apps .no-app'), /Audio Gallery could not be opened/);
  await c.setOffline(false); await q.click('#apps .no-app button'); await q.waitForSelector('#apps iframe.ready'); assert.ok(await q.locator('#apps .no-app').isHidden());
});

test('applications: pages, links, nothing about installing', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url + '#/library');
  await settled(p);
  for (const [id, url] of [['tool.audio-gallery', 'https://r4n-wav.github.io/audio-gallery/'], ['tool.sample', 'https://r4n-wav.github.io/SAMPLE/'], ['tool.arai', null]]) {
    await details(p, id); await p.waitForSelector('#view-tool .shot img');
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
    await p.click('[aria-label=Back]'); await p.waitForFunction((id) => document.querySelector('.slide:not([inert])').dataset.id === id, id);
  }
  assert.ok(!s.asked.some((u) => /audio-gallery\/$|SAMPLE|arai\.example/.test(u) && !u.startsWith(P)));
});

test('checking: says what it found, marks an update, and failures keep the last catalog', async (t) => {
  const s = await site(t), c = await phone(t, s); await c.addInitScript(() => { if (location.protocol === 'http:') localStorage.setItem('r4n.mine.v1', '{"r4n.cry":"1.6.0"}'); });
  const p = await open(c, s.url); await settled(p); await choose(p, 'r4n.cry');
  const says = () => p.textContent('.slide:not([inert]) .state'); assert.equal(await says(), 'You have the latest, 1.6.0.');
  s.delay = 700; s.feed = feed(6, '1.7.0'); await p.click('[aria-label="Check for updates"]'); await p.waitForTimeout(200); assert.ok(await p.evaluate(() => document.body.classList.contains('checking')));
  await p.waitForFunction(() => /^Checked .* 1 update for you/.test(document.getElementById('toastText').textContent));
  assert.equal(await says(), 'You have 1.6.0. Version 1.7.0 is ready on your PC.'); assert.deepEqual(await p.$$eval('.name.new', (l) => l.map((x) => x.dataset.id)), ['r4n.cry']); assert.deepEqual(await front(p), ['r4n.cry']);
  assert.ok(!await p.evaluate(() => document.body.classList.contains('checking')));
  s.delay = 0;
  for (const [change, text] of [[() => { s.status = 429; }, /HTTP 429/], [() => { s.status = 200; s.feed = { ...feed(7), schema: 9 }; }, /not readable/], [() => { s.feed = feed(4, '9.0.0'); }, /older than the one on this phone/]]) {
    change(); await p.click('[aria-label="Check for updates"]'); await p.waitForFunction((r) => new RegExp(r).test(document.getElementById('toastText').textContent), text.source);
    assert.equal(JSON.parse(await stored(p, 'r4n.catalog.v1')).feed.sequence, 6);
  }
});

test('before the first check, and without a connection, the plug-ins that came with the page are there', async (t) => {
  const s = await site(t); s.status = 500; const c = await phone(t, s), p = await open(c, s.url); await settled(p);
  assert.match(await p.textContent('.slide:not([inert]) .state'), /after the first check/); await p.click('.slide:not([inert]) .details');
  assert.match(await p.textContent('#view-product'), /500-series strip.*after the first check for updates/);
  s.status = 200; await p.click('#view-product .btn'); await p.waitForFunction(() => /Latest/.test(document.getElementById('view-product').textContent));
});

test('reduced motion: no film, no gliding', async (t) => {
  const s = await site(t), c = await phone(t, s, { reducedMotion: 'reduce' }), p = await open(c, s.url); await settled(p);
  await choose(p, 'r4n.mq5'); await settled(p); assert.ok(!s.asked.some((u) => u.endsWith('.mp4'))); assert.equal(await p.evaluate(() => document.getAnimations().length), 0);
});

test('films: one at a time, from the first picture to the still, once per visit, again on a tap; Low Power Mode shows stills', async (t) => {
  if (!chrome) return void t.skip('needs Google Chrome for H.264');
  const s = await site(t), c = await phone(t, s, { on: chrome });
  await c.addInitScript(() => { window.log = []; window.most = 0; new MutationObserver(() => { window.most = Math.max(window.most, document.querySelectorAll('video').length); }).observe(document, { childList: true, subtree: true }); const f = HTMLMediaElement.prototype.play; HTMLMediaElement.prototype.play = function () { const id = this.closest('.slide').dataset.id; window.log.push(id); this.addEventListener('ended', () => window.log.push(`${id} ended ${this.videoWidth}`)); return f.call(this); }; });
  const p = await open(c, s.url); await settled(p); assert.deepEqual(await p.evaluate(() => window.log), ['r4n.anbu', 'r4n.anbu ended 708']);
  await choose(p, 'r4n.mq5'); await settled(p); await choose(p, 'r4n.anbu'); await settled(p); await p.waitForTimeout(400);
  assert.deepEqual(await p.evaluate(() => window.log.slice(2)), ['r4n.mq5', 'r4n.mq5 ended 708']);                       // seen: it does not start again
  await p.touchscreen.tap(200, 200); await p.waitForFunction(() => window.log.length === 6); await settled(p);
  // leaving in the middle: nothing keeps playing
  await choose(p, 'r4n.isai'); await p.waitForSelector('video.on'); await p.click('[data-tab=prompts]'); assert.equal(await p.locator('video').count(), 0); assert.equal(await p.evaluate(() => window.most), 1);
  const l = await phone(t, s, { on: chrome }); await l.addInitScript(() => { window.asks = 0; HTMLMediaElement.prototype.play = () => { window.asks++; return Promise.reject(new DOMException('no', 'NotAllowedError')); }; });
  const q = await open(l, s.url); await settled(q); await choose(q, 'r4n.mq5'); await settled(q); assert.equal(await q.evaluate(() => window.asks), 1);
});

test('speed: first picture, no shifting, no long tasks while swiping, instant the second time', async (t) => {
  // a phone four times slower than this machine, on an ordinary mobile connection
  const s = await site(t), c = await phone(t, s, { sw: 'allow', on: chrome || browser });
  await c.addInitScript(() => { window.v = { lcp: 0, cls: 0, long: [] }; new PerformanceObserver((l) => { for (const e of l.getEntries()) window.v.lcp = e.startTime; }).observe({ type: 'largest-contentful-paint', buffered: true });
    new PerformanceObserver((l) => { for (const e of l.getEntries()) window.v.cls += e.value; }).observe({ type: 'layout-shift', buffered: true }); new PerformanceObserver((l) => { for (const e of l.getEntries()) window.v.long.push(Math.round(e.duration)); }).observe({ type: 'longtask', buffered: true }); });
  const p = await c.newPage(), cdp = await c.newCDPSession(p); await cdp.send('Network.enable'); await cdp.send('Network.emulateNetworkConditions', { offline: false, latency: 60, downloadThroughput: 1.5e6, uploadThroughput: 5e5 }); await cdp.send('Emulation.setCPUThrottlingRate', { rate: 4 });
  await p.goto(s.url); await p.waitForFunction(() => { const i = document.querySelector('.slide:not([inert]) .start'); return i && i.complete && i.naturalWidth; }); const first = await p.evaluate(() => performance.now());
  await settled(p); const cold = await p.evaluate(() => window.v);
  assert.ok(first < 2500, `first picture after ${first} ms`); assert.ok(cold.cls < .01, `the page shifts by ${cold.cls}`);
  await p.waitForTimeout(1500); await p.evaluate(() => { window.v.long = []; });
  for (let k = 0; k < 14; k++) { await swipe(p, cdp); await p.waitForTimeout(700); }
  const moved = await p.evaluate(() => ({ long: window.v.long, cls: window.v.cls, at: document.querySelector('.slide:not([inert])').dataset.id }));
  assert.equal(moved.at, 'tool.sample'); assert.ok(moved.cls < .01); assert.ok(moved.long.reduce((a, b) => a + Math.max(0, b - 50), 0) < 100, `blocked while swiping: ${moved.long}`);
  await p.evaluate(() => navigator.serviceWorker.ready); await p.waitForFunction(() => navigator.serviceWorker.controller); await p.reload();
  await p.waitForFunction(() => { const i = document.querySelector('.slide:not([inert]) .start'); return i && i.complete && i.naturalWidth; }); const again = await p.evaluate(() => performance.now());
  console.log(`speed at a quarter of this machine: first picture ${Math.round(first)} ms, second start ${Math.round(again)} ms, long tasks while swiping ${JSON.stringify(moved.long)}, at start ${JSON.stringify(cold.long)}`);
  assert.ok(again < 900, `second start: ${again} ms`);
  // what a first visit costs before the page is complete
  const size = (u) => fs.statSync(path.join(NEW, u.slice(P.length) || 'index.html')).size, early = s.asked.slice(0, s.asked.findIndex((u) => /still/.test(u))).filter((u) => u.startsWith(P) && !/feed|meta|orbs/.test(u) && fs.existsSync(path.join(NEW, u.slice(P.length))));
  assert.ok(early.reduce((a, u) => a + size(u), 0) < 1.2e6, 'too much before the first page is complete');
});

test('fifty visits to a page and back leave nothing behind', async (t) => {
  const s = await site(t), c = await phone(t, s), p = await open(c, s.url); await settled(p);
  const cdp = await c.newCDPSession(p), at = [];
  for (let k = 1; k <= 50; k++) {
    await p.evaluate((i) => document.querySelectorAll('.name')[i].click(), k % 15); await p.waitForTimeout(40);
    await p.evaluate(() => document.querySelector('.slide:not([inert]) .details').click()); await p.waitForTimeout(20); await p.evaluate(() => document.querySelector('[aria-label=Back]').click()); await p.waitForFunction(() => location.hash === '#/library');
    if (k === 20 || k === 50) { await settled(p); await p.waitForTimeout(800); for (let g = 0; g < 3; g++) { await cdp.send('HeapProfiler.collectGarbage'); await p.waitForTimeout(200); }   // one round leaves what the last page let go of
      const m = await cdp.send('Runtime.getHeapUsage'), d = await cdp.send('Memory.getDOMCounters'); at.push([m.usedSize, d.nodes, await p.evaluate(() => document.querySelectorAll('.still').length)]); }
  }
  console.log('heap, nodes, large pictures after 20 and 50:', JSON.stringify(at));
  assert.ok(at[1][0] < at[0][0] * 1.15 + 3e5 && at[1][1] <= at[0][1] * 1.15 && at[1][2] <= 7, JSON.stringify(at));
});

test('150 entries: only the pictures near the one in front are loaded', async (t) => {
  const s = await site(t), c = await phone(t, s); const one = s.feed.products[0];
  for (let i = 0; s.feed.products.length < 147; i++) s.feed.products.push({ ...one, productId: `r4n.stress${i}`, displayName: `Stress ${i}` });
  const p = await open(c, s.url); await p.waitForFunction(() => document.querySelectorAll('.slide').length === 150); await settled(p); await p.waitForTimeout(800);
  assert.ok(await p.evaluate(() => [...document.querySelectorAll('.slide img')].filter((i) => i.src).length) <= 8);
  await choose(p, 'r4n.stress0'); assert.equal(await p.locator('.slide:not([inert]) h2').textContent(), 'Stress 0');                    // no picture of its own: the name on a dark ground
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
  q = await open(c, s.url + '#/library'); await settled(q);
  await p.fill('#edBody', 'draft 🎹\n\nmore'); [p, q] = await handOver(t, c, p, [p, q], [s.url + hash, s.url + '#/library']); await p.waitForFunction(() => document.getElementById('edBody').value);
  assert.equal(await p.evaluate(() => location.hash), hash); assert.equal(await p.inputValue('#edBody'), 'draft 🎹\n\nmore');
  const names = await p.evaluate(() => caches.keys()); assert.deepEqual(names.filter((n) => !/^r4n-(shell-[0-9a-f]{12}|art-v2)$/.test(n)).sort(), ['audio-gallery-v3', 'r4n-something-else']); assert.equal(names.filter((n) => n.startsWith('r4n-shell-')).length, 1);
  assert.equal(await p.evaluate(async () => (await (await caches.open('audio-gallery-v3')).match('/audio-gallery/x')).text()), 'theirs');
  await p.evaluate(async () => { (await navigator.serviceWorker.ready).active.postMessage('keep-pictures'); }); const later = JSON.parse(fs.readFileSync(path.join(NEW, 'sw.js'), 'utf8').match(/LATER = (\[.*?\]);/)[1]); assert.ok(later.length > 15);
  const kept = (l) => p.evaluate(async (l) => { const k = (await (await caches.open('r4n-art-v2')).keys()).map((r) => r.url); return l.filter((f) => !k.some((u) => u.endsWith('/' + f))).length; }, l);
  for (let k = 0; await kept(later); k++) { assert.ok(k < 80, `${await kept(later)} pictures are not kept`); await p.waitForTimeout(250); }
  await c.setOffline(true); await p.close(); await q.close();              // the phone is restarted without a connection
  let o = await open(c, s.url); await settled(o);
  await details(o, 'tool.sample'); await o.locator('#view-tool .shot img').first().scrollIntoViewIfNeeded(); await o.waitForFunction(() => { const i = document.querySelector('#view-tool .shot img'); return i.complete && i.naturalWidth > 0; }, null, { timeout: 10000 });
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
