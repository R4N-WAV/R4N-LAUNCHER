/* The rules of the phone launcher, without a page: versions, the prompt library as data, the Library's order and grid,
 * and addresses. The same numbers and outcomes as R4N.Launcher.Core on the desktop. Tests: tests/web/core.test.mjs. */

// ---- versions (SemVer 2.0). Invalid data is unknown (null), never zero.

const ID = '(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)';
const SEMVER = new RegExp(`^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(?:-(${ID}(?:\\.${ID})*))?(?:\\+[0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*)?$`);

export function parseVer(v) {
  if (typeof v !== 'string' || v.length > 128) return null;
  const m = SEMVER.exec(v);
  if (!m) return null;
  const n = [+m[1], +m[2], +m[3]];
  return n.some((x) => x > 2147483647) ? null : { n, pre: m[4] ? m[4].split('.') : [] };
}
const order = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
/** Precedence: a pre-release sorts below its release, build metadata is ignored. Numbers in pre-releases are compared
 * as digits, so very long ones are not rounded. */
export function cmpVer(a, b) {
  const x = parseVer(a), y = parseVer(b);
  if (!x || !y) return x ? 1 : y ? -1 : 0;
  for (let i = 0; i < 3; i++) if (x.n[i] !== y.n[i]) return order(x.n[i], y.n[i]);
  if (!x.pre.length || !y.pre.length) return Math.sign(y.pre.length ? 1 : x.pre.length ? -1 : 0);
  for (let i = 0; i < Math.max(x.pre.length, y.pre.length); i++) {
    const p = x.pre[i], q = y.pre[i];
    if (p === undefined) return -1;
    if (q === undefined) return 1;
    const pn = /^[0-9]+$/.test(p), qn = /^[0-9]+$/.test(q);
    const c = pn && qn ? order(p.length, q.length) || order(p, q) : pn !== qn ? (pn ? -1 : 1) : order(p, q);
    if (c) return c;
  }
  return 0;
}

// ---- prompts as stored

const isPrompt = (p) => !!p && typeof p.id === 'string' && typeof p.title === 'string' && typeof p.body === 'string' && typeof p.editedUtc === 'string';

/** Reads the stored library. state: 'new' (nothing stored), 'ok', or why it must not be written over ('damaged',
 * 'newer'). Entries that cannot be shown are kept aside in `odd` and written back untouched. */
export function readPrompts(raw) {
  if (raw === null || raw === undefined) return { state: 'new', prompts: [], odd: [], rest: {} };
  let v;
  try { v = JSON.parse(raw); } catch { return { state: 'damaged', prompts: [], odd: [], rest: {} }; }
  if (v && typeof v.schema === 'number' && v.schema > 1) return { state: 'newer', prompts: [], odd: [], rest: {} };
  if (!v || v.schema !== 1 || !Array.isArray(v.prompts)) return { state: 'damaged', prompts: [], odd: [], rest: {} };
  const { schema, prompts, ...rest } = v;
  return { state: 'ok', prompts: prompts.filter(isPrompt), odd: prompts.filter((p) => !isPrompt(p)), rest };
}
export const writePrompts = (db) => JSON.stringify({ ...db.rest, schema: 1, prompts: [...db.prompts, ...db.odd] });

export function orderPrompts(list) {
  return list.slice().sort((a, b) => (!!b.pinned - !!a.pinned) || order(b.editedUtc, a.editedUtc) || order(a.id, b.id));
}

/** A text field turns every line ending into \n. */
export const asField = (s) => s.replace(/\r\n?/g, '\n');
/** The edited text with the original's own line endings: untouched lines keep theirs, new ones take the usual one. */
export function keepEndings(original, edited) {
  if (!original.includes('\r')) return edited;
  if (asField(original) === edited) return original;
  const map = [];                                         // position in the field text -> position in the original
  for (let i = 0; i < original.length; i++) { map.push(i); if (original[i] === '\r' && original[i + 1] === '\n') i++; }
  map.push(original.length);
  const was = asField(original), n = Math.min(was.length, edited.length);
  let a = 0; while (a < n && was[a] === edited[a]) a++;
  let z = 0; while (z < n - a && was[was.length - 1 - z] === edited[edited.length - 1 - z]) z++;
  const count = (re) => (original.match(re) || []).length;
  const crlf = count(/\r\n/g), cr = count(/\r(?!\n)/g), lf = count(/(?<!\r)\n/g);
  const nl = crlf >= cr && crlf >= lf ? '\r\n' : lf >= cr ? '\n' : '\r';
  const out = original.slice(0, map[a]) + edited.slice(a, edited.length - z).replace(/\n/g, nl) + original.slice(map[was.length - z]);
  return asField(out) === edited ? out : edited.replace(/\n/g, nl);   // a lone \r met a \n where the parts join
}

// ---- the Library

export const OTHER = { id: 'other', title: 'Other plugins' };
const key = (s) => String(s || '').normalize('NFC').toLowerCase();

