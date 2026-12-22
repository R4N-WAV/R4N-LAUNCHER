// node library/glass/bake.js [--sheet]   Runs the glass shaders in Chromium and writes what the desktop needs:
//   glass.png      the shared glass over any screen (premultiplied: from a render over black and one over white)
//   cast.png       the light and shadow under a ball
//   golden.png     a whole ball around golden-screen.png, for the parity test of OrbOptics
//   glass.json     digests, so orbs.py --check notices a shader that changed without its layers
//   docs/library-contact-sheet.png  every entry, rendered by the real scene (--sheet: only this one)
const { chromium } = require('playwright'), http = require('http'), fs = require('fs'), path = require('path'), zlib = require('zlib'), crypto = require('crypto');
const LIB = path.resolve(__dirname, '..'), out = f => path.join(__dirname, f), sha = f => crypto.createHash('sha256').update(fs.readFileSync(f)).digest('hex');
const crcT = Array.from({ length: 256 }, (_, n) => { for (let k = 0; k < 8; k++) n = n & 1 ? 0xEDB88320 ^ (n >>> 1) : n >>> 1; return n >>> 0; });
function png(w, h, rgba) {
  const chunk = (t, d) => { const b = Buffer.concat([Buffer.from(t), d]); let c = ~0; for (const x of b) c = crcT[(c ^ x) & 255] ^ (c >>> 8); const o = Buffer.alloc(d.length + 12); o.writeUInt32BE(d.length); b.copy(o, 4); o.writeUInt32BE(~c >>> 0, d.length + 8); return o; };
  const raw = Buffer.alloc(h * (w * 4 + 1)); for (let y = 0; y < h; y++) rgba.copy(raw, y * (w * 4 + 1) + 1, y * w * 4, (y + 1) * w * 4);
  const ih = Buffer.alloc(13); ih.writeUInt32BE(w); ih.writeUInt32BE(h, 4); ih.set([8, 6, 0, 0, 0], 8);
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ih), chunk('IDAT', zlib.deflateSync(raw, { level: 9 })), chunk('IEND', Buffer.alloc(0))]);
}
(async () => {
  const server = http.createServer((q, r) => { const f = path.join(LIB, decodeURIComponent(q.url.split('?')[0])); if (!f.startsWith(LIB) || !fs.existsSync(f)) return r.writeHead(404).end(); r.setHeader('content-type', { '.html': 'text/html', '.js': 'text/javascript', '.jpg': 'image/jpeg', '.png': 'image/png' }[path.extname(f)] || 'text/plain'); r.end(fs.readFileSync(f)); }).listen(0);
  const browser = await chromium.launch();
  const render = async q => { // straight-alpha rows, top first; premultiplied values are kept in .pm
    const p = await browser.newPage(); p.on('pageerror', e => { console.error(e.message); process.exit(1); });
    await p.goto(`http://127.0.0.1:${server.address().port}/glass/scene.html?${new URLSearchParams(q)}`); await p.waitForFunction(() => document.title === 'done', { timeout: 30000 });
    const r = await p.evaluate(() => window.result); await p.close(); if (r.error) throw new Error('GL ' + r.error);
    const b = Buffer.from(r.data, 'base64'), pm = Buffer.alloc(b.length); for (let y = 0; y < r.h; y++) b.copy(pm, y * r.w * 4, (r.h - 1 - y) * r.w * 4, (r.h - y) * r.w * 4);
    return { w: r.w, h: r.h, pm };
  };
  const straight = r => { const o = Buffer.alloc(r.pm.length); for (let i = 0; i < o.length; i += 4) { const a = r.pm[i + 3]; for (let k = 0; k < 3; k++) o[i + k] = a ? Math.min(255, Math.round(r.pm[i + k] * 255 / a)) : 0; o[i + 3] = a; } return png(r.w, r.h, o); };
  const lib = JSON.parse(fs.readFileSync(path.join(LIB, 'library.json'))), art = JSON.parse(fs.readFileSync(path.join(LIB, 'art', 'index.json')));
  const ids = lib.sections.flatMap(s => [...Object.keys(lib.groups).filter(i => lib.groups[i] === s.id), ...lib.tools.filter(t => t.section === s.id).map(t => t.id)].sort());
  const file = i => '../art/' + (art.orbs[i] || art.placeholder).files[512].path, jobs = [];
  jobs.push(render({ mode: 'sheet', px: 250, cols: 5, ids: JSON.stringify(ids.map(file)) }).then(r => { for (let i = 0; i < r.pm.length; i += 4) { const a = 255 - r.pm[i + 3]; for (let k = 0; k < 3; k++) r.pm[i + k] += Math.round(22 * a / 255); r.pm[i + 3] = 255; } fs.writeFileSync(path.join(LIB, '..', 'docs', 'library-contact-sheet.png'), png(r.w, r.h, r.pm)); }));
  if (!process.argv.includes('--sheet')) {
    jobs.push(Promise.all(['#000000', '#ffffff'].map(screen => render({ mode: 'layer', px: 512, screen }))).then(([k, w]) => {
      // The desktop draws OrbOptics.Refract (S) under this layer, so: over a black screen k = g + t*Sk, over a white one
      // w = g + t*Sw, both on the page colour. Solving gives a layer that is exact at both ends and close between.
      const n = k.w, o = Buffer.alloc(k.pm.length), smooth = (a, b, x) => { const t = Math.min(1, Math.max(0, (x - a) / (b - a))); return t * t * (3 - 2 * t); };
      const srgb = v => 255 * (v <= .0031308 ? v * 12.92 : 1.055 * v ** (1 / 2.4) - .055), PAGE = 22, IOR = 1.46;
      for (let y = 0, i = 0; y < n; y++) for (let x = 0; x < n; x++, i += 4) {
        const ny = 1 - (y + .5) / n * 2, r = Math.min(.9999, Math.hypot((x + .5) / n * 2 - 1, ny)), z = Math.sqrt(1 - r * r), eta = 1 / IOR;
        const q = eta * z - Math.sqrt(1 - eta * eta * (1 - z * z)), h = (r + q * r * ((-.22 - z) / (-eta + q * z))) / .60, cover = 1 - smooth(.86, 1.12, h);
        let p = (1 - .45 * h ** 3) * (.93 + .12 * ny); p += p * p * .10; p = Math.min(1, p / (1 + p * .10));
        const on = (r_, c) => r_.pm[i + c] + PAGE * (1 - r_.pm[i + 3] / 255), Sk = PAGE * (1 - cover), Sw = srgb(p) * cover + Sk, silhouette = k.pm[i + 3] === 0;
        const inner = Math.min(1, cover * 4), t0 = Sw - Sk > 1 ? (on(w, 1) - on(k, 1)) / (Sw - Sk) : 0;
        const edge = 1 - Math.max(...[0, 1, 2].map(c => k.pm[i + c])) / 255, t = silhouette ? 1 : Math.min(1, Math.max(0, t0 * inner + Math.min(edge, 1 - k.pm[i + 3] / 255) * (1 - inner)));
        for (let c = 0; c < 3; c++) o[i + c] = silhouette ? 0 : Math.min(255 * (1 - t), Math.max(0, Math.round(on(k, c) - t * (inner ? Sk : PAGE))));
        o[i + 3] = Math.round(255 * (1 - t));
      }
      fs.writeFileSync(out('glass.png'), straight({ w: k.w, h: k.h, pm: o })); }));
    jobs.push(render({ mode: 'cast', px: 512, screen: '#000000' }).then(r => fs.writeFileSync(out('cast.png'), straight(r))));
    const n = 256, t = Buffer.alloc(n * n * 4);     // a test screen: gradients, a grid and a dark and a bright field
    for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) { const line = x % 32 < 3 || y % 32 < 3, dark = x < 90 && y < 110; t.set(dark ? [18, 20, 26, 255] : line ? [30, 60, 90, 255] : [x, 255 - y >> 1, 120 + (x + y >> 2), 255], (y * n + x) * 4); }
    fs.writeFileSync(out('golden-screen.png'), png(n, n, t));
    jobs.push(render({ mode: 'layer', px: 256, screen: 'golden-screen.png' }).then(r => fs.writeFileSync(out('golden.png'), straight(r))));
  }
  await Promise.all(jobs); await browser.close(); server.close();
  if (!process.argv.includes('--sheet')) fs.writeFileSync(out('glass.json'), JSON.stringify({ shader: sha(out('orb.frag')), cast: sha(out('cast.frag')), files: Object.fromEntries(['glass.png', 'cast.png', 'golden.png', 'golden-screen.png'].map(f => [f, sha(out(f))])) }, null, 1) + '\n');
  console.log('baked', fs.statSync(out('glass.png')).size, fs.statSync(out('cast.png')).size);
})();
