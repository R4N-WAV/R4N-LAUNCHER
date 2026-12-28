/* The Library on the phone: one plug-in or application fills the screen, the next is a swipe away.
 *
 * Nothing here may cost a frame. The swipe is the browser's own scrolling with snap points: no scroll or touch handler, no
 * canvas, no work per frame. A page starts as `start`, a small picture that is stored with the page itself; when it
 * comes to rest, its film (H.264, decoded by the phone's own hardware) plays once from exactly that picture and ends
 * exactly on `still`, the sharp one. Only one film exists at a time. What comes next is fetched and decoded while
 * nothing moves. Without films (reduced motion, Low Power Mode, data saver) `still` simply fades in. */
import { OTHER, linkProblem, pictureOf, project } from './core.js';

/** app: { el, go, toast, copyText, data, map, prefs, savePrefs, base, products, state, links, saveLinks } */
export function makeLibrary(app) {
  const { el, map, data } = app, $ = (id) => document.getElementById(id);
  const stage = $('stage'), names = $('names');
  const calm = matchMedia('(prefers-reduced-motion: reduce)');
  const saver = !!(navigator.connection && navigator.connection.saveData);
  const idle = window.requestIdleCallback ? (f) => requestIdleCallback(f, { timeout: 600 }) : (f) => setTimeout(f, 120);
  const seen = new Set();                         // shown at rest in this visit: they do not start again by themselves
  let slides = [], now = -1, shape = '', onStage = false, filmsOff = saver, playing = null, restTimer = 0;

  // ---- pictures and films, each asked for once

  const url = (f) => app.base + f, images = new Map(), films = new Map();
  /** A decoded picture: put on the page only when drawing it costs nothing. Only the last few are held. */
  function picture(file) {
    let p = images.get(file);
    if (p) { images.delete(file); images.set(file, p); return p; }
    const img = new Image(); img.decoding = 'async'; img.src = url(file);
    p = img.decode().then(() => img, () => { images.delete(file); return null; });
    images.set(file, p);
    if (images.size > 6) images.delete(images.keys().next().value);
    return p;
  }
  /** The whole film as a blob, so that playing never waits for the network. */
  function film(file) {
    let p = films.get(file);
    if (p) return p;
    p = fetch(url(file)).then((r) => { if (!r.ok) throw new Error(r.status); return r.blob(); }).catch(() => { films.delete(file); return null; });
    films.set(file, p);
    if (films.size > 5) films.delete(films.keys().next().value);
    return p;
  }

  // ---- the pages

  const art = (id) => data.stage[id] || null;
  /** The catalog's plug-ins; before the first check, those that came with this page. */
  function entries() {
    const listed = app.products();
    return [
      ...(listed.length ? [] : data.known.map((k) => ({ id: k.id, name: k.name, section: map.groups[k.id] || OTHER.id, purpose: k.purpose, text: [k.purpose] }))),
      ...listed.map((p) => { const pr = p.presentation || {}; return { id: p.productId, name: p.displayName, section: map.groups[p.productId] || OTHER.id, purpose: pr.purpose || p.description || '', text: [p.category, p.description, pr.purpose] }; }),
      ...map.tools.map((t) => ({ id: t.id, name: t.name, section: t.section, tool: t, purpose: t.purpose, text: [t.purpose, ...t.callouts.map((c) => c.title)] })),
    ];
  }
  const all = () => project(map, entries(), '').flatMap((g) => g.items);
  const page = (e) => (e.tool ? `#/tool/${encodeURIComponent(e.id)}` : `#/product/${encodeURIComponent(e.id)}`);
  const status = (e) => (e.tool ? (app.tabOf(e.id) ? 'An application. It opens here.' : app.links()[e.id] ? 'An application at your own address.' : 'An application. Its address has not been confirmed yet.') : app.state(e.id).text);

  function slide(e) {
    const a = art(e.id), s = el('article', { class: 'slide', 'data-id': e.id, 'aria-label': e.name });
    if (a) { s.style.setProperty('--tint', a.tint.join(' ')); s.style.setProperty('--ratio', `${a.width} / ${a.height}`); }
    const pic = el('div', { class: 'pic' });
    if (a) { pic.style.backgroundImage = `url(${a.tiny})`; pic.append(el('img', { class: 'start', alt: '', decoding: 'async', draggable: 'false' })); }
    s.append(pic, el('div', { class: 'shade', 'aria-hidden': 'true' }),
      el('div', { class: 'words' }, el('h2', {}, e.name), el('p', { class: 'purpose' }, e.purpose), el('p', { class: 'state' }, status(e)),
        el('div', { class: 'acts' },
          e.tool && app.tabOf(e.id) ? el('button', { class: 'btn primary', onclick: () => app.go(app.tabOf(e.id)) }, `Open ${e.name}`) : null,
          el('button', { class: 'btn details' + (e.tool && app.tabOf(e.id) ? '' : ' primary'), onclick: () => app.go(page(e), false, 'library') }, 'Details'))));
    return s;
  }

  /** Builds the pages when the list changed; otherwise only the words that may have. */
  function render() {
    const list = all(), next = JSON.stringify(list.map((e) => [e.id, e.name, e.purpose]));
    if (next === shape) { list.forEach((e, i) => { const p = slides[i].querySelector('.state'), t = status(e); if (p.textContent !== t) p.textContent = t; names.children[i].classList.toggle('new', !e.tool && app.state(e.id).update); }); return; }
    shape = next;
    stopFilm(); watch.disconnect(); now = -1;
    slides = list.map(slide);
    stage.replaceChildren(...slides);
    names.replaceChildren(...list.map((e, i) => el('button', { class: 'name' + (!e.tool && app.state(e.id).update ? ' new' : ''), 'data-id': e.id, onclick: () => jump(i, true) }, e.name)));
    for (const s of slides) watch.observe(s);
    if (onStage) place();
    if (!$('view-all').hidden) renderAll();
  }

  /** Puts the remembered page in place without moving. */
  function place() {
    const i = Math.max(0, slides.findIndex((s) => s.dataset.id === app.prefs.stage));
    jump(i, false); arrive(i);
  }
  function jump(i, smooth) {
    const s = slides[i]; if (!s) return;
    // far away: straight there; the pages between would only rush past
    stage.scrollTo({ left: s.offsetLeft, behavior: smooth && !calm.matches && Math.abs(i - now) === 1 ? 'smooth' : 'instant' });
  }

  // the browser says which page fills the screen; nothing listens to the scrolling itself
  const watch = new IntersectionObserver((list) => { for (const x of list) if (x.isIntersecting && onStage) arrive(slides.indexOf(x.target)); }, { root: stage, threshold: .6 });

  function arrive(i) {
    if (i < 0 || i === now) return;
    now = i; stopFilm();
    const s = slides[i];
    slides.forEach((x, k) => { x.inert = k !== i; });
    [...names.children].forEach((n, k) => { if (k === i) n.setAttribute('aria-current', 'true'); else n.removeAttribute('aria-current'); });
    const n = names.children[i];
    names.scrollTo({ left: n.offsetLeft - (names.clientWidth - n.offsetWidth) / 2, behavior: calm.matches || !seen.size ? 'instant' : 'smooth' });
    for (const k of [i, i + 1, i - 1]) begin(k);
    clearTimeout(restTimer);
    restTimer = setTimeout(rest, seen.size ? 140 : 0, s);           // after the swipe has come to rest
    if (app.prefs.stage !== s.dataset.id) { app.prefs.stage = s.dataset.id; idle(app.savePrefs); }
  }
  /** The small first picture of a page; it is on the phone already. */
  function begin(k) {
    const s = slides[k], img = s && s.querySelector('.start'); if (!img || img.src) return;
    img.src = url(art(s.dataset.id).start);
  }
  /** The page stands still: play its film, or show the sharp picture; then get the neighbours ready. */
  async function rest(s) {
    if (!onStage || slides[now] !== s) return;
    const id = s.dataset.id, a = art(id); if (!a) return;
    if (!seen.has(id) && !filmsOff && !calm.matches) await play(s, a); else await sharpen(s, a);
    if (slides[now] !== s) return;
    idle(() => { for (const k of [now + 1, now - 1, now + 2]) { const b = slides[k] && art(slides[k].dataset.id); if (!b) continue; begin(k); picture(b.still); if (!filmsOff && !calm.matches && !seen.has(slides[k].dataset.id)) film(b.film); } });
    // far pages give their large pictures back
    slides.forEach((x, k) => { if (Math.abs(k - now) > 3) x.querySelector('.still')?.remove(); });
  }
  async function sharpen(s, a) {
    if (s.querySelector('.still')) { seen.add(s.dataset.id); return; }
    const img = await picture(a.still);
    if (!img || s.querySelector('.still')) return;
    const c = img.cloneNode(); c.className = 'still'; c.alt = ''; c.draggable = false;
    await c.decode().catch(() => {});
    if (s.querySelector('.still')) return;
    s.querySelector('.start').after(c); seen.add(s.dataset.id);
  }

  function stopFilm() {
    if (!playing) return;
    const { v, src } = playing; playing = null;
    v.pause(); v.removeAttribute('src'); v.load(); v.remove(); URL.revokeObjectURL(src);      // hands the decoder back at once
  }
  async function play(s, a) {
    picture(a.still);                                                     // ready before the film ends
    const blob = await film(a.film);
    if (slides[now] !== s || !onStage || playing) return;
    if (!blob) return sharpen(s, a);
    const v = el('video', { class: 'film', muted: true, playsinline: true, disablepictureinpicture: true, disableremoteplayback: true, 'aria-hidden': 'true', tabindex: '-1' });
    v.muted = true; v.playsInline = true;
    const src = URL.createObjectURL(blob); playing = { v, src };
    const mine = () => playing && playing.v === v;
    const done = new Promise((ok) => { v.addEventListener('ended', () => ok(true)); v.addEventListener('error', () => ok(false)); setTimeout(ok, 6000, false); });
    v.src = src; s.querySelector('.pic').append(v);
    const show = () => v.classList.add('on');                          // its first picture is the one underneath
    if (v.requestVideoFrameCallback) v.requestVideoFrameCallback(show); else v.addEventListener('playing', show, { once: true });
    try { await v.play(); } catch (e) { if (mine()) { stopFilm(); if (e.name === 'NotAllowedError') filmsOff = true; await sharpen(s, a); } return; }   // Low Power Mode
    done.then(async () => { if (!mine()) return; await sharpen(s, a); if (mine()) stopFilm(); });
  }
  /** A tap on the picture plays it again. */
  stage.addEventListener('click', (x) => {
    const s = slides[now]; if (!s || playing || filmsOff || calm.matches || x.target.closest('button, a') || !x.target.closest('.slide')) return;
    const a = art(s.dataset.id); if (a) play(s, a);
  });
  stage.addEventListener('keydown', (x) => {
    const by = x.key === 'ArrowRight' ? 1 : x.key === 'ArrowLeft' ? -1 : 0; if (!by) return;
    x.preventDefault(); jump(Math.min(slides.length - 1, Math.max(0, now + by)), true);
  });
  names.addEventListener('keydown', (x) => { const by = x.key === 'ArrowRight' ? 1 : x.key === 'ArrowLeft' ? -1 : 0, b = by && [...names.children][[...names.children].indexOf(document.activeElement) + by]; if (b) { x.preventDefault(); b.focus(); jump([...names.children].indexOf(b), true); } });
  // turning the phone keeps the page
  new ResizeObserver(() => { if (onStage && now >= 0) stage.scrollTo({ left: slides[now].offsetLeft, behavior: 'instant' }); }).observe(stage);
  document.addEventListener('visibilitychange', () => { if (document.hidden) { if (playing) { const s = slides[now]; stopFilm(); sharpen(s, art(s.dataset.id)); } } });

  function show() { onStage = true; if (now < 0 || slides[now]?.dataset.id !== app.prefs.stage) { now = -1; place(); } else { jump(now, false); rest(slides[now]); } }
  function hide() { if (!onStage) return; onStage = false; clearTimeout(restTimer); if (playing) { const s = slides[now]; stopFilm(); sharpen(s, art(s.dataset.id)); } }

  // ---- everything as a list, with search

  const thumb = (id) => {
    const p = app.products().find((x) => x.productId === id);
    return `${app.base}art/${(pictureOf(id, p && p.presentation, map, data.orbs, app.derived()) || data.placeholder).files[256].path}`;
  };
  function renderAll() {
    const groups = project(map, entries(), $('findPlugin').value);
    $('allList').replaceChildren(...groups.map((g) => el('section', { 'aria-labelledby': `s-${g.id}` }, el('h2', { id: `s-${g.id}` }, g.title), el('ul', { class: 'list' }, g.items.map((e) =>
      el('li', {}, el('button', { class: 'row pick', 'data-id': e.id, onclick: () => { app.prefs.stage = e.id; app.savePrefs(); app.go(page(e), false, 'library'); } },
        el('img', { src: thumb(e.id), alt: '', width: 48, height: 48, loading: 'lazy', decoding: 'async' }),
        el('span', { class: 'pick-text' }, el('b', {}, e.name), el('span', {}, e.tool ? 'Application' : app.state(e.id).short)),
        !e.tool && app.state(e.id).update ? el('span', { class: 'chip upd' }, 'Update') : null)))))));
    $('noOrbs').hidden = groups.length > 0;
  }
  $('findPlugin').addEventListener('input', renderAll);
  $('clearFind').addEventListener('click', () => { $('findPlugin').value = ''; renderAll(); $('findPlugin').focus(); });

  // ---- an application's page

  /** The picture at the top of a page. */
  function hero(id) {
    const a = art(id);
    if (!a) return null;
    const box = el('div', { class: 'hero' }); box.style.backgroundImage = `url(${a.tiny})`;
    picture(a.still).then((img) => { if (img) { const c = img.cloneNode(); c.alt = ''; box.append(c); } });
    return box;
  }
  /** items: [{ src, title, caption, alt }] */
  function gallery(items) {
    return el('div', { class: 'shots' }, items.map((g) => el('figure', {},
      el('button', { class: 'shot', 'aria-label': `Open the picture: ${g.title}`, onclick: () => view(g) }, el('img', { src: g.src, alt: g.alt || '', loading: 'lazy', decoding: 'async', width: g.width, height: g.height, referrerpolicy: 'no-referrer' })),
      el('figcaption', {}, el('b', {}, g.title), g.caption || ''))));
  }
  function view(g) {
    $('viewerImage').src = g.src; $('viewerImage').alt = g.alt || ''; $('viewerText').textContent = [g.title, g.caption].filter(Boolean).join('. ');
    $('viewer').showModal();
  }
  $('viewer').addEventListener('close', () => $('viewerImage').removeAttribute('src'));
  $('viewerClose').addEventListener('click', () => $('viewer').close());

  function renderTool(id) {
    const t = map.tools.find((x) => x.id === id), v = $('view-tool');
    if (!t) return null;
    const own = app.links()[id], url = t.destination || (own && !linkProblem(own) ? own : null);
    const own2 = !t.destination && el('details', { class: 'own-link' }, el('summary', {}, url ? 'Change the address' : 'I have its address'),
      el('p', { class: 'hint' }, `If ${t.name} runs somewhere of your own, enter its https address. It is kept in this browser only.`),
      el('input', { id: 'ownLink', type: 'url', inputmode: 'url', autocomplete: 'off', autocapitalize: 'off', spellcheck: 'false', 'aria-label': `Address of ${t.name}`, placeholder: 'https://', value: own || '' }),
      el('p', { class: 'status err', id: 'ownLinkWhy', role: 'alert' }),
      el('button', { class: 'btn', onclick: () => {
        const text = $('ownLink').value.trim(), why = text && linkProblem(text);
        if (why) { $('ownLinkWhy').textContent = `Not saved: ${why}.`; return; }
        if (app.saveLink(id, text || null)) { app.toast(text ? 'Address saved on this phone' : 'Address removed'); renderTool(id); }
      } }, 'Save'));
    v.replaceChildren(...[
      hero(id),
      el('h2', {}, t.name),
      el('p', { class: 'purpose' }, t.purpose),
      url && app.tabOf(id) ? el('div', { class: 'open' }, el('button', { class: 'btn primary wide', onclick: () => app.go(app.tabOf(id)) }, `Open ${t.name}`),
        el('p', { class: 'hint' }, 'Opens here, and stays in the menu below. ', el('a', { class: 'link', href: url, target: '_blank', rel: 'noopener noreferrer' }, 'Open in the browser ↗')))
        : url ? el('div', { class: 'open' }, el('a', { class: 'btn primary wide', href: url, target: '_blank', rel: 'noopener noreferrer' }, `Open ${t.name} ↗`),
        el('p', { class: 'hint' }, `Opens ${new URL(url).host} in your browser. `, el('button', { class: 'link', onclick: async () => app.toast((await app.copyText(url)) ? 'Link copied' : 'Copy is not allowed here.') }, 'Copy link')))
        : el('div', { class: 'open' }, el('button', { class: 'btn wide', disabled: true }, 'Link unavailable'), el('p', { class: 'hint' }, `The address of ${t.name} is not confirmed yet.`)),
      own2,
      ...t.callouts.map((c) => el('div', { class: 'feat' }, el('b', {}, c.title), c.body)),
      el('h3', {}, 'Pictures'),
      gallery(t.gallery.map((g) => ({ ...g, ...data.media[g.file], src: app.base + data.media[g.file].path }))),
    ].filter(Boolean));
    return t;
  }

  return { render, renderAll, renderTool, hero, gallery, show, hide, closeViewer: () => $('viewer').open && $('viewer').close() };
}
