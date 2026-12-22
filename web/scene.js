/* The Library's glass balls on the phone: one WebGL2 canvas behind the real buttons. It only draws. It never takes a
 * touch, and everything works without it (then the buttons show still discs).
 * Frames are drawn only while something moves or changed. The canvas is taller than the screen and scrolls with the
 * page, so scrolling needs no new frame until its spare part is used up. */
import { makeGlass } from './glass.js';
import { Glide } from './core.js';

const PIXELS = 3e6, TEXTURES = 12 * 1024 * 1024, LOADS = 2, AMBER = [1, .72, .30], PEARL = [.95, .95, .92];
const bytes = (px) => Math.ceil(px * px * 4 * 4 / 3);                    // with its smaller copies

export class Scene {
  /** host: the positioned element the canvas lives in. onMode(mode, why): '3d' or 'still'. */
  constructor(host, shaders, onMode) {
    this.host = host; this.shaders = shaders; this.onMode = onMode;
    this.items = new Map(); this.tex = new Map(); this.queue = []; this.ready = []; this.loading = new Set();
    this.gen = 0; this.used = 0; this.losses = 0; this.checking = false; this.checkAlpha = new Glide(0); this.mode = null;
    this.stats = { frames: 0, uploads: 0, triangles: 0 };
    this.calm = matchMedia('(prefers-reduced-motion: reduce)');
    this.frame = this.frame.bind(this);
    addEventListener('scroll', () => { if (this.active() && this.outside()) this.wake(); }, { passive: true });
    document.addEventListener('visibilitychange', () => (document.hidden ? this.sleep() : this.wake(true)));
    new ResizeObserver(() => this.wake(true)).observe(host);
    addEventListener('resize', () => this.wake(true));
    this.start();
  }
  active() { return this.mode === '3d' && this.items.size > 0; }

  // ---- the context

  start() {
    const c = this.canvas = document.createElement('canvas');
    c.className = 'balls'; c.setAttribute('aria-hidden', 'true');
    let gl = null, why = 'this browser offers no accelerated 3D';
    try {
      gl = c.getContext('webgl2', { alpha: true, premultipliedAlpha: true, antialias: true, depth: false, stencil: false, powerPreference: 'low-power', failIfMajorPerformanceCaveat: true });
      if (gl) { this.gl = gl; this.glass = makeGlass(gl, this.shaders.orb, this.shaders.cast); }
    } catch (e) { why = String(e && e.message || e); gl = null; }
    if (!gl) { this.gl = this.glass = null; this.become('still', why); return; }
    this.host.prepend(c);
    c.addEventListener('webglcontextlost', (e) => {
      if (c !== this.canvas) return;
      e.preventDefault(); this.sleep(); this.forget(); this.glass = null; this.losses++;
      this.become('still', this.losses > 2 ? 'the 3D view was lost repeatedly' : 'the 3D view is being restored');
    });
    c.addEventListener('webglcontextrestored', () => {
      if (c !== this.canvas || this.losses > 2) return;
      try { this.glass = makeGlass(gl, this.shaders.orb, this.shaders.cast); } catch (e) { this.become('still', String(e.message)); return; }
      this.become('3d', '');
    });
    this.become('3d', '');
  }
  /** Asked for by the producer after the 3D view was given up. */
  retry() { this.canvas.remove(); this.forget(); this.losses = 0; this.start(); }
  become(mode, why) {
    this.mode = mode; this.why = why; this.canvas.hidden = mode !== '3d';
    this.onMode(mode, why); this.wake(true);
  }
  /** Drops everything on the graphics card, and what is still on its way there. */
  forget() {
    this.gen++;
    for (const t of this.tex.values()) if (this.gl) this.gl.deleteTexture(t.tex);
    for (const r of this.ready) r.bitmap.close();
    this.tex.clear(); this.ready = []; this.queue = []; this.loading.clear(); this.used = 0;
  }

  // ---- what is shown