/** Never throws: with a malformed map everything is under "Other plugins". */
export function readMap(m) {
  const sections = (m && m.schema === 1 && Array.isArray(m.sections) ? m.sections : []).filter((s) => s && s.id && s.title);
  const known = new Set(sections.map((s) => s.id));
  const groups = Object.fromEntries(Object.entries((m && m.groups) || {}).filter(([, g]) => known.has(g)));
  const tools = [];
  for (const t of (m && Array.isArray(m.tools) ? m.tools : [])) {
    if (!t || typeof t.id !== 'string' || !t.id.startsWith('tool.') || !t.name || !known.has(t.section) || groups[t.id] || tools.some((x) => x.id === t.id)) continue;
    tools.push({ ...t, callouts: t.callouts || [], gallery: (t.gallery || []).filter((g) => g && safePath(g.file)), destination: t.destination && !linkProblem(t.destination) ? t.destination : null });
  }
  return { sections, groups, tools, heroes: (m && m.heroes) || {} };
}
const safePath = (p) => typeof p === 'string' && p.length > 0 && !p.startsWith('/') && !/\.\.|\\|:/.test(p);

/** The picture in a product's ball: made from the very screenshot its page shows when there is one, else the last good
 * one of the same product, else null (clear glass with a label). */
export function pictureOf(id, page, map, packaged, derived) {
  const want = ((map.heroes || {})[id] || {}).asset, gallery = (page && page.gallery) || [];
  const shot = gallery.find((g) => want && (g.assetId === want || g.id === want)) || gallery[0];
  const source = shot && page.assets && page.assets[shot.assetId] && page.assets[shot.assetId].sha256;
  const a = (derived || {})[id], b = packaged[id], ok = (e) => !!(e && e.files && e.files[256] && e.files[512] && safePath(e.files[256].path) && safePath(e.files[512].path));
  return [a, b].find((e) => ok(e) && e.source === source) || [b, a].find(ok) || null;
}

/** entries: { id, name, section, text: [] }. Search first, then the fixed section order and names; one entry per id. */
export function project(map, entries, search) {
  const titles = Object.fromEntries([...map.sections, OTHER].map((s) => [s.id, s.title]));
  const q = key(search).trim(), seen = new Set(), kept = [];
  for (const e of entries) {
    if (seen.has(e.id)) continue;
    seen.add(e.id);
    const section = titles[e.section] ? e.section : OTHER.id;
    if (q && ![e.name, titles[section], ...(e.text || [])].some((t) => key(t).includes(q))) continue;
    kept.push({ ...e, section });
  }
  kept.sort((a, b) => order(key(a.name), key(b.name)) || order(a.id, b.id));
  return [...map.sections, OTHER].map((s) => ({ ...s, items: kept.filter((k) => k.section === s.id) })).filter((s) => s.items.length);
}

/** The sphere grid for an available width. */
export function orbLayout(w) {
  if (!Number.isFinite(w) || w < 0) w = 0;
  const g = w < 600 ? 16 : 28, m = w < 600 ? 128 : 200, a = Math.max(0, w - 2 * g);
  const n = Math.min(6, Math.max(1, Math.floor((a + g) / (m + g))));
  return { gap: g, columns: n, cell: Math.max(44, Math.min(264, Math.floor((a - (n - 1) * g) / n))) };
}

/** A value that eases to a target and can turn around at any moment from where it is. */
export class Glide {
  constructor(v) { this.from = this.to = v; this.start = this.ms = 0; }
  at(t) { if (this.ms <= 0) return this.to; const u = Math.min(1, Math.max(0, (t - this.start) / this.ms)); return this.from + (this.to - this.from) * (1 - (1 - u) ** 3); }
  moving(t) { return this.ms > 0 && this.from !== this.to && t - this.start < this.ms; }
  go(to, t, ms) { if (to === this.to) return; this.from = this.at(t); this.to = to; this.start = t; this.ms = ms; }
  set(v) { this.from = this.to = v; this.ms = 0; }
}

// ---- addresses

/** What is wrong with the address of an application, or null when it may be opened. */
export function linkProblem(text) {
  if (typeof text !== 'string' || !text || text.length > 512) return 'the address is empty or too long';
  if (/[^!-~]|\\/.test(text)) return 'the address contains characters that are not allowed';
  let u; try { u = new URL(text); } catch { return 'the address must start with https://'; }
  if (u.protocol !== 'https:') return 'the address must start with https://';
  if (u.username || u.password || text.includes('@')) return 'the address must not contain a user name or password';
  if (u.port) return 'the address must not name a port';
  if (/[?#]/.test(text)) return 'the address must not carry a query or fragment';
  if (!u.hostname.includes('.') || u.hostname.endsWith('.') || /^[0-9.]+$/.test(u.hostname)) return 'the address needs a full host name';
  return u.href === text ? null : 'the address is not in its normal form';
}

/** decodeURIComponent for a route: null instead of an exception for a broken escape. */
export function decode(s) { try { return decodeURIComponent(s); } catch { return null; } }
