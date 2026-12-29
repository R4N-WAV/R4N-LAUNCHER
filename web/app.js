/* 4 Audio Launcher for the phone: the Library, the prompt library and "Check for updates".
 * Prompts live in this browser only (localStorage) and use the desktop launcher's export format
 * (r4n-prompts, version 1), so a file exported on either side imports on the other.
 * Updates read feed.json published next to this page by .github/workflows/web.yml, which first verifies
 * the signed catalog.json exactly as the desktop launcher does. Nothing is installed from here. */
import data from './data.js';
import { asField, cmpVer, decode, keepEndings, orderPrompts, parseVer, readMap, readPrompts, writePrompts } from './core.js';
import { makeLibrary } from './library.js';

const $ = (id) => document.getElementById(id);
const KEY = { prompts: 'r4n.prompts.v1', catalog: 'r4n.catalog.v1', mine: 'r4n.mine.v1', changes: 'r4n.changes.v1', view: 'r4n.view.v1', links: 'r4n.toollinks.v1' };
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
  const s = Math.max(0, (Date.now() - Date.parse(iso)) / 1000);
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
    const t = el('textarea', { readonly: true, class: 'off-screen' });
    t.value = text; document.body.append(t); t.select(); t.setSelectionRange(0, text.length);
    let ok = false; try { ok = document.execCommand('copy'); } catch { /* not supported */ }
    t.remove(); return ok;
  }
}

// ---------------------------------------------------------------------------------------------- prompts

const read = () => { try { return readPrompts(localStorage.getItem(KEY.prompts)); } catch { return readPrompts(null); } };
let db = read();
/** Every change starts from what is stored now, so two open tabs never undo each other. False when nothing was saved. */
function change(fn) {
  const next = read();
  if (next.state === 'damaged' || next.state === 'newer') { db = next; renderPrompts(); toast('Your stored prompts could not be read, so nothing was changed.'); return false; }
  fn(next);
  try { localStorage.setItem(KEY.prompts, writePrompts(next)); }
  catch { toast('This phone is out of storage for the launcher: your last change was not saved.'); return false; }
  db = next; return true;
}
(function purge() {
  const cut = Date.now() - PURGE_DAYS * 86400e3, old = (p) => p.deletedUtc && Date.parse(p.deletedUtc) < cut;
  if (db.prompts.some(old)) change((d) => { d.prompts = d.prompts.filter((p) => !old(p)); });
})();
const live = () => db.prompts.filter((p) => !p.deletedUtc);
const byId = (id, d = db) => d.prompts.find((p) => p.id === id);
function preview(body) { return body.replace(/\s+/g, ' ').trim().slice(0, 160); }

function renderPrompts() {
  const bad = db.state === 'damaged' || db.state === 'newer', box = $('promptBlocked');
  box.hidden = !bad; $('newPrompt').hidden = bad;
  if (bad) box.replaceChildren(el('b', {}, db.state === 'newer' ? 'These prompts were saved by a newer version of this page.' : 'The prompts stored in this browser could not be read.'),
    el('p', {}, 'Nothing was changed or deleted. Save the stored data as a file first; it can be repaired.'),
    el('button', { class: 'btn', onclick: () => saveFile(localStorage.getItem(KEY.prompts) || '', '4audio-prompts-recovery.txt', 'text/plain') }, 'Save the stored data'), ' ',
    db.state === 'damaged' ? el('button', { class: 'btn', onclick: () => {
      try { localStorage.setItem(`${KEY.prompts}.damaged-${Date.now()}`, localStorage.getItem(KEY.prompts)); localStorage.removeItem(KEY.prompts); } catch { toast('There is no room to keep a copy, so nothing was changed.'); return; }
      db = read(); renderPrompts();
    } }, 'Keep a copy and start new') : null);
  const q = $('search').value.trim().toLowerCase();
  const all = live();
  const rows = orderPrompts(q ? all.filter((p) => p.title.toLowerCase().includes(q) || p.body.toLowerCase().includes(q)) : all);
  const ul = $('promptList');
  ul.replaceChildren(...rows.map((p) => el('li', {},
    el('button', { class: 'row', onclick: () => go(`#/prompt/${encodeURIComponent(p.id)}`) },
      el('div', { class: 'row-title' }, p.pinned ? el('span', { class: 'pin', role: 'img', 'aria-label': 'Pinned' }, '●') : null,
        el('span', { class: 't' }, p.title.trim() || 'Untitled')),
      p.body.trim() ? el('div', { class: 'row-prev' }, preview(p.body)) : null,
      el('div', { class: 'row-time' }, `Edited ${ago(p.editedUtc)}`)))));
  $('promptEmpty').hidden = all.length > 0 || bad;
  if (all.length && !rows.length) ul.append(el('li', { class: 'empty' }, `Nothing matches “${$('search').value.trim()}”.`));
}