  /** list: [{ id, el, files: { 256, 512 }, plugin, glint }]. A ball that was there before travels to its new place. */
  show(list) {
    const now = performance.now(), before = this.items, old = this.at || { x: 0, y: 0 };
    this.items = new Map();
    if (!list.length) {                                                // another page: give the memory back
      this.sleep(); this.forget();
      if (this.glass && this.gl && !this.gl.isContextLost()) this.glass.dispose();
      this.glass = null; this.canvas.width = this.canvas.height = 1; this.canvas.hidden = true; this.shown = false;
      return;
    }
    if (this.mode === '3d' && !this.glass) {
      try { this.glass = makeGlass(this.gl, this.shaders.orb, this.shaders.cast); this.canvas.hidden = false; } catch (e) { this.become('still', String(e.message)); }
    }
    const host = this.host.getBoundingClientRect();
    for (const i of list) {
      const p = before.get(i.id), o = p || { hover: new Glide(0), press: new Glide(0), rx: new Glide(0), ry: new Glide(0), alpha: new Glide(0), move: new Glide(1), seen: false };
      const n = { ...o, id: i.id, el: i.el, files: i.files, plugin: i.plugin, glint: i.glint ? { start: 0, done: i.glint } : o.glint };
      if (p && p.el !== i.el) {
        const r = i.el.getBoundingClientRect(), scrolled = p.view && p.view.y > -p.view.r && p.view.y < innerHeight + p.view.r;
        n.hover = new Glide(0); n.press = new Glide(0); n.rx = new Glide(0); n.ry = new Glide(0); n.move = new Glide(1);
        // from where it is drawn right now, unless either end is off the screen
        if (scrolled && !this.calm.matches && r.bottom > 0 && r.top < innerHeight && this.mode === '3d') {
          n.from = { x: p.view.x - host.left, y: p.view.y - host.top, r: p.view.r }; n.move.set(0); n.move.go(1, now, 230);
        }
      }
      this.items.set(i.id, n);
    }
    this.shown = true; this.wake(true);
  }
  touch(id, change) {                                                  // hover, focus, press, turning towards the pointer
    const o = this.items.get(id); if (!o) return;
    const t = performance.now(), ms = (v) => (this.calm.matches ? 0 : v);
    if ('hover' in change) o.hover.go(change.hover, t, ms(change.hover ? 160 : 140));
    if ('press' in change) o.press.go(change.press, t, ms(70));
    if ('rx' in change && !this.calm.matches) { o.rx.go(change.rx, t, 160); o.ry.go(change.ry, t, 160); }
    this.wake();
  }
  setChecking(on) {
    if (on === this.checking) return;
    this.checking = on;
    if (!this.calm.matches) this.checkAlpha.go(on ? 1 : 0, performance.now(), 120);
    this.wake();
  }

  // ---- frames

  wake(layout) {
    if (layout) this.dirty = true;
    if (!this.raf && this.active() && !document.hidden) this.raf = requestAnimationFrame(this.frame);
  }
  sleep() { cancelAnimationFrame(this.raf); this.raf = 0; }
  outside() {
    const a = this.at; if (!a) return true;
    const top = Math.max(0, -this.host.getBoundingClientRect().top), low = Math.min(this.host.offsetHeight, top + innerHeight), spare = Math.min(48, a.spare / 2);
    return (a.y > 0 && top < a.y + spare) || (a.y + a.h < this.host.offsetHeight - 1 && low > a.y + a.h - spare);
  }
  place() {
    const box = this.host.getBoundingClientRect(), w = Math.round(box.width), all = this.host.offsetHeight, view = innerHeight;
    if (!w || !all) return false;
    const top = Math.max(0, -box.top), want = Math.min(devicePixelRatio || 1, 2);
    const spare = Math.round(Math.max(96, Math.min(view / 2, (PIXELS / (w * want * want) - view) / 2)));
    const y = Math.max(0, Math.round(top - spare)), h = Math.max(1, Math.min(all, Math.round(top + view + spare)) - y);
    const cap = this.gl.getParameter(this.gl.MAX_RENDERBUFFER_SIZE), d = Math.min(want, Math.sqrt(PIXELS / (w * h)), cap / w, cap / h);
    const pw = Math.max(1, Math.round(w * d)), ph = Math.max(1, Math.round(h * d)), c = this.canvas;
    if (c.width !== pw) c.width = pw;
    if (c.height !== ph) c.height = ph;
    c.style.width = w + 'px'; c.style.height = h + 'px'; c.style.transform = `translateY(${y}px)`;
    this.at = { y, w, h, d, spare };
    for (const o of this.items.values()) {
      const r = o.el.getBoundingClientRect();
      o.x = r.left - box.left + r.width / 2; o.y = r.top - box.top + r.height / 2; o.r = r.width / 2;
    }
    return true;
  }
  frame(now) {
    this.raf = 0;
    if (!this.active() || document.hidden || !this.glass || this.gl.isContextLost()) return;
    if (this.dirty || !this.at || this.outside()) { if (!this.place()) return; this.dirty = false; }
    const gl = this.gl, a = this.at, box = this.host.getBoundingClientRect(), calm = this.calm.matches;
    const seen = [...this.items.values()].filter((o) => o.r > 0 && o.y + o.r * 1.3 > a.y && o.y - o.r * 1.3 < a.y + a.h);
    this.want(seen);
    if (this.ready.length) this.upload(this.ready.shift());
    this.glass.begin(this.canvas.width, this.canvas.height, a.w, a.h);
    let busy = this.ready.length > 0, tri = 0;
    const glow = this.checkAlpha.at(now);
    for (const pass of [0, 1]) for (const o of seen) {
      const t = this.tex.get(o.url);
      if (!t) continue;
      if (!o.seen) { o.seen = true; o.alpha = new Glide(0); o.alpha.go(1, now, calm ? 0 : 220); }
      const u = o.move.at(now), h = o.hover.at(now), f = o.from && u < 1 ? o.from : null, k = o.alpha.at(now);
      const r0 = f ? f.r + (o.r - f.r) * u : o.r, x = f ? f.x + (o.x - f.x) * u : o.x;
      const y = (f ? f.y + (o.y - f.y) * u : o.y) - a.y, lift = Math.min(5, .05 * r0) * h, r = r0 * (1 + .025 * h) * (1 - .02 * o.press.at(now));
      const up = y - lift + 4 * (1 - k), light = o.plugin ? glow : 0;
      o.view = { x: x + box.left, y: up + a.y + box.top, r: r0 };
      if (!pass) { this.glass.cast(x, y, r0, k * (1 - .25 * h), light); continue; }
      this.glass.orb(t.tex, x, up, r, o.rx.at(now), o.ry.at(now), k); tri += this.glass.triangles;
      if (light > 0) this.glass.rim(x, up, r, now / 1800 * 2 * Math.PI % (2 * Math.PI), 2.2, [...AMBER, .85 * light]);
      if (o.glint && k === 1) {
        if (calm) { o.glint.done(); o.glint = null; }
        else {
          o.glint.start ||= now; const g = (now - o.glint.start) / 600;
          if (g >= 1) { o.glint.done(); o.glint = null; } else { this.glass.rim(x, up, r, g * 2 * Math.PI, 1.6, [...PEARL, Math.sin(Math.PI * g)]); busy = true; }
        }
      }
      busy ||= [o.move, o.hover, o.press, o.rx, o.ry, o.alpha].some((v) => v.moving(now));
    }
    this.stats.frames++; this.stats.triangles = tri;
    if (busy || this.checkAlpha.moving(now) || (this.checking && !calm && seen.some((o) => o.plugin))) this.wake();
  }

