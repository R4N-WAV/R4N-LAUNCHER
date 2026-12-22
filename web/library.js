/* The Library on the phone: the sections of balls, the balls at the top of pages, and the applications' pages. */
import { OTHER, linkProblem, orbLayout, pictureOf, project } from './core.js';
import { Scene } from './scene.js';

/** app: { el, go, toast, copyText, data, map, prefs, savePrefs, base, products, status, changed, links, saveLinks } */
export function makeLibrary(app) {
  const { el, map, data } = app, $ = (id) => document.getElementById(id);
  const V = new URL('.', import.meta.url).href;
  let shownIds = [];

  let scene = null;
  scene = new Scene($('main'), { orb: data.orbShader, cast: data.castShader }, (mode, why) => {
    document.documentElement.classList.toggle('still-balls', mode === 'still');
    document.documentElement.dataset.balls = mode;
    if (mode === 'still') { console.info(`4 Audio Launcher: still pictures (${why})`); for (const b of document.querySelectorAll('.ball')) still(b); }
    $('retry3d').hidden = !(mode === 'still' && scene && scene.losses > 2);
  });
  $('retry3d').addEventListener('click', () => scene.retry());

  const filesOf = (id) => {
    const p = app.products().find((x) => x.productId === id);
    const e = pictureOf(id, p && p.presentation, map, data.orbs, app.derived()) || null;
    const f = (e || data.placeholder).files;
    return { files: { 256: `${app.base}art/${f[256].path}`, 512: `${app.base}art/${f[512].path}` }, missing: !e };
  };
  /** A ball: the scene draws it at this element's place; without 3D it holds a still disc. */
  function ball(id, cls = '') {
    const { files, missing } = filesOf(id);
    const b = el('span', { class: `ball ${cls}`, 'data-ball': id }, missing ? el('span', { class: 'no-picture' }, 'No screenshot yet') : null);
    b.files = files;
    if (scene && scene.mode === 'still') still(b);
    return b;
  }
  function still(b) {
    if (b.querySelector('.disc') || !b.files) return;
    const img = (c, src) => el('img', { class: c, src, alt: '', decoding: 'async' });
    b.prepend(img('cast', `${V}cast.png`), el('span', { class: 'disc' }, img('screen', b.files[b.classList.contains('hero') ? 512 : 256])), img('glass', `${V}glass.png`));
  }
  /** Tells the scene which balls the visible page has. */
  function showBalls() {
    const list = [...document.querySelectorAll('.view:not([hidden]) .ball')].map((b) => {
      const id = b.dataset.ball, to = app.changed(id);
      return { id, el: b, files: b.files, plugin: !id.startsWith('tool.'), glint: to && b.closest('#view-library') ? () => app.sawChange(id, to) : null };
    });
    scene.show(list);
  }

  function layout() {
    const w = $('orbs').clientWidth; if (!w) return;
    const l = orbLayout(w), s = $('orbs').style;
    s.setProperty('--gap', l.gap + 'px'); s.setProperty('--cell', l.cell + 'px'); s.setProperty('--columns', l.columns);
  }
  new ResizeObserver(() => { layout(); scene.wake(true); }).observe($('orbs'));

  function entries() {
    return [
      ...app.products().map((p) => { const pr = p.presentation || {}; return { id: p.productId, name: p.displayName, section: map.groups[p.productId] || OTHER.id, text: [p.category, p.description, pr.purpose] }; }),
      ...map.tools.map((t) => ({ id: t.id, name: t.name, section: t.section, tool: true, text: [t.purpose, ...t.callouts.map((c) => c.title)] })),
    ];
  }

  function orb(e) {
    const about = `about-${e.id}`, b = el('button', { class: 'orb', 'data-id': e.id, 'aria-describedby': about, onclick: () => app.go(e.tool ? `#/tool/${encodeURIComponent(e.id)}` : `#/product/${encodeURIComponent(e.id)}`, false, 'library') },
      ball(e.id), el('span', { class: 'orb-name' }, el('span', {}, e.name)));
    const hush = (on) => b.classList.toggle('hush', on);
    let inside = false;
    const lift = () => scene.touch(e.id, { hover: inside || b.matches(':focus-visible') ? 1 : 0 });
    b.addEventListener('pointerenter', (x) => { if (x.pointerType === 'mouse') { inside = true; lift(); } });
    b.addEventListener('pointermove', (x) => {
      if (x.pointerType !== 'mouse') return;
      const r = b.firstChild.getBoundingClientRect(), t = (v) => Math.max(-1, Math.min(1, v)) * 3;
      scene.touch(e.id, { ry: t((x.clientX - r.left) / r.width * 2 - 1), rx: t((x.clientY - r.top) / r.height * 2 - 1) });
    });
    b.addEventListener('pointerleave', () => { inside = false; hush(false); lift(); scene.touch(e.id, { rx: 0, ry: 0 }); });
    b.addEventListener('focus', lift);
    b.addEventListener('blur', () => { hush(false); lift(); });
    b.addEventListener('keydown', (x) => { if (x.key === 'Escape') hush(true); });
    const press = (on) => { b.classList.toggle('pressed', on); scene.touch(e.id, { press: on ? 1 : 0 }); };
    b.addEventListener('pointerdown', () => press(true));
    for (const n of ['pointerup', 'pointercancel', 'pointerleave']) b.addEventListener(n, () => press(false));   // scrolling cancels
    return el('li', {}, b, el('span', { class: 'sr', id: about }, e.tool ? 'Web application' : app.status(e.id)));
  }

  function render() {
    const box = $('orbs'), q = $('findPlugin').value, focused = box.contains(document.activeElement) ? document.activeElement.dataset.id : null;
    layout();
    const groups = project(map, entries(), q), ids = groups.flatMap((g) => g.items.map((i) => i.id));
    box.replaceChildren(...groups.map((g) => el('section', { 'aria-labelledby': `s-${g.id}` }, el('h2', { id: `s-${g.id}` }, g.title), el('ul', { class: 'orb-grid', role: 'list' }, g.items.map(orb)))));
    $('noOrbs').hidden = ids.length > 0;
    $('noPlugins').hidden = app.products().length > 0 || !!q.trim();
    if (focused) {                                                     // the item is gone: the next one, else the one before, else the search
      const at = shownIds.indexOf(focused), next = ids.includes(focused) ? focused : [...shownIds.slice(at + 1), ...shownIds.slice(0, at).reverse()].find((i) => ids.includes(i));
      (next ? box.querySelector(`[data-id="${CSS.escape(next)}"]`) : $('findPlugin')).focus({ preventScroll: true });
    }
    shownIds = ids;
  }
  $('findPlugin').addEventListener('input', () => { render(); showBalls(); });
  $('clearFind').addEventListener('click', () => { $('findPlugin').value = ''; render(); showBalls(); $('findPlugin').focus(); });
  const names = (on) => { $('orbs').classList.toggle('names', on); $('showNames').setAttribute('aria-pressed', on); };
  $('showNames').addEventListener('click', () => { app.prefs.names = !app.prefs.names; app.savePrefs(); names(app.prefs.names); });
  names(!!app.prefs.names);

  // ---- an application's page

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
        if (app.saveLink(id, text || null)) { app.toast(text ? 'Address saved on this phone' : 'Address removed'); renderTool(id); showBalls(); }
      } }, 'Save'));
    v.replaceChildren(
      ball(id, 'hero'),
      el('h2', {}, t.name),
      el('p', { class: 'purpose' }, t.purpose),
      url && app.tabOf(id) ? el('div', { class: 'open' }, el('button', { class: 'btn primary wide', onclick: () => app.go(app.tabOf(id)) }, `Open ${t.name}`),
        el('p', { class: 'hint' }, 'Opens here, and stays in the menu below. ', el('a', { class: 'link', href: url, target: '_blank', rel: 'noopener noreferrer' }, 'Open in the browser ↗')))
        : url ? el('div', { class: 'open' }, el('a', { class: 'btn primary wide', href: url, target: '_blank', rel: 'noopener noreferrer' }, `Open ${t.name} ↗`),
        el('p', { class: 'hint' }, `Opens ${new URL(url).host} in your browser. `, el('button', { class: 'link', onclick: async () => app.toast((await app.copyText(url)) ? 'Link copied' : 'Copy is not allowed here.') }, 'Copy link')))
        : el('div', { class: 'open' }, el('button', { class: 'btn wide', disabled: true }, 'Link unavailable'), el('p', { class: 'hint' }, `The address of ${t.name} is not confirmed yet.`)),
      ...(own2 ? [own2] : []),
      ...t.callouts.map((c) => el('div', { class: 'feat' }, el('b', {}, c.title), c.body)),
      el('h3', {}, 'Pictures'),
      gallery(t.gallery.map((g) => ({ ...g, ...data.media[g.file], src: app.base + data.media[g.file].path }))));
    return t;
  }

  return { render, renderTool, ball, gallery, showBalls, scene, closeViewer: () => $('viewer').open && $('viewer').close() };
}