let ed = null;           // the open prompt: { id, draft, was } where was is what the fields were filled from
let saveTimer;
const titleField = (t) => t.replace(/[\r\n]+/g, '');

function openEditor(id) {
  if (id === 'new') { ed = { id: uuid(), draft: true, was: { title: '', body: '', editedUtc: nowIso() } }; }
  else if (!(ed && ed.id === id)) {
    const p = byId(id);
    if (!p || p.deletedUtc) return false;
    ed = { id, draft: false, was: { ...p } };
  }
  fillEditor(); return true;
}
function fillEditor() { $('edTitle').value = ed.was.title; $('edBody').value = ed.was.body; refreshEditorBar(); }
function refreshEditorBar() {
  const p = ed && (byId(ed.id) || ed.was); if (!p) return;
  $('edPin').textContent = p.pinned ? 'Unpin' : 'Pin';
  $('edMeta').textContent = ed.draft ? 'New prompt · saved as you type' : `Saved · edited ${ago(p.editedUtc)} · ${p.body.length.toLocaleString()} characters`;
}
/** The fields' content; untouched text keeps its own line endings exactly. */
function written() {
  const t = $('edTitle').value;
  return { title: t === titleField(ed.was.title) ? ed.was.title : t.slice(0, MAX_TITLE), body: keepEndings(ed.was.body, $('edBody').value) };
}
const dirty = () => { if (!ed) return false; const w = written(); return w.title !== ed.was.title || w.body !== ed.was.body; };
/** Saves what is written. False only when it is not saved. */
function flushEditor() {
  clearTimeout(saveTimer);
  if (!ed || !dirty()) return true;                   // the edit time moves only if something changed
  const { title, body } = written(), { id, was } = ed;
  if (body.length > MAX_BODY) { toast('This prompt is too long to save (1,000,000 characters at most).'); return false; }
  let saved;
  if (!change((d) => {
    const p = byId(id, d), t = nowIso();
    if (p && (p.title !== was.title || p.body !== was.body) && (p.title !== title || p.body !== body)) d.prompts.push({ ...p, id: uuid(), pinned: false });   // changed in another tab too: keep both
    saved = { createdUtc: t, pinned: false, ...p, id, title, body, editedUtc: t, deletedUtc: null };
    if (p) d.prompts[d.prompts.indexOf(p)] = saved; else d.prompts.push(saved);
  })) return false;
  ed = { id, draft: false, was: { ...saved } };
  refreshEditorBar(); return true;
}
function scheduleSave() { clearTimeout(saveTimer); saveTimer = setTimeout(flushEditor, 350); }

