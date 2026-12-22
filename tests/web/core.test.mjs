// node --test tests/web/core.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import * as C from '../../web/core.js';

const map = C.readMap(JSON.parse(readFileSync(new URL('../../library/library.json', import.meta.url))));

test('versions: strict, exact, ordered', () => {
  for (const bad of ['1.0.0-beta..2', '1.0', '01.0.0', '1.0.0-01', '1.0.0-', 'v1.0.0', ' 1.0.0', '1.0.0\n', '2147483648.0.0', '1.0.0-' + 'a'.repeat(130), '1.0.0-ä', '', null, 1]) assert.equal(C.parseVer(bad), null, String(bad));
  const up = ['1.0.0-1', '1.0.0-2', '1.0.0-alpha', '1.0.0-alpha.1', '1.0.0-alpha.beta', '1.0.0-beta', '1.0.0-beta.2', '1.0.0-beta.10', '1.0.0-beta.9007199254740992', '1.0.0-beta.9007199254740993', '1.0.0-rc.1', '1.0.0', '1.0.1', '1.10.0', '2.0.0-beta.1', '2.0.0'];
  for (let i = 0; i < up.length; i++) for (let j = 0; j < up.length; j++) assert.equal(C.cmpVer(up[i], up[j]), Math.sign(i - j), `${up[i]} ? ${up[j]}`);
  assert.equal(C.cmpVer('1.0.0+a', '1.0.0+b'), 0);
  assert.equal(C.cmpVer('rubbish', '0.0.1'), -1);
});

test('stored prompts: damaged or newer data is never taken for an empty library', () => {
  assert.equal(C.readPrompts(null).state, 'new');
  for (const raw of ['', '{', 'null', '[]', '{"schema":1}', '{"prompts":[]}']) assert.equal(C.readPrompts(raw).state, 'damaged', raw);
  assert.equal(C.readPrompts('{"schema":2,"prompts":[]}').state, 'newer');
  const p = { id: 'a', title: '', body: 'x\r\n', pinned: false, editedUtc: '2026-01-01T00:00:00.000Z', later: 1 };
  const db = C.readPrompts(JSON.stringify({ schema: 1, prompts: [p, { id: 5 }, null], future: 'kept' }));
  assert.deepEqual([db.state, db.prompts.length, db.odd.length], ['ok', 1, 2]);
  assert.deepEqual(JSON.parse(C.writePrompts(db)), { schema: 1, prompts: [p, { id: 5 }, null], future: 'kept' });
});

test('prompt order: pinned, newest, id', () => {
  const p = (id, pinned, editedUtc) => ({ id, pinned, editedUtc });
  assert.deepEqual(C.orderPrompts([p('b', false, '2'), p('a', false, '2'), p('c', false, '3'), p('d', true, '1')]).map((x) => x.id), ['d', 'c', 'a', 'b']);
});

test('line endings survive opening and editing', () => {
  const o = 'one\r\ntwo\nthree\rfour\r\n';
  assert.equal(C.keepEndings(o, C.asField(o)), o);
  assert.equal(C.keepEndings(o, 'one\ntwo!\nthree\nfour\n'), 'one\r\ntwo!\nthree\rfour\r\n');
  assert.equal(C.keepEndings('a\r\nb\r\n', 'a\nnew\nb\n'), 'a\r\nnew\r\nb\r\n');
  assert.equal(C.keepEndings('a\r\nb', ''), '');
  assert.equal(C.keepEndings('a\nb', 'a\nc\n'), 'a\nc\n');
  for (let i = 0; i < 3000; i++) {                       // whatever is typed, the field shows it back unchanged
    const r = (n) => Array.from({ length: Math.random() * n | 0 }, () => ['a', 'b', '\r\n', '\n', '\r', '\u{1F3B9}'][Math.random() * 6 | 0]).join('');
    const a = r(12), b = C.asField(r(12));
    assert.equal(C.asField(C.keepEndings(a, b)), b, JSON.stringify([a, b]));
  }
});

test('the Library: 4, 3, 4 and 4, unknown and duplicate entries, search', () => {
  const plugins = Object.keys(map.groups).map((id) => ({ id, name: id.slice(4), section: map.groups[id] }));
  const tools = map.tools.map((t) => ({ id: t.id, name: t.name, section: t.section, text: [t.purpose] }));
  const all = C.project(map, [...plugins, ...tools], '');
  assert.deepEqual(all.map((s) => [s.title, s.items.length]), [['Mixing', 4], ['Instrument', 3], ['Effect', 4], ['Tools & Applications', 4]]);
  assert.deepEqual(all[3].items.map((i) => i.name), ['Arai', 'atelier', 'Audio Gallery', 'SAMPLE']);
  const odd = C.project(map, [...plugins, { id: 'r4n.new', name: 'New', section: undefined }, { id: 'r4n.cry', name: 'Twice', section: 'effect' }], '');
  assert.deepEqual(odd.at(-1).items.map((i) => i.id), ['r4n.new']);
  assert.equal(odd.flatMap((s) => s.items).filter((i) => i.id === 'r4n.cry').length, 1);
  assert.deepEqual(C.project(map, plugins, ' MIX ').map((s) => s.id), ['mixing']);
  assert.deepEqual(C.project(map, tools, 'bounces').flatMap((s) => s.items).map((i) => i.id), ['tool.audio-gallery']);
  assert.equal(C.project(C.readMap(null), plugins, '')[0].title, 'Other plugins');
});

test('the grid', () => {
  assert.deepEqual([320, 390, 768, 1200].map((w) => { const l = C.orbLayout(w); return [l.columns, l.cell]; }), [[2, 136], [2, 171], [3, 218], [5, 206]]);
  for (let w = 0; w < 2600; w++) { const l = C.orbLayout(w); if (w >= 100) assert.ok(l.columns * l.cell + (l.columns - 1) * l.gap <= w - 2 * l.gap); }
});

test('addresses', () => {
  for (const t of map.tools) if (t.destination) assert.equal(C.linkProblem(t.destination), null);
  assert.equal(map.tools.find((t) => t.id === 'tool.arai').destination, null);
  for (const bad of ['http://a.example/', 'javascript:alert(1)', 'https://u:p@a.example/', 'https://a.example@evil.example/', 'https://a.example:8443/', 'https://a.example/?t=1', 'https://a.example/#x', 'https://localhost/', 'https://127.0.0.1/', 'https://a.example', 'https://A.example/', 'https://a.example\\x', 'https://a.example/a b', 'https://a.example/x/../y', ''])
    assert.notEqual(C.linkProblem(bad), null, bad);
  assert.equal(C.decode('%E0%A4%A'), null);
});

test('a glide turns around from where it is', () => {
  const g = new C.Glide(0); g.go(1, 0, 100); const mid = g.at(50); g.go(0, 50, 100);
  assert.equal(g.at(50), mid); assert.equal(g.at(150), 0); assert.equal(g.moving(150), false);
});