  // ---- pictures

  want(seen) {
    const need = (o) => 2 * o.r * this.at.d * .72 > 256 * 1.15;
    const big = seen.filter(need).length * bytes(512) + seen.filter((o) => !need(o)).length * bytes(256) <= TEXTURES;
    const now = performance.now();
    for (const o of seen) {
      const url = o.files[big && need(o) ? 512 : 256], have = this.tex.get(url);
      if (have) { have.last = now; o.url = url; continue; }
      if (!this.tex.has(o.url)) o.url = [o.files[512], o.files[256]].find((u) => this.tex.has(u)) || url;   // another size meanwhile
      if (!this.loading.has(url) && !this.queue.includes(url) && !this.ready.some((r) => r.url === url) && !(this.failed ||= new Set()).has(url)) this.queue.push(url);
    }
    const wanted = new Set(seen.flatMap((o) => Object.values(o.files)));
    this.queue = this.queue.filter((u) => wanted.has(u));
    while (this.loading.size < LOADS && this.queue.length) this.load(this.queue.shift());
  }
  async load(url) {
    const gen = this.gen; this.loading.add(url);
    let bitmap = null;
    try {
      const r = await fetch(url); if (!r.ok) throw new Error(String(r.status));
      bitmap = await createImageBitmap(await r.blob(), { premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
    } catch { if (gen === this.gen) { this.failed.add(url); setTimeout(() => { this.failed.delete(url); this.wake(); }, 15_000); } }
    if (gen !== this.gen) { if (bitmap) bitmap.close(); return; }       // the view it was for is gone
    this.loading.delete(url);
    if (bitmap) this.ready.push({ url, bitmap });
    this.wake();
  }
  upload({ url, bitmap }) {
    const size = bytes(bitmap.width), shown = new Set([...this.items.values()].map((o) => o.url));
    const rest = [...this.tex].filter(([u]) => !shown.has(u)).sort((a, b) => a[1].last - b[1].last);
    while (this.used + size > TEXTURES && rest.length) { const [u, t] = rest.shift(); this.gl.deleteTexture(t.tex); this.used -= t.size; this.tex.delete(u); }
    this.tex.set(url, { tex: this.glass.texture(bitmap), size, last: performance.now() });
    this.used += size; this.stats.uploads++; bitmap.close();
    for (const o of this.items.values()) if (o.files[512] === url) o.url = url;
    this.wake();
  }
}