$('edTitle').addEventListener('input', scheduleSave);
$('edBody').addEventListener('input', scheduleSave);
$('edCopy').addEventListener('click', async () => {
  flushEditor();
  const { body } = written();                         // exactly what is on screen
  if (!body) { toast('Nothing to copy yet.'); return; }
  toast((await copyText(body)) ? 'Copied' : 'Copy is not allowed here: select the text and copy it.');
});
$('edPin').addEventListener('click', () => {
  if (!flushEditor()) return;
  if (ed.draft) { toast('Write something first.'); return; }
  let on;
  if (!change((d) => { const p = byId(ed.id, d); if (p) on = p.pinned = !p.pinned; })) return;
  refreshEditorBar();
  toast(on ? 'Pinned to the top' : 'Unpinned');
});
$('edDup').addEventListener('click', () => {
  if (!flushEditor()) return;
  if (ed.draft) { toast('Write something first.'); return; }
  const p = byId(ed.id) || ed.was, t = nowIso();
  const copy = { id: uuid(), title: p.title.length + 7 <= MAX_TITLE ? p.title + ' (copy)' : p.title, body: p.body, pinned: false, createdUtc: t, editedUtc: t, deletedUtc: null };
  if (!change((d) => { d.prompts.push(copy); })) return;
  go(`#/prompt/${copy.id}`, true);
  toast('Duplicated');
});
$('edDelete').addEventListener('click', () => {
  if (!flushEditor()) return;
  const { id, draft } = ed;
  if (draft) { ed = null; go('#/prompts', true); return; }
  const name = (byId(id) || ed.was).title.trim() || 'Untitled';
  if (!change((d) => { const p = byId(id, d); if (p) p.deletedUtc = nowIso(); })) return;
  ed = null;
  go('#/prompts', true);
  toast(`Deleted “${name}”`, 'Undo', () => { if (change((d) => { const q = byId(id, d); if (q) q.deletedUtc = null; })) renderPrompts(); });
});
document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') flushEditor(); });
window.addEventListener('pagehide', flushEditor);

$('search').addEventListener('input', renderPrompts);
$('newPrompt').addEventListener('click', () => go('#/prompt/new'));

// ---- import / export (the desktop launcher's format: r4n-prompts, version 1)

