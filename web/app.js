/* R4N Launcher for the phone: the prompt library and "Check for updates", nothing else.
 * Prompts live in this browser only (localStorage) and use the desktop launcher's export format
 * (r4n-prompts, version 1), so a file exported on either side imports on the other.
 * Updates read feed.json published next to this page by .github/workflows/web.yml, which first verifies
 * the signed catalog.json exactly as the desktop launcher does. Nothing is installed from here. */
'use strict';

const $ = (id) => document.getElementById(id);
const KEY = { prompts: 'r4n.prompts.v1', catalog: 'r4n.catalog.v1', mine: 'r4n.mine.v1', changes: 'r4n.changes.v1' };
const MAX_TITLE = 200, MAX_BODY = 1_000_000, PURGE_DAYS = 30;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// ---------------------------------------------------------------------------------------------- helpers

function el(tag, attrs = {}, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs)) {
    if (v == null || v === false) continue;
    if (k === 'class') e.className = v;
    else if (k.startsWith('on')) e.addEventListener(k.slice(2), v);
    else e.setAttribute(k, v === true ? '' : v);
  }
  for (const kid of kids.flat(Infinity)) if (kid != null && kid !== false) e.append(kid instanceof Node ? kid : String(kid));
  return e;
}
function load(key, fallback) { try { const v = localStorage.getItem(key); return v ? JSON.parse(v) : fallback; } catch { return fallback; } }
function store(key, value) {
  try { localStorage.setItem(key, JSON.stringify(value)); return true; }
  catch { toast('This phone is out of storage for the launcher: your last change was not saved.'); return false; }
}
function uuid() {
  if (crypto.randomUUID) return crypto.randomUUID();
  const b = crypto.getRandomValues(new Uint8Array(16)); b[6] = (b[6] & 15) | 64; b[8] = (b[8] & 63) | 128;
  const h = [...b].map((x) => x.toString(16).padStart(2, '0')).join('');
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}
const nowIso = () => new Date().toISOString();
function ago(iso) {
  const s = (Date.now() - Date.parse(iso)) / 1000;
  if (!isFinite(s)) return '';
  if (s < 45) return 'just now';
  if (s < 3600) return `${Math.round(s / 60)} min ago`;
  if (s < 86400) return `${Math.round(s / 3600)} h ago`;
  return dateText(iso);
}
function dateText(iso) {
  const d = new Date(iso);
  return isNaN(d) ? '' : d.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
}
function plural(n, one, many = one + 's') { return `${n} ${n === 1 ? one : many}`; }

let toastTimer;
function toast(text, action, onAction) {
  $('toastText').textContent = text;
  const b = $('toastAction');
  b.hidden = !action;
  b.textContent = action || '';
  b.onclick = () => { $('toast').hidden = true; onAction && onAction(); };
  $('toast').hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { $('toast').hidden = true; }, action ? 6000 : 2600);
}

async function copyText(text) {
  try { await navigator.clipboard.writeText(text); return true; }
  catch {
    const t = el('textarea', { readonly: true, style: 'position:fixed;top:-1000px;opacity:0' });
    t.value = text; document.body.append(t); t.select(); t.setSelectionRange(0, text.length);
    let ok = false; try { ok = document.execCommand('copy'); } catch { /* not supported */ }
    t.remove(); return ok;
  }
}

// ---------------------------------------------------------------------------------------------- semver