function exportFile() {
  const prompts = orderPrompts(live()).map((p) => ({ id: p.id, title: p.title, body: p.body, pinned: p.pinned, createdUtc: p.createdUtc, editedUtc: p.editedUtc }));
  return { format: 'r4n-prompts', version: 1, exportedUtc: nowIso(), prompts };
}
async function saveFile(text, name, type) {
  const blob = new Blob([text], { type }), file = new File([blob], name, { type });
  if (navigator.canShare && navigator.canShare({ files: [file] })) {
    try { await navigator.share({ files: [file], title: '4 Audio prompts' }); return true; }
    catch (e) { if (e && e.name === 'AbortError') return false; }
  }
  const url = URL.createObjectURL(blob);
  const a = el('a', { href: url, download: name }); document.body.append(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
  return true;
}
async function doExport() {
  flushEditor();
  const n = live().length;
  if (!n) { toast('There are no prompts to export.'); return; }
  if (await saveFile(JSON.stringify(exportFile(), null, 2), `4audio-prompts-${new Date().toISOString().slice(0, 10)}.json`, 'application/json')) toast(`Exported ${plural(n, 'prompt')}`);
}

/** Validates the whole file first, then applies it at once. Identical prompts are skipped; a prompt with a known id
 * but different content is kept as a separate copy (nothing is overwritten), as on the desktop. */
function importText(text) {
  let file;
  try { file = JSON.parse(text); } catch { throw new Error('This is not a 4 Audio prompt export.'); }
  if (!file || file.format !== 'r4n-prompts' || !Array.isArray(file.prompts)) throw new Error('This is not a 4 Audio prompt export.');
  if (!(file.version >= 1)) throw new Error('This is not a 4 Audio prompt export.');
  if (file.version > 1) throw new Error(`Prompt export version ${file.version} is newer than this page understands.`);
  if (file.prompts.length > 100_000) throw new Error('The file holds too many prompts.');
  let added = 0, skipped = 0, copies = 0, rejected = 0;
  const saved = change((d) => {
  const next = d.prompts;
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
  });
  if (!saved) throw new Error('Nothing was imported: the prompts could not be saved in this browser.');
  return { added, skipped, copies, rejected };
}
$('importFile').addEventListener('change', async (e) => {
  const f = e.target.files && e.target.files[0];
  e.target.value = '';
  if (!f) return;
  try {
    const r = importText(await f.text());
    const parts = [`${plural(r.added, 'prompt')} added`];
    if (r.copies) parts.push(`${r.copies} kept as copies`);
    if (r.skipped) parts.push(`${r.skipped} already here`);
    if (r.rejected) parts.push(`${r.rejected} unreadable`);
    toast(parts.join(' · '));
    renderPrompts();
  } catch (err) {
    toast(err.message || 'The file could not be read.');
  }
});

// ---- menu sheet

function openSheet() { $('sheet').hidden = false; }
$('sheet').addEventListener('click', (e) => {
  const act = e.target.dataset && e.target.dataset.act;
  if (e.target === $('sheet') || act === 'close') $('sheet').hidden = true;
  if (act === 'import') { $('sheet').hidden = true; $('importFile').click(); }
  if (act === 'export') { $('sheet').hidden = true; doExport(); }
});

// ---------------------------------------------------------------------------------------------- updates

let cat = load(KEY.catalog, null);      // { feed, meta, orbs, checkedUtc }
if (!cat || !validFeed(cat.feed)) cat = null;
const plain = (v) => (v && typeof v === 'object' && !Array.isArray(v) ? v : {});
let mine = plain(load(KEY.mine, {}));          // productId -> version the producer says they have, or 'none'
let checking = null;

const products = () => (cat && cat.feed && Array.isArray(cat.feed.products) ? cat.feed.products : []);
function releasesOf(p) { return (Array.isArray(p.releases) ? p.releases : []).filter((r) => parseVer(r.version)).sort((a, b) => cmpVer(b.version, a.version)); }
/** Latest is the highest published version by semantic-version precedence, whatever its channel. */
function latestOf(p) { return releasesOf(p)[0] || null; }
function hasUpdate(p) {
  const have = mine[p.productId], l = latestOf(p);
  return !!(l && have && parseVer(have) && cmpVer(l.version, have) > 0);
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
  return f && f.schema === 1 && Array.isArray(f.products) && Number.isSafeInteger(f.sequence)
    && f.products.every((p) => p && typeof p.productId === 'string' && typeof p.displayName === 'string' && Array.isArray(p.releases));
}

async function check() {
  if (checking) return checking;           // joins a check already running
  const btn = $('checkBtn');
  btn.disabled = true; btn.textContent = 'Checking…';
  setStatus('Checking the catalog…');
  document.body.classList.add('checking');
  checking = (async () => {
    if (!navigator.onLine) throw Object.assign(new Error('offline'), { why: 'You are offline.' });
    const ctl = new AbortController(); const timer = setTimeout(() => ctl.abort(), 20_000);
    try {
      const [fr, mr, or] = await Promise.all([
        fetch('feed.json', { cache: 'no-store', signal: ctl.signal }),
        fetch('catalog-meta.json', { cache: 'no-store', signal: ctl.signal }).catch(() => null),
        fetch('orbs.json', { cache: 'no-store', signal: ctl.signal }).catch(() => null),
      ]);
      if (fr.status === 404) throw Object.assign(new Error('404'), { why: 'The catalog has not been published for the phone yet.' });
      if (!fr.ok) throw Object.assign(new Error(String(fr.status)), { why: `The catalog could not be read (HTTP ${fr.status}).` });
      const feed = await fr.json().catch(() => null);
      if (!validFeed(feed)) throw Object.assign(new Error('bad'), { why: 'The catalog copy is not readable.' });
      const meta = mr && mr.ok ? await mr.json().catch(() => null) : null;
      const orbs = or && or.ok ? await or.json().catch(() => null) : null;
      return { feed, meta, orbs: orbs && orbs.schema === 1 ? plain(orbs.orbs) : plain(cat && cat.orbs) };
    } catch (e) {
      if (e.name === 'AbortError') e.why = 'The catalog did not answer in time.';
      else if (!e.why) e.why = 'The catalog could not be reached.';
      throw e;
    } finally { clearTimeout(timer); }
  })();
  try {
    const { feed, meta, orbs } = await checking;
    const t = nowIso();
    if (cat && cat.feed && feed.sequence < cat.feed.sequence) {
      cat.checkedUtc = t; store(KEY.catalog, cat);
      setStatus(`Checked ${ago(t)} · the server copy is older than the one on this phone; keeping yours.`, 'err');
    } else {
      const before = cat ? Object.fromEntries(products().map((p) => [p.productId, latestOf(p) && latestOf(p).version])) : null;
      cat = { feed, meta, orbs, checkedUtc: t };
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
    document.body.classList.remove('checking');
    renderUpdates(true);
    library.render();
    if (tabView === 'library' || tabView === 'all') toast($('checkStatus').textContent);
    if (tabView === 'all') library.renderAll();
    if (tabView === 'product') renderProduct(decode(location.hash.split('/')[2] || ''));
  }
}
let statusKeep = false;
function setStatus(text, kind = '') { const s = $('checkStatus'); s.textContent = text; s.className = 'status ' + kind; statusKeep = true; }
$('checkBtn').addEventListener('click', check);

function renderUpdates(fromCheck) {
  if (!fromCheck && !statusKeep) {
    const s = $('checkStatus'); s.className = 'status'; s.textContent = cat ? `Last checked ${ago(cat.checkedUtc)}` + (updateCount() ? ` · ${plural(updateCount(), 'update')} for you` : '') : 'Not checked on this phone yet.';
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
    return el('li', {}, el('button', { class: 'card' + (upd ? ' has-update' : ''), onclick: () => go(`#/product/${encodeURIComponent(p.productId)}`, false, 'updates') },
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
    foot.push('Install and update on the PC with the 4 Audio Launcher.');
  } else if (!checking) foot.push('Tap Check for updates to read the catalog.');
  foot.push(`4 Audio Launcher ${data.version}.`);
  $('catalogFoot').textContent = foot.join(' ');
  const n = updateCount();
  $('updBadge').hidden = !n; $('updBadge').textContent = n;
}

function renderProduct(id) {
  const p = products().find((x) => x.productId === id);
  const v = $('view-product');
  if (!p) {                                             // before the first check: what came with this page
    const k = !products().length && data.known.find((x) => x.id === id);
    if (!k) return false;
    v.replaceChildren(...[library.hero(id), el('h2', {}, k.name), el('p', { class: 'purpose' }, k.purpose), el('p', { class: 'hint' }, 'Its versions appear here after the first check for updates.'),
      el('button', { class: 'btn primary wide', onclick: check }, 'Check for updates')].filter(Boolean));
    return true;
  }
  const rels = releasesOf(p), l = rels[0], pr = p.presentation || {};
  const have = mine[p.productId] || '';
  const sel = el('select', { 'aria-label': `The version of ${p.displayName} you have`, onchange: (e) => {
    if (e.target.value) mine[p.productId] = e.target.value; else delete mine[p.productId];
    store(KEY.mine, mine); renderProduct(id); renderUpdates();
  } },
  el('option', { value: '' }, 'Not set'),
  el('option', { value: 'none', selected: have === 'none' }, 'Not installed'),
  rels.map((r) => el('option', { value: r.version, selected: have === r.version }, r.version + (r.channel && r.channel !== 'stable' ? ` (${r.channel})` : ''))),
  have && have !== 'none' && !rels.some((r) => r.version === have) ? el('option', { value: have, selected: true }, have) : null);
  const shots = (Array.isArray(pr.gallery) ? pr.gallery : []).map((g) => ({ ...g, a: pr.assets && pr.assets[g.assetId] }))
    .filter((g) => g.a && /^https:\/\/raw\.githubusercontent\.com\//.test(g.a.path || '')).map((g) => ({ src: g.a.path, width: g.a.width, height: g.a.height, title: g.title || p.displayName, caption: g.caption, alt: g.alt }));
  const status = !l ? null : !have ? 'Set the version you have to see if it needs an update.'
    : have === 'none' ? 'Not installed. Install it on the PC with the 4 Audio Launcher.'
    : hasUpdate(p) ? `Update to ${l.version} on the PC with the 4 Audio Launcher.`
    : cmpVer(have, l.version) > 0 ? 'Newer than the latest published version (a local build).' : 'Up to date.';
  v.replaceChildren(...[
    library.hero(id),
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
    shots.length ? [el('h3', {}, 'Pictures'), library.gallery(shots)] : null,
    rels.length > 1 ? [el('h3', {}, 'Versions'), el('ul', { class: 'hist' }, rels.map((r) => el('li', {}, el('b', {}, r.version, ' ', chan(r)), dateText(r.publishedUtc))))] : null,
  ].flat(Infinity).filter(Boolean));
  return true;
}

// ---------------------------------------------------------------------------------------------- the Library

const prefs = plain(load(KEY.view, {}));               // { tab, stage: the page of the Library that was open last }
const savePrefs = () => { try { localStorage.setItem(KEY.view, JSON.stringify(prefs)); } catch { /* only looks */ } };
const map = readMap(data.map);
const library = makeLibrary({
  el, go: (...a) => go(...a), toast, copyText, data, map, prefs, savePrefs, products,
  base: new URL('./', location.href.split('#')[0]).href,
  derived: () => plain(cat && cat.orbs),
  /** What this phone knows about a plug-in: a sentence, a short form, and whether an update is out for it. */
  state(id) {
    const p = products().find((x) => x.productId === id), l = p && latestOf(p), have = mine[id], update = !!p && hasUpdate(p);
    if (!l) return products().length ? { text: 'Nothing published yet.', short: 'Nothing published yet', update } : { text: 'Its latest version appears after the first check.', short: 'Not checked yet', update };
    const text = update ? `You have ${have}. Version ${l.version} is ready on your PC.` : !have || have === 'none' ? `Latest version ${l.version}.`
      : cmpVer(have, l.version) > 0 ? `You have ${have}, newer than the latest, ${l.version}.` : `You have the latest, ${have}.`;
    return { text, short: update ? `${have} → ${l.version}` : `Latest ${l.version}`, update };
  },
  /** The address of the bottom tab an application has. */
  tabOf: (id) => { const a = Object.keys(APPS).find((k) => APPS[k] === id); return a ? HOME[a] : null; },
  links: () => plain(load(KEY.links, {})),
  saveLink(id, url) { const l = plain(load(KEY.links, {})); if (url) l[id] = url; else delete l[id]; return store(KEY.links, l); },
});

// ---------------------------------------------------------------------------------------------- navigation

const HOME = { library: '#/library', prompts: '#/prompts', gallery: '#/gallery', sample: '#/sample', updates: '#/updates' };
const APPS = { gallery: 'tool.audio-gallery', sample: 'tool.sample' };       // applications of ours with a tab of their own

/** Shows an application in its own frame, below nothing and above the menu. It is on this origin too (the page's rules
 *  allow no other), so it finds what it has stored. Its frame stays: work goes on while another tab is open. */
const frames = {};
function showApp(tab) {
  const box = $('apps'); box.hidden = !tab; document.body.classList.toggle('in-app', !!tab);
  for (const [k, f] of Object.entries(frames)) f.hidden = k !== tab;
  if (!tab || frames[tab]) return;
  const t = map.tools.find((x) => x.id === APPS[tab]), path = new URL(t.destination).pathname;
  const note = el('div', { class: 'no-app', role: 'status' }), page = frames[tab] = el('div', { class: 'app-page' }, note);
  const open = () => {
    const f = el('iframe', { title: t.name, src: path });
    note.hidden = false; note.replaceChildren(el('p', {}, `Opening ${t.name}…`));
    f.addEventListener('load', () => {
      let there = false; try { there = f.contentWindow.location.pathname.startsWith(path); } catch { /* the browser's own error page */ }
      if (there) { f.classList.add('ready'); note.hidden = true; return; }
      f.remove(); note.replaceChildren(el('p', {}, `${t.name} could not be opened. Check the connection and try again.`), el('button', { class: 'btn', onclick: open }, 'Try again'));
    });
    page.append(f);
  };
  box.append(page); open();
}
let tabView = null, at = null;                         // the visible view, and the address it was drawn for
history.scrollRestoration = 'manual';

/** History entries carry the tab they came from, how deep they are, and where the page was scrolled. */
const state = () => plain(history.state);
let scrollTimer;
const remember = () => { clearTimeout(scrollTimer); if (location.hash === at) history.replaceState({ ...state(), y: Math.round(scrollY) }, ''); };
window.addEventListener('scroll', () => { clearTimeout(scrollTimer); scrollTimer = setTimeout(remember, 250); }, { passive: true });

function go(hash, replace, tab) {
  if (!leaveEditor(hash)) return;
  const s = state();
  if (replace) history.replaceState({ ...s, y: 0, tab: tab || s.tab }, '', hash);
  else { remember(); history.pushState({ depth: (s.depth || 0) + 1, tab: tab || s.tab }, '', hash); }
  route();
}
/** A prompt that cannot be saved stays open, so nothing is lost by moving on. */
function leaveEditor(hash) {
  if (!ed || hash === `#/prompt/${ed.id}`) return true;
  if (!flushEditor()) { toast('Not saved: this phone is out of storage. Copy the text before you leave.', 'Leave anyway', () => { ed = null; go(hash); }); return false; }
  ed = null; return true;
}
const back = (tab) => (state().depth ? history.back() : go(HOME[tab], true));
const topButtons = (...list) => $('topActions').replaceChildren(...list);
const icon = (d) => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'), p = document.createElementNS(s.namespaceURI, 'path'); s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('aria-hidden', 'true'); p.setAttribute('d', d); s.append(p); return s; };
const backBtn = (tab) => el('button', { class: 'icon-btn', 'aria-label': 'Back', onclick: () => back(tab) }, '‹');

function route() {
  if (!location.hash) history.replaceState({ ...state(), depth: 0 }, '', HOME[prefs.tab] || HOME.library);
  let h = location.hash;
  if (!leaveEditor(h)) { history.pushState({ ...state(), depth: (state().depth || 0) + 1 }, '', `#/prompt/${encodeURIComponent(ed.id)}`); at = location.hash; return; }
  let [, view, arg] = /^#\/([a-z]+)(?:\/(.*))?$/s.exec(h) || [, 'prompts', ''];
  arg = decode(arg || '');
  const other = (hash) => { history.replaceState({ ...state(), y: 0 }, '', hash); route(); };
  let title = '', tab = view, actions = [];
  library.closeViewer(); $('sheet').hidden = true;

  if (view === 'prompt') {
    if (arg === null || !openEditor(arg)) return other(HOME.prompts);
    if (arg === 'new') history.replaceState(state(), '', `#/prompt/${ed.id}`);
    title = 'Prompt'; tab = 'prompts';
    actions = [el('button', { class: 'icon-btn text', onclick: () => back('prompts') }, 'Done')];
  } else if (view === 'product') {
    if (arg === null || !renderProduct(arg)) return other(HOME.updates);
    title = (products().find((x) => x.productId === arg) || { displayName: data.known.find((x) => x.id === arg)?.name }).displayName; tab = state().tab === 'library' ? 'library' : 'updates'; actions = [backBtn(tab)];
  } else if (view === 'tool') {
    const t = arg !== null && library.renderTool(arg);
    if (!t) return other(HOME.library);
    title = t.name; tab = 'library'; actions = [backBtn(tab)];
  } else if (APPS[view]) { title = map.tools.find((x) => x.id === APPS[view]).name;
  } else if (view === 'updates') { title = 'Updates'; if (!checking) statusKeep = false; }
  else if (view === 'library') {
    title = 'Library'; if (!checking) statusKeep = false; library.render();
    actions = [el('button', { class: 'icon-btn', 'aria-label': 'Search and list', onclick: () => go('#/all', false, 'library') }, icon('M10.5 4a6.5 6.5 0 1 1 0 13a6.5 6.5 0 0 1 0-13z M15.5 15.5L20 20')),
      el('button', { class: 'icon-btn check-icon', 'aria-label': 'Check for updates', onclick: check }, icon('M20 12a8 8 0 1 1-2.3-5.6 M20 4v5h-5'))];
  } else if (view === 'all') {
    title = 'All'; tab = 'library'; library.renderAll(); actions = [backBtn('library')];
  } else {
    view = tab = 'prompts'; title = 'Prompts'; db = read(); renderPrompts();
    actions = [el('button', { class: 'icon-btn', 'aria-label': 'Import and export', onclick: openSheet }, '⋯')];
  }
  const moved = tabView !== null && at !== location.hash;
  tabView = view; at = location.hash;
  for (const s of document.querySelectorAll('.view')) s.hidden = s.id !== `view-${view === 'prompt' ? 'editor' : view}`;
  showApp(APPS[view] ? view : null);
  document.body.classList.toggle('on-stage', view === 'library');
  for (const t of document.querySelectorAll('.tab')) if (t.dataset.tab === tab) t.setAttribute('aria-current', 'page'); else t.removeAttribute('aria-current');
  $('title').textContent = title; document.title = view === 'library' ? '4 Audio Launcher' : `${title} - 4 Audio Launcher`;
  topButtons(...actions);
  if (view === 'updates') renderUpdates();
  if (HOME[view] && prefs.tab !== view) { prefs.tab = view; savePrefs(); }
  if (view === 'library') library.show(); else library.hide();
  window.scrollTo(0, state().y || 0);
  if (view === 'prompt') { if (ed.draft) setTimeout(() => $('edTitle').focus(), 50); }
  else if (moved) {                                      // the button or row that was used, else the heading of the new page
    const from = lastOpened && (view === 'library' ? $('stage').querySelector(`[data-id="${CSS.escape(lastOpened)}"] .details`) : view === 'all' ? $('allList').querySelector(`[data-id="${CSS.escape(lastOpened)}"]`) : null);
    (from || $('title')).focus({ preventScroll: true });
  }
  if (view === 'product' || view === 'tool') lastOpened = arg;
}
let lastOpened = null;
for (const t of document.querySelectorAll('.tab')) t.addEventListener('click', () => { lastOpened = null; if (location.hash === HOME[t.dataset.tab]) window.scrollTo(0, 0); else go(HOME[t.dataset.tab], false, t.dataset.tab); });
window.addEventListener('popstate', route);
window.addEventListener('hashchange', () => { if (location.hash !== at) route(); });
window.addEventListener('storage', (e) => {              // another tab changed something
  if (e.key === KEY.prompts || e.key === null) {
    const was = dirty(); db = read();
    if (ed && !ed.draft && !was) { const p = byId(ed.id); if (p && !p.deletedUtc) { ed.was = { ...p }; fillEditor(); } else if (db.state === 'ok') { ed = null; go('#/prompts', true); toast('This prompt was deleted in another tab.'); } }
    if (tabView === 'prompts') renderPrompts();
  }
  if (e.key === KEY.mine || e.key === KEY.catalog) {
    mine = plain(load(KEY.mine, {})); const c = load(KEY.catalog, null); if (c && validFeed(c.feed)) cat = c;
    renderUpdates();
    library.render(); if (tabView === 'all') library.renderAll();
  }
});

route();
renderUpdates();
// a check on open when the last one is older than 30 minutes, as on the desktop
if (!cat || !(Date.now() - Date.parse(cat.checkedUtc) <= 30 * 60e3)) check();

// ---------------------------------------------------------------------------------------------- a new version of this page

// The open page keeps running the version it started with. Reloading is the producer's decision, after the open
// prompt is saved; other open tabs save theirs and follow.
if ('serviceWorker' in navigator && window.isSecureContext) {
  const sw = navigator.serviceWorker, had = !!sw.controller;
  const offer = (w) => { $('fresh').hidden = false; $('freshGo').onclick = () => { if (flushEditor()) handOver(w); }; };
  /** The browser may keep the old version while it still answers a request, so it is asked again until it hands over. */
  let asks = 0, asking;
  const handOver = (w) => {
    clearTimeout(asking); w.postMessage('use-new-version'); window.asks = ++asks;
    $('freshGo').textContent = 'Reloading…';
    if (asks < 8) { asking = setTimeout(handOver, 1500, w); return; }
    asks = 0; $('freshGo').textContent = 'Reload'; toast('The new version could not start yet. Close this page everywhere and open it again.');
  };
  sw.register('sw.js', { updateViaCache: 'none' }).then((r) => {
    const watch = (w) => w && w.addEventListener('statechange', () => { if (w.state === 'installed' && sw.controller) offer(w); });
    if (r.waiting && sw.controller) offer(r.waiting);
    watch(r.installing);                              // another tab may have started it
    r.addEventListener('updatefound', () => watch(r.installing));
  }).catch(() => {});
  sw.ready.then((r) => { if (!(navigator.connection && navigator.connection.saveData)) setTimeout(() => r.active.postMessage('keep-pictures'), 6000); }).catch(() => {});
  let going = false;
  const reload = () => { if (!going && flushEditor()) { going = true; location.reload(); } };
  sw.addEventListener('controllerchange', () => {
    if (!had) return;
    // another tab chose the new version: an application that is open here may be playing or in use, so it asks first
    if (!asks && Object.keys(frames).length) { $('fresh').hidden = false; $('freshGo').onclick = reload; } else reload();
  });
}
if (navigator.storage && navigator.storage.persist) navigator.storage.persist().catch(() => {});