function parseVer(v) {
  const m = /^v?(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$/.exec(String(v || '').trim());
  return m ? { n: [+m[1], +m[2], +m[3]], pre: m[4] ? m[4].split('.') : [] } : null;
}
/** Semantic-version precedence (2.0.0): a pre-release sorts below its release; build metadata is ignored. */
function cmpVer(a, b) {
  const x = parseVer(a), y = parseVer(b);
  if (!x || !y) return x ? 1 : y ? -1 : 0;
  for (let i = 0; i < 3; i++) if (x.n[i] !== y.n[i]) return x.n[i] < y.n[i] ? -1 : 1;
  if (!x.pre.length || !y.pre.length) return x.pre.length === y.pre.length ? 0 : x.pre.length ? -1 : 1;
  for (let i = 0; i < Math.max(x.pre.length, y.pre.length); i++) {
    const p = x.pre[i], q = y.pre[i];
    if (p === undefined) return -1;
    if (q === undefined) return 1;
    const pn = /^\d+$/.test(p), qn = /^\d+$/.test(q);
    if (pn && qn) { if (+p !== +q) return +p < +q ? -1 : 1; }
    else if (pn !== qn) return pn ? -1 : 1;
    else if (p !== q) return p < q ? -1 : 1;
  }
  return 0;
}

// ---------------------------------------------------------------------------------------------- prompts

let db = load(KEY.prompts, null);
if (!db || db.schema !== 1 || !Array.isArray(db.prompts)) db = { schema: 1, prompts: [] };
(function purge() {
  const cut = Date.now() - PURGE_DAYS * 86400e3;
  const before = db.prompts.length;
  db.prompts = db.prompts.filter((p) => !p.deletedUtc || Date.parse(p.deletedUtc) >= cut);
  if (db.prompts.length !== before) store(KEY.prompts, db);
})();
const saveDb = () => store(KEY.prompts, db);
const live = () => db.prompts.filter((p) => !p.deletedUtc);
const byId = (id) => db.prompts.find((p) => p.id === id);
function ordered(list) {
  return list.slice().sort((a, b) => (b.pinned - a.pinned) || (b.editedUtc < a.editedUtc ? -1 : b.editedUtc > a.editedUtc ? 1 : 0) || (a.id < b.id ? -1 : 1));
}
function preview(body) { return body.replace(/\s+/g, ' ').trim().slice(0, 160); }

function renderPrompts() {
  const q = $('search').value.trim().toLowerCase();
  const all = live();
  const rows = ordered(q ? all.filter((p) => p.title.toLowerCase().includes(q) || p.body.toLowerCase().includes(q)) : all);
  const ul = $('promptList');
  ul.replaceChildren(...rows.map((p) => el('li', {},
    el('button', { class: 'row', onclick: () => go(`#/prompt/${p.id}`) },
      el('div', { class: 'row-title' }, p.pinned ? el('span', { class: 'pin', 'aria-label': 'Pinned' }, '●') : null,
        el('span', { class: 't' }, p.title.trim() || 'Untitled')),
      p.body.trim() ? el('div', { class: 'row-prev' }, preview(p.body)) : null,
      el('div', { class: 'row-time' }, `Edited ${ago(p.editedUtc)}`)))));
  $('promptEmpty').hidden = all.length > 0;
  if (all.length && !rows.length) ul.append(el('li', { class: 'empty' }, `Nothing matches “${$('search').value.trim()}”.`));
}

let editing = null;      // id of the prompt open in the editor
let draft = false;       // a new prompt that is not saved until something is written
let saveTimer;

function openEditor(id) {
  if (id === 'new') {
    const t = nowIso();
    editing = uuid(); draft = true;
    db.prompts.push({ id: editing, title: '', body: '', pinned: false, createdUtc: t, editedUtc: t, deletedUtc: null });
  } else {
    const p = byId(id);
    if (!p || p.deletedUtc) { go('#/prompts', true); return false; }
    editing = id; draft = false;
  }
  const p = byId(editing);
  $('edTitle').value = p.title;
  $('edBody').value = p.body;
  refreshEditorBar();
  return true;
}
function refreshEditorBar() {
  const p = byId(editing); if (!p) return;
  $('edPin').textContent = p.pinned ? 'Unpin' : 'Pin';
  $('edMeta').textContent = draft ? 'New prompt · saved as you type' : `Saved · edited ${ago(p.editedUtc)} · ${p.body.length.toLocaleString()} characters`;
}
function flushEditor() {
  clearTimeout(saveTimer);
  const p = editing && byId(editing); if (!p) return;
  const title = $('edTitle').value.slice(0, MAX_TITLE), body = $('edBody').value;
  if (body.length > MAX_BODY) { toast('This prompt is too long to save (1,000,000 characters at most).'); return; }
  if (title === p.title && body === p.body) return;   // the edit time moves only if something changed
  p.title = title; p.body = body; p.editedUtc = nowIso();
  draft = false;
  saveDb(); refreshEditorBar();
}
function closeEditor() {
  if (!editing) return;
  flushEditor();
  const p = byId(editing);
  if (p && draft && !p.title && !p.body) db.prompts = db.prompts.filter((x) => x !== p);   // never written: not kept
  editing = null; draft = false;
}
function scheduleSave() { clearTimeout(saveTimer); saveTimer = setTimeout(flushEditor, 350); }

$('edTitle').addEventListener('input', scheduleSave);
$('edBody').addEventListener('input', scheduleSave);
$('edCopy').addEventListener('click', async () => {
  flushEditor();
  const body = $('edBody').value;   // exactly what is on screen
  if (!body) { toast('Nothing to copy yet.'); return; }
  toast((await copyText(body)) ? 'Copied' : 'Copy is not allowed here: select the text and copy it.');
});
$('edPin').addEventListener('click', () => {
  flushEditor(); const p = byId(editing); if (!p) return;
  if (draft) { toast('Write something first.'); return; }
  p.pinned = !p.pinned; saveDb(); refreshEditorBar();
  toast(p.pinned ? 'Pinned to the top' : 'Unpinned');
});
$('edDup').addEventListener('click', () => {
  flushEditor(); const p = byId(editing); if (!p || draft) { toast('Write something first.'); return; }
  const t = nowIso();
  const copy = { id: uuid(), title: p.title.length + 7 <= MAX_TITLE ? p.title + ' (copy)' : p.title, body: p.body, pinned: false, createdUtc: t, editedUtc: t, deletedUtc: null };
  db.prompts.push(copy); saveDb();
  go(`#/prompt/${copy.id}`, true);
  toast('Duplicated');
});
$('edDelete').addEventListener('click', () => {
  flushEditor(); const p = byId(editing); if (!p) return;
  if (draft) { closeEditor(); go('#/prompts', true); return; }
  p.deletedUtc = nowIso(); saveDb();
  const id = p.id;
  editing = null;
  go('#/prompts', true);
  toast(`Deleted “${p.title.trim() || 'Untitled'}”`, 'Undo', () => {
    const q = byId(id); if (q) { q.deletedUtc = null; saveDb(); renderPrompts(); }
  });
});
document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') flushEditor(); });
window.addEventListener('pagehide', flushEditor);

$('search').addEventListener('input', renderPrompts);
$('newPrompt').addEventListener('click', () => go('#/prompt/new'));

// ---- import / export (the desktop launcher's format: r4n-prompts, version 1)

function exportFile() {
  const prompts = ordered(live()).map((p) => ({ id: p.id, title: p.title, body: p.body, pinned: p.pinned, createdUtc: p.createdUtc, editedUtc: p.editedUtc }));
  return { format: 'r4n-prompts', version: 1, exportedUtc: nowIso(), prompts };
}
async function doExport() {
  flushEditor();
  const n = live().length;
  if (!n) { toast('There are no prompts to export.'); return; }
  const name = `r4n-prompts-${new Date().toISOString().slice(0, 10)}.json`;
  const blob = new Blob([JSON.stringify(exportFile(), null, 2)], { type: 'application/json' });
  const file = new File([blob], name, { type: 'application/json' });
  if (navigator.canShare && navigator.canShare({ files: [file] })) {
    try { await navigator.share({ files: [file], title: 'R4N prompts' }); toast(`Exported ${plural(n, 'prompt')}`); return; }
    catch (e) { if (e && e.name === 'AbortError') return; }
  }
  const url = URL.createObjectURL(blob);
  const a = el('a', { href: url, download: name }); document.body.append(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
  toast(`Exported ${plural(n, 'prompt')}`);
}

/** Validates the whole file first, then applies it at once. Identical prompts are skipped; a prompt with a known id
 * but different content is kept as a separate copy (nothing is overwritten), as on the desktop. */
function importText(text) {
  let file;
  try { file = JSON.parse(text); } catch { throw new Error('This is not an R4N prompt export.'); }
  if (!file || file.format !== 'r4n-prompts' || !Array.isArray(file.prompts)) throw new Error('This is not an R4N prompt export.');
  if (!(file.version >= 1)) throw new Error('This is not an R4N prompt export.');
  if (file.version > 1) throw new Error(`Prompt export version ${file.version} is newer than this page understands.`);
  if (file.prompts.length > 100_000) throw new Error('The file holds too many prompts.');
  let added = 0, skipped = 0, copies = 0, rejected = 0;
  const next = db.prompts.map((p) => ({ ...p }));
  const find = (id) => next.find((p) => p.id === id);
  const t = nowIso();
  const time = (v) => (typeof v === 'string' && !isNaN(Date.parse(v)) ? new Date(v).toISOString() : t);
  for (const it of file.prompts) {
    if (!it || typeof it.id !== 'string' || !GUID.test(it.id) || /^[0-]+$/.test(it.id)
      || typeof it.title !== 'string' || typeof it.body !== 'string' || it.title.length > MAX_TITLE || it.body.length > MAX_BODY) { rejected++; continue; }
    const id = it.id.toLowerCase();
    const existing = find(id);
    const item = { id, title: it.title, body: it.body, pinned: !!it.pinned, createdUtc: time(it.createdUtc), editedUtc: time(it.editedUtc), deletedUtc: null };
    if (!existing) { next.push(item); added++; }
    else if (existing.title === it.title && existing.body === it.body) {
      if (existing.deletedUtc) { existing.deletedUtc = null; added++; } else skipped++;
    } else if (next.some((p) => !p.deletedUtc && p.title === it.title && p.body === it.body)) skipped++;
    else { next.push({ ...item, id: uuid() }); copies++; }
  }
  db.prompts = next;
  if (!saveDb()) throw new Error('This phone is out of storage for the launcher: nothing was imported.');
  return { added, skipped, copies, rejected };
}
function importSummary(r) {
  const parts = [`${plural(r.added, 'prompt')} added`];
  if (r.copies) parts.push(`${r.copies} kept as copies`);
  if (r.skipped) parts.push(`${r.skipped} already here`);
  if (r.rejected) parts.push(`${r.rejected} unreadable`);
  return parts.join(' · ');
}
$('importFile').addEventListener('change', async (e) => {
  const f = e.target.files && e.target.files[0];
  e.target.value = '';
  if (!f) return;
  const backup = JSON.stringify(db);
  try {
    const r = importText(await f.text());
    toast(importSummary(r));
    renderPrompts();
  } catch (err) {
    db = JSON.parse(backup);
    toast(err.message || 'The file could not be read.');
  }
});

// ---- send to desktop / receive (the link format of src/R4N.Launcher.Core/Prompts/PromptTransfer.cs):
// <this page>#/receive/z<base64url(deflate-raw(r4n-prompts v1 JSON))>, or j<base64url(JSON)> without CompressionStream.
// Everything after '#' stays in the browser: the prompts are never sent to the server.

const MARKER = '#/receive/', MAX_LINK = 1_500_000, MAX_JSON = 64 * 1024 * 1024;
function b64url(bytes) {
  let bin = '';
  for (let i = 0; i < bytes.length; i += 0x8000) bin += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
  return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}
function unb64url(s) {
  if (!/^[A-Za-z0-9_-]*$/.test(s)) throw new Error('bad');
  const bin = atob(s.replace(/-/g, '+').replace(/_/g, '/') + '==='.slice((s.length + 3) % 4));
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out;
}
async function pipe(bytes, stream) {
  return new Uint8Array(await new Response(new Blob([bytes]).stream().pipeThrough(stream)).arrayBuffer());
}
async function makeLink() {
  const json = new TextEncoder().encode(JSON.stringify(exportFile()));
  let payload;
  try { payload = 'z' + b64url(await pipe(json, new CompressionStream('deflate-raw'))); }
  catch { payload = 'j' + b64url(json); }
  return location.origin + location.pathname + MARKER + payload;
}
async function readPayload(raw) {
  const p = String(raw || '').replace(/\s+/g, '');
  const broken = new Error('The link is incomplete or was changed on the way. Copy the whole link again.');
  if (p.length < 2 || (p[0] !== 'z' && p[0] !== 'j')) throw broken;
  let bytes;
  try { bytes = unb64url(p.slice(1)); } catch { throw broken; }
  if (p[0] === 'z') {
    if (typeof DecompressionStream === 'undefined') throw new Error('This browser is too old to open the link. Update it, or use Export and Import instead.');
    try { bytes = await pipe(bytes, new DecompressionStream('deflate-raw')); } catch { throw broken; }
  }
  if (bytes.length > MAX_JSON) throw new Error('The link holds more than a prompt library can.');
  return new TextDecoder().decode(bytes);
}

let sendLink = null;
async function openSend() {
  flushEditor();
  sendLink = null;
  const n = live().length;
  $('sendShare').disabled = $('sendCopy').disabled = true;
  $('sendShare').hidden = !navigator.share;
  $('sendHeading').textContent = n === 1 ? 'Send 1 prompt to desktop' : `Send ${n} prompts to desktop`;
  if (!n) { $('sendState').textContent = 'There are no prompts to send yet.'; return; }
  $('sendState').textContent = 'Making the link…';
  const link = await makeLink();
  if (link.length > MAX_LINK) { $('sendState').textContent = 'Your library is too large for a link. Use Export prompts and move the file to the PC instead.'; return; }
  sendLink = link;   // made in advance: Share must run straight from the tap
  $('sendState').textContent = `Link ready (${Math.ceil(link.length / 1024).toLocaleString()} KB).`;
  $('sendShare').disabled = $('sendCopy').disabled = false;
}
$('sendShare').addEventListener('click', async () => {
  if (!sendLink) return;
  try { await navigator.share({ title: 'R4N prompts', url: sendLink }); toast('Sent. On the PC: Prompts › ⋯ › Receive from phone…'); }
  catch (e) { if (!e || e.name !== 'AbortError') toast('Sharing did not work here: use Copy link.'); }
});
$('sendCopy').addEventListener('click', async () => {
  if (!sendLink) return;
  toast((await copyText(sendLink)) ? 'Link copied. Send it to your PC, then paste it in the launcher.' : 'Copy is not allowed here: use Share link.');
});

let received = null;   // { text, file } kept in memory only; the link itself is removed from the address and history
async function openReceive(payload) {
  if (payload) history.replaceState(null, '', '#/receive');
  try {
    const text = await readPayload(payload);
    const file = JSON.parse(text);
    if (!file || file.format !== 'r4n-prompts' || !Array.isArray(file.prompts)) throw new Error('This link holds no R4N prompts.');
    received = { text, file };
  } catch (e) {
    received = null;
    go('#/prompts', true);
    toast(e instanceof SyntaxError ? 'The link is incomplete or was changed on the way. Copy the whole link again.' : e.message);
    return;
  }
  renderReceive();
}
function renderReceive() {
  const list = received.file.prompts.filter((p) => p && typeof p.title === 'string');
  const n = received.file.prompts.length;
  $('recvHeading').textContent = n === 1 ? '1 prompt from your PC' : `${n} prompts from your PC`;
  $('recvText').textContent = 'Add them to the prompts on this phone?';
  const shown = list.slice(0, 12).map((p) => el('li', {}, (p.pinned ? '● ' : '') + (p.title.trim() || 'Untitled')));
  if (n > shown.length) shown.push(el('li', { class: 'more' }, `and ${n - shown.length} more`));
  $('recvList').replaceChildren(...shown);
  $('recvDesk').hidden = !matchMedia('(pointer: fine)').matches;
}
$('recvImport').addEventListener('click', () => {
  if (!received) return;
  const backup = JSON.stringify(db);
  try { const r = importText(received.text); received = null; go('#/prompts', true); toast(importSummary(r)); }
  catch (e) { db = JSON.parse(backup); toast(e.message || 'Nothing was imported.'); }
});
$('recvCancel').addEventListener('click', () => { received = null; go('#/prompts', true); });

// ---- menu sheet

function openSheet() { $('sheet').hidden = false; }
$('sheet').addEventListener('click', (e) => {
  const act = e.target.dataset && e.target.dataset.act;
  if (e.target === $('sheet') || act === 'close') $('sheet').hidden = true;
  if (act === 'import') { $('sheet').hidden = true; $('importFile').click(); }
  if (act === 'export') { $('sheet').hidden = true; doExport(); }
  if (act === 'send') { $('sheet').hidden = true; go('#/send'); }
});

// ---------------------------------------------------------------------------------------------- updates

let cat = load(KEY.catalog, null);      // { feed, meta, checkedUtc }
let mine = load(KEY.mine, {});          // productId -> version the producer says they have, or 'none'
let checking = null;

const products = () => (cat && cat.feed && Array.isArray(cat.feed.products) ? cat.feed.products : []);
function releasesOf(p) { return (Array.isArray(p.releases) ? p.releases : []).filter((r) => parseVer(r.version)).sort((a, b) => cmpVer(b.version, a.version)); }
/** Latest is the highest published version by semantic-version precedence, whatever its channel. */
function latestOf(p) { return releasesOf(p)[0] || null; }
function hasUpdate(p) {
  const have = mine[p.productId], l = latestOf(p);
  return !!(l && have && have !== 'none' && cmpVer(l.version, have) > 0);
}
function updateCount() { return products().filter(hasUpdate).length; }
function coverOf(p) {
  const pr = p.presentation, id = pr && pr.brand && pr.brand.coverId;
  const a = id && pr.assets && pr.assets[id];
  const url = (a && a.path) || (p.artwork && p.artwork.url) || '';
  return /^https:\/\/raw\.githubusercontent\.com\//.test(url) ? url : '';
}
function chan(r) { return r && r.channel && r.channel !== 'stable' ? el('span', { class: 'chip beta' }, r.channel) : null; }

function validFeed(f) {
  return f && f.schema === 1 && Array.isArray(f.products) && typeof f.sequence === 'number'
    && f.products.every((p) => p && typeof p.productId === 'string' && typeof p.displayName === 'string' && Array.isArray(p.releases));
}

async function check() {
  if (checking) return checking;           // joins a check already running
  const btn = $('checkBtn');
  btn.disabled = true; btn.textContent = 'Checking…';
  setStatus('Asking the catalog…');
  checking = (async () => {
    if (!navigator.onLine) throw Object.assign(new Error('offline'), { why: 'You are offline.' });
    const ctl = new AbortController(); const timer = setTimeout(() => ctl.abort(), 20_000);
    try {
      const [fr, mr] = await Promise.all([
        fetch('feed.json', { cache: 'no-store', signal: ctl.signal }),
        fetch('catalog-meta.json', { cache: 'no-store', signal: ctl.signal }).catch(() => null),
      ]);
      if (fr.status === 404) throw Object.assign(new Error('404'), { why: 'The catalog has not been published for the phone yet.' });
      if (!fr.ok) throw Object.assign(new Error(String(fr.status)), { why: `The catalog could not be read (HTTP ${fr.status}).` });
      const feed = await fr.json().catch(() => null);
      if (!validFeed(feed)) throw Object.assign(new Error('bad'), { why: 'The catalog copy is not readable.' });
      const meta = mr && mr.ok ? await mr.json().catch(() => null) : null;
      return { feed, meta };
    } catch (e) {
      if (e.name === 'AbortError') e.why = 'The catalog did not answer in time.';
      else if (!e.why) e.why = 'The catalog could not be reached.';
      throw e;
    } finally { clearTimeout(timer); }
  })();
  try {
    const { feed, meta } = await checking;
    const t = nowIso();
    if (cat && cat.feed && feed.sequence < cat.feed.sequence) {
      cat.checkedUtc = t; store(KEY.catalog, cat);
      setStatus(`Checked ${ago(t)} · the server copy is older than the one on this phone; keeping yours.`, 'err');
    } else {
      const before = cat ? Object.fromEntries(products().map((p) => [p.productId, latestOf(p) && latestOf(p).version])) : null;
      cat = { feed, meta, checkedUtc: t };
      store(KEY.catalog, cat);
      const changes = [];
      if (before) for (const p of products()) {
        const l = latestOf(p); if (!l) continue;
        const was = before[p.productId];
        if (!was) changes.push({ name: p.displayName, to: l.version, channel: l.channel, isNew: true });
        else if (cmpVer(l.version, was) > 0) changes.push({ name: p.displayName, from: was, to: l.version, channel: l.channel });
      }
      store(KEY.changes, { at: t, list: changes });
      const n = updateCount();
      setStatus(`Checked ${ago(t)} · ` + (n ? plural(n, 'update') + ' for you'
        : changes.length ? plural(changes.length, 'newer version') + ' published' : 'no newer published versions'), 'ok');
    }
  } catch (e) {
    setStatus(`${e.why} ${cat ? `Showing the catalog checked ${ago(cat.checkedUtc)}.` : ''}`.trim(), 'err');
  } finally {
    checking = null; btn.disabled = false; btn.textContent = 'Check for updates';
    renderUpdates(true);
  }
}
let statusKeep = false;
function setStatus(text, kind = '') { const s = $('checkStatus'); s.textContent = text; s.className = 'status ' + kind; statusKeep = true; }
$('checkBtn').addEventListener('click', check);

function renderUpdates(fromCheck) {
  if (!fromCheck && !statusKeep) {
    $('checkStatus').className = 'status';
    $('checkStatus').textContent = cat ? `Last checked ${ago(cat.checkedUtc)}` + (updateCount() ? ` · ${plural(updateCount(), 'update')} for you` : '') : 'Not checked on this phone yet.';
  }
  const changes = load(KEY.changes, null);
  const box = $('changes');
  if (changes && changes.list && changes.list.length) {
    box.hidden = false;
    box.replaceChildren(el('b', {}, `New at the check ${ago(changes.at)}`),
      el('ul', {}, changes.list.map((c) => el('li', {}, `${c.name}: `, c.isNew ? `new, ${c.to}` : `${c.from} → ${c.to}`, c.channel && c.channel !== 'stable' ? ` (${c.channel})` : ''))));
  } else box.hidden = true;

  const list = products().slice().sort((a, b) => (hasUpdate(b) - hasUpdate(a)) || a.displayName.localeCompare(b.displayName));
  $('productList').replaceChildren(...list.map((p) => {
    const l = latestOf(p), have = mine[p.productId], upd = hasUpdate(p), cover = coverOf(p);
    return el('li', {}, el('button', { class: 'card' + (upd ? ' has-update' : ''), onclick: () => go(`#/product/${encodeURIComponent(p.productId)}`) },
      cover ? el('img', { class: 'cover', src: cover, alt: '', loading: 'lazy', decoding: 'async', referrerpolicy: 'no-referrer' }) : el('div', { class: 'cover' }),
      el('div', { class: 'card-body' },
        el('div', { class: 'card-name' }, p.displayName, ' ', upd ? el('span', { class: 'chip upd' }, 'Update') : null),
        el('div', { class: 'kv' }, 'Latest', el('b', {}, l ? l.version : '—', ' ', chan(l))),
        have ? el('div', { class: 'kv' }, 'You have', el('b', {}, have === 'none' ? 'not installed' : have)) : null)));
  }));
  const f = cat && cat.feed;
  const foot = [];
  if (f) {
    foot.push(`Catalog ${f.sequence}, published ${dateText(f.generatedUtc)}.`);
    if (cat.meta && cat.meta.verifiedUtc) foot.push(`Its signature was verified when it was copied for the phone (${dateText(cat.meta.verifiedUtc)}).`);
    if (f.expiresUtc && Date.parse(f.expiresUtc) < Date.now()) foot.push('This copy has expired: check again when you are online.');
    foot.push('Install and update on the PC with the R4N Launcher.');
  } else if (!checking) foot.push('Tap Check for updates to read the catalog.');
  $('catalogFoot').textContent = foot.join(' ');
  const n = updateCount();
  $('updBadge').hidden = !n; $('updBadge').textContent = n;
}

function renderProduct(id) {
  const p = products().find((x) => x.productId === id);
  const v = $('view-product');
  if (!p) { go('#/updates', true); return false; }
  const rels = releasesOf(p), l = rels[0], pr = p.presentation || {};
  const cover = coverOf(p), have = mine[p.productId] || '';
  const sel = el('select', { 'aria-label': `The version of ${p.displayName} you have`, onchange: (e) => {
    if (e.target.value) mine[p.productId] = e.target.value; else delete mine[p.productId];
    store(KEY.mine, mine); renderProduct(id); renderUpdates();
  } },
  el('option', { value: '' }, 'Not set'),
  el('option', { value: 'none', selected: have === 'none' }, 'Not installed'),
  rels.map((r) => el('option', { value: r.version, selected: have === r.version }, r.version + (r.channel && r.channel !== 'stable' ? ` (${r.channel})` : ''))),
  have && have !== 'none' && !rels.some((r) => r.version === have) ? el('option', { value: have, selected: true }, have) : null);
  const status = !l ? null : !have ? 'Set the version you have to see if it needs an update.'
    : have === 'none' ? 'Not installed. Install it on the PC with the R4N Launcher.'
    : hasUpdate(p) ? `Update to ${l.version} on the PC with the R4N Launcher.`
    : cmpVer(have, l.version) > 0 ? 'Newer than the latest published version (a local build).' : 'Up to date.';
  v.replaceChildren(...[
    cover ? el('img', { class: 'hero', src: cover, alt: `${p.displayName} cover`, referrerpolicy: 'no-referrer' }) : null,
    el('h2', {}, p.displayName),
    el('p', { class: 'cat' }, p.category || ''),
    el('p', { class: 'purpose' }, pr.purpose || p.description || ''),
    el('div', { class: 'facts' },
      el('div', { class: 'kv' }, 'Latest', el('b', {}, l ? l.version : '—', ' ', chan(l))),
      l ? el('div', { class: 'kv' }, 'Published', el('b', {}, dateText(l.publishedUtc))) : null,
      el('div', { class: 'kv' }, 'You have', sel)),
    status ? el('p', { class: 'hint' }, hasUpdate(p) ? el('span', { class: 'chip upd' }, 'Update') : null, hasUpdate(p) ? ' ' : '', status) : null,
    l && (l.releaseNotes || (l.notes && l.notes.length)) ? [el('h3', {}, `What’s in ${l.version}`),
      el('div', { class: 'notes' }, l.notes && l.notes.length ? l.notes.join('\n\n') : String(l.releaseNotes).replace(/\*\*|`/g, ''))] : null,
    l && /^https:\/\/github\.com\//.test(l.releaseUrl || '') ? el('p', {}, el('a', { class: 'link', href: l.releaseUrl, target: '_blank', rel: 'noopener noreferrer' }, 'Release page on GitHub')) : null,
    Array.isArray(pr.features) && pr.features.length ? [el('h3', {}, 'Features'),
      pr.features.map((f) => el('div', { class: 'feat' }, f.control ? el('span', { class: 'ctl' }, f.control) : null, el('b', {}, f.title || ''), f.body || ''))] : null,
    rels.length > 1 ? [el('h3', {}, 'Versions'), el('ul', { class: 'hist' }, rels.map((r) => el('li', {}, el('b', {}, r.version, ' ', chan(r)), dateText(r.publishedUtc))))] : null,
  ].flat(Infinity).filter(Boolean));
  $('title').textContent = p.displayName;
  return true;
}

// ---------------------------------------------------------------------------------------------- navigation

function go(hash, replace) {
  if (replace) { history.replaceState(null, '', hash); route(); } else location.hash = hash;
}
function topButtons(list) { $('topActions').replaceChildren(...list); }
const backBtn = (to) => el('button', { class: 'icon-btn', 'aria-label': 'Back', onclick: () => (history.length > 1 && from ? history.back() : go(to, true)) }, '‹');
let from = null;

function route() {
  const h = location.hash || '#/prompts';
  const [, view, arg] = /^#\/([a-z]+)\/?(.*)$/.exec(h) || [, 'prompts', ''];
  if (view !== 'prompt') closeEditor();
  for (const s of document.querySelectorAll('.view')) s.hidden = true;
  const tab = view === 'updates' || view === 'product' ? 'updates' : 'prompts';
  for (const t of document.querySelectorAll('.tab')) {
    if (t.dataset.tab === tab) t.setAttribute('aria-current', 'page'); else t.removeAttribute('aria-current');
  }
  $('sheet').hidden = true;
  if (view === 'prompt') {
    if (!openEditor(decodeURIComponent(arg))) return;
    if (arg === 'new') history.replaceState(null, '', `#/prompt/${editing}`);
    $('view-editor').hidden = false; $('title').textContent = 'Prompt';
    topButtons([el('button', { class: 'icon-btn text', onclick: () => go('#/prompts') }, 'Done')]);
    if (draft) setTimeout(() => $('edTitle').focus(), 50);
  } else if (view === 'send') {
    $('view-send').hidden = false; $('title').textContent = 'Send to desktop';
    topButtons([backBtn('#/prompts')]);
    openSend();
  } else if (view === 'receive') {
    if (!arg && !received) { go('#/prompts', true); return; }
    $('view-receive').hidden = false; $('title').textContent = 'Receive prompts';
    topButtons([]);
    if (arg) { $('recvList').replaceChildren(); $('recvHeading').textContent = 'Opening the link…'; $('recvText').textContent = ''; openReceive(arg); }
    else renderReceive();
  } else if (view === 'updates') {
    $('view-updates').hidden = false; $('title').textContent = 'Updates'; topButtons([]);
    statusKeep = false; renderUpdates();
  } else if (view === 'product') {
    if (!renderProduct(decodeURIComponent(arg))) return;
    $('view-product').hidden = false; window.scrollTo(0, 0);
    topButtons([backBtn('#/updates')]);
  } else {
    $('view-prompts').hidden = false; $('title').textContent = 'Prompts';
    topButtons([el('button', { class: 'icon-btn', 'aria-label': 'Send, import and export', onclick: openSheet }, '⋯')]);
    renderPrompts();
  }
  from = view;
}
for (const t of document.querySelectorAll('.tab')) t.addEventListener('click', () => go(t.dataset.tab === 'updates' ? '#/updates' : '#/prompts'));
window.addEventListener('hashchange', route);
window.addEventListener('storage', (e) => {   // another tab changed the library
  if (e.key === KEY.prompts && !editing) { db = load(KEY.prompts, db); renderPrompts(); }
});

route();
renderUpdates();
// a check on open when the last one is older than 30 minutes, as on the desktop
if (!cat || Date.now() - Date.parse(cat.checkedUtc) > 30 * 60e3) check();

if ('serviceWorker' in navigator && location.protocol === 'https:') navigator.serviceWorker.register('sw.js').catch(() => {});
if (navigator.storage && navigator.storage.persist) navigator.storage.persist().catch(() => {});
