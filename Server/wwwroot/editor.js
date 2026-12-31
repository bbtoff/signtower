import {el, db, byId, uid, say, api, run, sendAll, kindName, pic, box, busy, reload, tip, ACCEPT} from './util.js';
import {finder} from './finder.js';
import {still, stage, place} from './scene.js';
import {isWidget, placeKey} from './widgets.js';

const MODELS = [
  ['Plein écran', [[0, 0, 100, 100]]],
  ['2 zones', [[0, 0, 50, 100], [50, 0, 50, 100]], [[0, 0, 100, 50], [0, 50, 100, 50]]],
  ['Bandeau', [[0, 0, 100, 88], [0, 88, 100, 12, 'ticker']], [[0, 0, 100, 93], [0, 93, 100, 7, 'ticker']]],
  ['2 zones et bandeau', [[0, 0, 68, 88], [68, 0, 32, 88], [0, 88, 100, 12, 'ticker']], [[0, 0, 100, 55], [0, 55, 100, 38], [0, 93, 100, 7, 'ticker']]],
  ['3 zones et bandeau', [[0, 0, 68, 88], [68, 0, 32, 44], [68, 44, 32, 44], [0, 88, 100, 12, 'ticker']], [[0, 0, 100, 47], [0, 47, 50, 46], [50, 47, 50, 46], [0, 93, 100, 7, 'ticker']]]
];
const blank = (x, y, w, h) => ({id: uid(), x, y, w, h, type: 'empty', mediaId: null, playlistId: null, seconds: 10, fit: 'cover', fade: true, transition: 'fade', sound: false, text: '', color: '#ffffff', background: '#0b6b75', size: 6, speed: 2, scroll: 'left', clear: false, clock: 'both', look: 'digital', showSeconds: false, agendaId: null, agendaView: 'list', agendaTitle: '', agendaDays: 7, showPlace: true, city: '', lat: 0, lon: 0, days: 3});
const isText = z => z.type === 'ticker' || z.type === 'text';
const clamp = (v, a, b) => Math.min(b, Math.max(a, v));

/** Ouvre l'éditeur dans `root`. Rend une fonction à appeler avant de quitter. */
export function openEditor(root, layout, back) {
  root.className = 'wide';
  let scene = structuredClone(layout.draft), selected = scene.zones[0]?.id ?? null, drag = null;
  let undo = [], redo = [], last = JSON.stringify(scene), timer = 0, saving = Promise.resolve();
  const status = el('span', {className: 'tag', role: 'status'}), title = el('input', {className: 'title', value: layout.name, maxLength: 80, ariaLabel: 'Nom de la composition'});
  const undoB = el('button', {className: 'l', textContent: 'Annuler', onclick: () => travel(undo, redo)}), redoB = el('button', {className: 'l', textContent: 'Rétablir', onclick: () => travel(redo, undo)});
  const board = el('div', {style: 'width:100%;display:grid;justify-items:center'}), models = el('div', {className: 'models'}), props = el('div', {className: 'card props'}), pal = el('div', {className: 'pal'});
  let canvas, moving = false;
  const zone = () => byId(scene.zones, selected);

  // ---------- Enregistrement et annulation ----------
  function later() { status.textContent = 'Enregistrement…'; clearTimeout(timer); timer = setTimeout(run(flush), 500); }
  function flush() {
    clearTimeout(timer); timer = 0;
    saving = saving.catch(() => {}).then(() => api('PUT', '/api/admin/layouts/' + layout.id, {name: title.value, draft: scene}))
      .then(() => { if (!timer) status.textContent = 'Brouillon enregistré'; }, e => { status.textContent = 'Non enregistré'; throw e; });
    return saving;
  }
  function commit(redrawProps = true) {
    const now = JSON.stringify(scene);
    if (now !== last) { undo.push(last); if (undo.length > 100) undo.shift(); redo = []; last = now; later(); }
    draw(redrawProps);
  }
  function travel(from, to) {
    if (!from.length) return;
    to.push(last); last = from.pop(); scene = JSON.parse(last);
    if (!zone()) selected = scene.zones[0]?.id ?? null;
    later(); draw();
  }
  title.onchange = later;

  // ---------- Remplir une zone ----------
  function fill(z, d) {
    const had = z.type !== 'empty';
    if (isWidget(d) && !isWidget(z)) Object.assign(z, {color: '#ffffff', background: '#12262f'});
    z.mediaId = z.playlistId = null;
    if (d.type === 'media') { z.type = 'media'; z.mediaId = d.id; }
    else if (d.type === 'playlist') { z.type = 'playlist'; z.playlistId = d.id; }
    else if (isWidget(d)) { z.type = d.type; if (d.type === 'agenda') { z.agendaId ??= db.agendas[0]?.id ?? null; z.size = z.w < 45 ? 4 : 6; } }
    else { z.type = d.type; z.text ||= d.type === 'ticker' ? 'Votre texte défile ici' : 'Votre texte'; if (z.type === 'ticker') z.size = clamp(Math.round(z.h * .5), 2, 12); }
    selected = z.id; commit();
    if (had) say('Contenu remplacé.', 'Annuler', () => travel(undo, redo));
  }
  function click(d) {
    if (isWidget(d) && zone()?.type !== 'empty') { const h = {clock: 20, weather: 44, agenda: 60}[d.type], n = blank(72, 4, 25, h); if (scene.portrait) Object.assign(n, {x: 50, w: 46, h: h * .56}); scene.zones.push(n); return fill(n, d); }
    // Un clic remplit la zone choisie si elle est vide, sinon la première zone vide.
    const z = zone()?.type === 'empty' ? zone() : scene.zones.find(z => z.type === 'empty') || zone();
    if (z) fill(z, d); else { const n = blank(0, 0, 100, 100); scene.zones.push(n); fill(n, d); }
  }
  function source(node, d) {
    node.draggable = true; node.onclick = () => click(d);
    node.ondragstart = e => { drag = d; e.dataTransfer.effectAllowed = 'copy'; e.dataTransfer.setData('text/plain', d.type); };
    node.ondragend = () => { drag = null; clearOver(); };
    return node;
  }
  const clearOver = () => canvas.querySelectorAll('.over').forEach(e => e.classList.remove('over'));
  const point = e => { const r = canvas.getBoundingClientRect(); return [(e.clientX - r.left) / r.width * 100, (e.clientY - r.top) / r.height * 100]; };
  const under = (x, y) => scene.zones.findLast(z => x >= z.x && x <= z.x + z.w && y >= z.y && y <= z.y + z.h);
  function dropOn(node) {
    node.ondragover = e => {
      if (!drag && !e.dataTransfer.types.includes('Files')) return;
      e.preventDefault(); clearOver(); const z = under(...point(e));
      if (z) canvas.querySelector(`[data-id="${z.id}"]`)?.classList.add('over');
    };
    node.ondragleave = e => { if (!node.contains(e.relatedTarget)) clearOver(); };
    node.ondrop = run(async e => {
      e.preventDefault(); clearOver();
      const [x, y] = point(e), files = [...e.dataTransfer.files]; let d = drag; drag = null;
      const target = under(x, y)?.id;
      if (!d && files.length) {
        const done = await sendAll(files.slice(0, 20), t => status.textContent = t); palette();
        if (!done.length) return;
        if (done.length === 1) d = {type: 'media', id: done[0].id};
        else { // plusieurs fichiers déposés ensemble deviennent une liste
          const p = await api('POST', '/api/admin/playlists', {name: 'Liste ' + (db.playlists.length + 1)});
          p.items = done.map(m => ({mediaId: m.id, seconds: 10, pages: ''}));
          await api('PUT', '/api/admin/playlists/' + p.id, p); db.playlists.push(p); palette();
          d = {type: 'playlist', id: p.id};
        }
      }
      if (!d) return;
      let z = byId(scene.zones, target);
      // L'heure et la météo se posent par-dessus un contenu, sans le remplacer.
      if (!z || isWidget(d) && z.type !== 'empty') { const w = isWidget(d) ? scene.portrait ? 46 : 25 : 40, h = d.type === 'ticker' ? 12 : d.type === 'clock' ? 20 : d.type === 'agenda' ? 60 : 40; z = blank(clamp(x - w / 2, 0, 100 - w), clamp(y - h / 2, 0, 100 - h), w, h); scene.zones.push(z); }
      fill(z, d);
    });
  }

  // ---------- Palette ----------
  const files = finder(m => source(el('button', {className: 'it'}, pic(m), el('span', {}, m.name, el('small', {textContent: kindName(m)}))), {type: 'media', id: m.id}));
  // Un fichier en conversion peut déjà être placé : il apparaît dès qu'il est prêt.
  let gone = false, watch = 0;
  const loop = async () => { if (gone) return; const lacks = scene.zones.some(z => z.type === 'weather' && z.city && !db.weather[placeKey(z)]); if (lacks && !drag && !moving) { try { await reload(); } catch {} if (!gone && !drag && !moving && scene.zones.some(z => z.type === 'weather' && db.weather[placeKey(z)])) draw(false); } else if (busy() && !drag && !moving) { const before = JSON.stringify(db.media); try { await reload(); } catch {} if (!gone && !drag && !moving && before !== JSON.stringify(db.media)) { files.draw(); draw(false); if (!busy()) say('La conversion est terminée.'); } } watch = setTimeout(loop, 2000); };
  function palette() {
    const pick = el('input', {type: 'file', multiple: true, hidden: true, accept: ACCEPT});
    pick.onchange = run(async () => { await sendAll([...pick.files], t => status.textContent = t); status.textContent = busy() ? 'Conversion en cours : bientôt disponible' : 'Fichiers ajoutés'; palette(); });
    const icon = t => el('div', {className: 'pic none', textContent: t, style: 'background:#0b6b75;color:#fff;font-weight:700'});
    pal.replaceChildren(el('button', {className: 'l', textContent: 'Importer des fichiers', onclick: () => pick.click()}), pick, el('h2', {textContent: 'Textes'}),
      source(el('button', {className: 'it'}, icon('Abc →'), el('span', {}, 'Texte déroulant')), {type: 'ticker'}), source(el('button', {className: 'it'}, icon('Abc'), el('span', {}, 'Texte fixe')), {type: 'text'}),
      el('h2', {textContent: 'Widgets'}), source(el('button', {className: 'it'}, el('div', {className: 'pic ticon', textContent: '12:30'}), el('span', {}, 'Heure et date')), {type: 'clock'}), source(el('button', {className: 'it'}, el('div', {className: 'pic ticon', textContent: '21°'}), el('span', {}, 'Météo')), {type: 'weather'}), source(el('button', {className: 'it'}, el('div', {className: 'pic ticon', textContent: '📅'}), el('span', {}, 'Agenda Google')), {type: 'agenda'}),
      ...(db.playlists.length ? [el('h2', {textContent: 'Listes de lecture'})] : []),
      ...db.playlists.map(p => source(el('button', {className: 'it'}, pic(byId(db.media, p.items[0]?.mediaId)), el('span', {}, p.name, el('small', {textContent: p.items.length + (p.items.length > 1 ? ' fichiers' : ' fichier')}))), {type: 'playlist', id: p.id})),
      el('h2', {textContent: 'Fichiers'}), files.node);
    files.draw();
  }

  // ---------- Modèles ----------
  function drawModels() {
    models.replaceChildren(...MODELS.map(([name, wide, tall]) => {
      const rects = scene.portrait && tall || wide;
      return el('button', {className: 'l', onclick: () => apply(rects)}, el('span', {className: 'mini', style: scene.portrait ? 'width:16px;height:28px' : ''}, rects.map(r => el('i', {style: `left:${r[0]}%;top:${r[1]}%;width:${r[2]}%;height:${r[3]}%` + (r[4] ? ';background:#ffb81c' : '')}))), name);
    }), el('button', {className: 'l', textContent: 'Ajouter une zone', onclick: () => { const z = blank(30, 30, 40, 40); scene.zones.push(z); selected = z.id; commit(); }}));
  }
  function apply(rects) {
    const texts = scene.zones.filter(isText), over = scene.zones.filter(isWidget), others = scene.zones.filter(z => !isText(z) && !isWidget(z) && z.type !== 'empty');
    scene.zones = rects.map(([x, y, w, h, kind]) => {
      const old = kind ? texts.shift() : others.shift(), z = Object.assign(old || blank(), {x, y, w, h});
      if (kind && !old) Object.assign(z, {type: 'ticker', text: 'Votre texte défile ici', size: 5});
      return z;
    }).concat(over); // l'heure et la météo restent où elles sont
    const lost = texts.length + others.length;
    selected = scene.zones[0].id; commit();
    if (lost) say(lost > 1 ? lost + ' contenus n’ont plus de place dans ce modèle.' : 'Un contenu n’a plus de place dans ce modèle.', 'Annuler', () => travel(undo, redo));
  }

  // ---------- Zone de travail ----------
  function draw(redrawProps = true) {
    undoB.disabled = !undo.length; redoB.disabled = !redo.length;
    canvas = stage(scene); canvas.tabIndex = -1;
    canvas.onpointerdown = e => { if (e.target === canvas) { selected = null; draw(); } };
    for (const z of scene.zones) {
      const n = still(z); n.dataset.id = z.id; n.tabIndex = 0; n.setAttribute('role', 'button'); n.ariaLabel = 'Zone ' + (scene.zones.indexOf(z) + 1);
      if (z.type === 'empty') n.append('Déposez un contenu ici');
      if (z.id === selected) n.classList.add('sel');
      n.onpointerdown = e => grab(e, z, 'move');
      n.onkeydown = e => key(e, z);
      canvas.append(n);
    }
    handles(); dropOn(canvas); board.replaceChildren(canvas); drawModels();
    if (redrawProps) properties();
  }
  function handles() {
    canvas.querySelectorAll('.h').forEach(h => h.remove());
    const z = zone(); if (!z) return;
    for (const d of ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w']) {
      const h = el('div', {className: 'h'}); h.dataset.d = d;
      h.style.left = (d.includes('w') ? z.x : d.includes('e') ? z.x + z.w : z.x + z.w / 2) + '%';
      h.style.top = (d.includes('n') ? z.y : d.includes('s') ? z.y + z.h : z.y + z.h / 2) + '%';
      h.style.cursor = d + '-resize';
      h.onpointerdown = e => grab(e, z, d);
      canvas.append(h);
    }
  }
  function grab(e, z, mode) {
    if (e.button) return;
    e.preventDefault(); e.stopPropagation();
    document.activeElement?.blur?.();
    if (selected !== z.id) { selected = z.id; draw(); }
    const node = canvas.querySelector(`[data-id="${z.id}"]`), r = canvas.getBoundingClientRect(), o = {...z}, others = scene.zones.filter(k => k !== z);
    node.focus({preventScroll: true});
    const xs = [0, 50, 100, ...others.flatMap(k => [k.x, k.x + k.w])], ys = [0, 50, 100, ...others.flatMap(k => [k.y, k.y + k.h])];
    const near = (v, list) => list.reduce((b, s) => Math.abs(s - v) < Math.abs(b - v) ? s : b, Infinity);
    const snap = (v, list, tol) => { const s = near(v, list); return Math.abs(s - v) <= tol ? s : null; };
    let moved = false; moving = true;
    const onMove = ev => {
      const px = ev.clientX - e.clientX, py = ev.clientY - e.clientY;
      if (!moved && Math.hypot(px, py) < 4) return; // un simple clic ne déplace rien
      moved = true;
      const dx = px / r.width * 100, dy = py / r.height * 100, tx = ev.altKey ? 0 : 800 / r.width, ty = ev.altKey ? 0 : 800 / r.height, guides = [];
      if (mode === 'move') {
        let x = clamp(o.x + dx, 0, 100 - o.w), y = clamp(o.y + dy, 0, 100 - o.h);
        for (const off of [0, o.w, o.w / 2]) { const s = snap(x + off, xs, tx); if (s !== null && s - off >= -.01 && s - off + o.w <= 100.01) { x = s - off; guides.push(['v', s]); break; } }
        for (const off of [0, o.h, o.h / 2]) { const s = snap(y + off, ys, ty); if (s !== null && s - off >= -.01 && s - off + o.h <= 100.01) { y = s - off; guides.push(['hz', s]); break; } }
        z.x = x; z.y = y;
      } else {
        let l = o.x, t = o.y, ri = o.x + o.w, b = o.y + o.h;
        const sx = v => { const s = snap(v, xs, tx); if (s !== null) guides.push(['v', s]); return s ?? v; }, sy = v => { const s = snap(v, ys, ty); if (s !== null) guides.push(['hz', s]); return s ?? v; };
        if (mode.includes('w')) l = clamp(sx(l + dx), 0, ri - 4); if (mode.includes('e')) ri = clamp(sx(ri + dx), l + 4, 100);
        if (mode.includes('n')) t = clamp(sy(t + dy), 0, b - 4); if (mode.includes('s')) b = clamp(sy(b + dy), t + 4, 100);
        Object.assign(z, {x: l, y: t, w: ri - l, h: b - t});
      }
      place(node, z); handles();
      canvas.querySelectorAll('.guide').forEach(g => g.remove());
      for (const [c, at] of guides) { const g = el('div', {className: 'guide ' + c}); g.style[c === 'v' ? 'left' : 'top'] = at + '%'; canvas.append(g); }
    };
    const end = () => {
      moving = false;
      removeEventListener('pointermove', onMove); removeEventListener('pointerup', end); removeEventListener('pointercancel', end);
      if (moved) { for (const k of ['x', 'y', 'w', 'h']) z[k] = Math.round(z[k] * 100) / 100; commit(); }
    };
    addEventListener('pointermove', onMove); addEventListener('pointerup', end); addEventListener('pointercancel', end);
  }
  function key(e, z) {
    const d = {ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1]}[e.key];
    if (e.key === 'Delete' || e.key === 'Backspace') remove(z);
    else if (e.key === 'Enter' || e.key === ' ') { selected = z.id; draw(); }
    else if (d) { selected = z.id; z.x = clamp(z.x + d[0], 0, 100 - z.w); z.y = clamp(z.y + d[1], 0, 100 - z.h); commit(); canvas.querySelector('.sel')?.focus(); }
    else return;
    e.preventDefault();
  }
  const remove = z => { scene.zones.splice(scene.zones.indexOf(z), 1); selected = null; commit(); };

  // ---------- Réglages ----------
  function properties() {
    const z = zone();
    if (!z) return props.replaceChildren(el('h2', {textContent: 'Composition'}), el('p', {textContent: 'Cliquez sur une zone pour la régler.'}),
      field('Orientation de l’écran', select({'': 'Paysage', 1: 'Portrait'}, scene.portrait ? '1' : '', v => { scene.portrait = !!v; commit(); })), field('Couleur du fond', color(scene, 'background')));
    const kids = [el('h2', {textContent: 'Zone ' + (scene.zones.indexOf(z) + 1)})];
    if (z.type === 'empty') kids.push(el('p', {textContent: 'Glissez un média, une liste ou un texte dans cette zone. Vous pouvez aussi y déposer des fichiers de votre PC.'}));
    if (isText(z)) {
      const area = el('textarea', {rows: z.type === 'ticker' ? 4 : 3, value: z.text, maxLength: 2000, oninput: () => { z.text = area.value; commit(false); }});
      if (z.type === 'ticker') kids.push(field('Défilement', select({left: 'Vers la gauche', right: 'Vers la droite', bounce: 'Aller-retour', up: 'Vers le haut', lines: 'Une phrase à la fois, qui monte', fade: 'Une phrase à la fois, en fondu'}, z.scroll || 'left', v => { z.scroll = v; commit(); }), 'Pour « Une phrase à la fois », écrivez une phrase par ligne. Cliquez sur Aperçu pour voir le mouvement.'));
      kids.push(field('Texte', area), field('Taille', range(z, 'size', 2, 20)));
      if (z.type === 'ticker') kids.push(field('Vitesse', select({1: 'Lente', 2: 'Normale', 3: 'Rapide'}, z.speed, v => { z.speed = +v; commit(); })));
      kids.push(...colors(z));
    }
    if (z.type === 'clock') kids.push(field('Afficher', select({both: 'Heure et date', time: 'Heure seule', date: 'Date seule'}, z.clock, v => { z.clock = v; commit(); })), ...(z.clock === 'date' ? [] : [looks(z), ...(z.look === 'words' ? [] : [check('Afficher les secondes', z, 'showSeconds')])]), ...colors(z));
    if (z.type === 'agenda') kids.push(...calendar(z), ...colors(z));
    if (z.type === 'weather') kids.push(...city(z), field('Prévisions', select({0: 'Aujourd’hui seulement', 1: '1 jour', 2: '2 jours', 3: '3 jours'}, z.days, v => { z.days = +v; commit(); })), ...colors(z));
    if (z.type === 'media' || z.type === 'playlist') {
      const m = byId(db.media, z.mediaId), p = byId(db.playlists, z.playlistId);
      kids.push(el('p', {textContent: m ? `${m.name} (${kindName(m)})` + (m.status === 'ready' ? '' : '. Conversion en cours : ce fichier s’affichera dès qu’il sera prêt.') : p ? `Liste « ${p.name} »` : ''}));
      if (m?.kind === 'pdf' && m.files.length > 1) kids.push(field('Durée de chaque page, en secondes', el('input', {type: 'number', min: 1, max: 3600, value: z.seconds, onchange: e => { z.seconds = clamp(Math.round(+e.target.value) || 10, 1, 3600); commit(); }})));
      if (p || m?.kind === 'pdf' && m.files.length > 1) kids.push(field('Passage au contenu suivant', select({fade: 'Fondu', slide: 'Glissement vers la gauche', up: 'Glissement vers le haut', zoom: 'Zoom', none: 'Direct, sans effet'}, z.transition || (z.fade ? 'fade' : 'none'), v => { z.transition = v; z.fade = v !== 'none'; commit(); })));
      kids.push(field('Affichage', select({cover: 'Remplir la zone', contain: 'Montrer en entier'}, z.fit, v => { z.fit = v; commit(); }), '« Remplir la zone » coupe parfois les bords. « Montrer en entier » laisse parfois des bandes autour.'));
      const more = el('details', {}, el('summary', {textContent: 'Réglages avancés'}), check('Son des vidéos', z, 'sound'));
      kids.push(more);
    }
    kids.push(el('button', {className: 'l', textContent: 'Supprimer la zone', onclick: () => remove(z)}));
    props.replaceChildren(...kids);
  }
  const colors = z => [field('Couleur du texte', color(z, 'color')), el('div', {className: 'lab'}, check('Sans fond (posé sur le contenu)', z, 'clear', true), tip('Le texte ou le widget se pose directement sur l’image ou la vidéo placée dessous. Choisissez alors une couleur qui se lit bien.')), ...(z.clear ? [] : [field('Couleur du fond', color(z, 'background'))])];
  const LOOKS = {digital: 'Numérique', analog: 'À aiguilles', numbers: 'À chiffres', flip: 'À volets', led: 'Réveil', words: 'En lettres'};
  const looks = z => el('div', {className: 'looks', role: 'radiogroup', ariaLabel: 'Type d’horloge'}, Object.entries(LOOKS).map(([k, t]) => {
    const face = still({...blank(0, 0, 100, 100), type: 'clock', clock: 'time', look: k, color: '#ffffff', background: '#12262f'}), on = (z.look || 'digital') === k;
    return el('button', {type: 'button', className: 'look' + (on ? ' on' : ''), ariaLabel: t, onclick: () => { z.look = k; commit(); }}, el('div', {className: 'lookpic'}, face), t);
  }));
  function calendar(z) {
    const a = byId(db.agendas, z.agendaId), name = el('input', {maxLength: 80, placeholder: 'Évènements'}), address = el('input', {type: 'password', autocomplete: 'off', maxLength: 600, placeholder: 'https://calendar.google.com/calendar/ical/…'});
    const add = el('button', {type: 'button', className: 'l', textContent: 'Ajouter cet agenda', onclick: run(async () => {
      add.disabled = true; add.textContent = 'Lecture de l’agenda…';
      try { const r = await api('POST', '/api/admin/agendas', {name: name.value, address: address.value}); await reload(); z.agendaId = r.id; commit(); say('Agenda ajouté.'); } finally { add.disabled = false; add.textContent = 'Ajouter cet agenda'; }
    })});
    const setup = el('div', {className: 'props'}, field('Nom affiché', name), field('Adresse secrète au format iCal', address, 'Dans Google Agenda : paramètres de l’agenda, « Intégrer l’agenda ». L’agenda n’a pas besoin d’être public. Cette adresse vaut un mot de passe : elle reste sur le serveur et n’est plus jamais montrée.'), add);
    const remove = a && el('button', {type: 'button', className: 'l', textContent: 'Retirer « ' + a.name + ' » de SignTower', onclick: run(async () => { const old = z.agendaId; z.agendaId = null; commit(); try { await flush(); await api('DELETE', '/api/admin/agendas/' + old); await reload(); z.agendaId = null; commit(); say('Agenda retiré.'); } catch (x) { z.agendaId = old; commit(); throw x; } })});
    return [...(db.agendas.length ? [field('Agenda', select({...(a ? {} : {'': 'Choisissez'}), ...Object.fromEntries(db.agendas.map(x => [x.id, x.name]))}, a?.id ?? '', v => { z.agendaId = v || null; commit(); }))] : []),
      a?.error && el('p', {style: 'color:var(--red)', textContent: a.error}),
      db.agendas.length ? el('details', {}, el('summary', {textContent: 'Ajouter ou retirer un agenda'}), setup, remove || '') : setup,
      ...(a ? [field('Présentation', select({list: 'Prochains évènements', day: 'Programme du jour', next: 'Le prochain évènement, en grand'}, z.agendaView || 'list', v => { z.agendaView = v; commit(); })),
        ...(z.agendaView === 'day' ? [] : [field('Période', select({1: 'Aujourd’hui', 7: '7 jours', 14: '14 jours', 31: '1 mois'}, z.agendaDays, v => { z.agendaDays = +v; commit(); }))]),
        ...(z.agendaView === 'next' ? [] : [field('Titre', el('input', {value: z.agendaTitle ?? '', maxLength: 80, placeholder: a.name, onchange: e => { z.agendaTitle = e.target.value; commit(false); }})), field('Taille du texte', range(z, 'size', 2, 14))]), check('Afficher le lieu', z, 'showPlace')] : [])].filter(Boolean);
  }
  function city(z) {
    const q = el('input', {type: 'search', placeholder: 'Nom de la ville', value: z.city}), list = el('div', {className: 'found'}); let wait = 0, turn = 0;
    const search = run(async () => {
      const me = ++turn; if (q.value.trim().length < 2) return list.replaceChildren();
      const found = await api('GET', '/api/admin/cities?q=' + encodeURIComponent(q.value)); if (me !== turn) return;
      list.replaceChildren(...found.map(c => el('button', {type: 'button', className: 'l', textContent: c.name + (c.region ? ' (' + c.region + ')' : ''), onclick: () => { Object.assign(z, {city: c.name, lat: c.lat, lon: c.lon}); commit(); }})), ...(found.length ? [] : ['Aucune ville trouvée.']));
    });
    q.oninput = () => { clearTimeout(wait); wait = setTimeout(search, 200); };
    if (db.weatherReady && db.me.role !== 'admin') return [field('Ville', q), list];
    if (!db.weatherReady && db.me.role !== 'admin') return [field('Ville', q), list, el('p', {textContent: 'La météo n’est pas encore activée. Demandez à un administrateur de l’activer ici.'})];
    const who = el('input', {value: db.weatherContact ?? '', maxLength: 100, placeholder: 'informatique@exemple.fr'});
    const setup = el('div', {className: 'props'}, el('p', {textContent: 'Le service météo norvégien est gratuit, même pour un usage professionnel. Il demande une adresse de contact, de préférence celle d’un service. Elle lui est transmise avec chaque demande.'}), field('Adresse de contact', who),
      el('button', {type: 'button', className: 'l', textContent: db.weatherReady ? 'Changer l’adresse' : 'Activer la météo', onclick: run(async () => { await api('PUT', '/api/admin/weather', {contact: who.value}); Object.assign(db, {weatherReady: true, weatherContact: who.value.trim()}); say('Météo activée. Elle arrive dans quelques secondes.'); draw(); })}));
    return [field('Ville', q), list, db.weatherReady ? el('details', {}, el('summary', {textContent: 'Contact du service météo'}), setup) : setup];
  }
  const field = (t, c, help) => el('label', {}, help ? el('span', {className: 'lab'}, t, tip(help)) : t, c);
  const select = (o, v, f) => { const s = el('select', {onchange: () => f(s.value)}, Object.entries(o).map(([k, t]) => el('option', {value: k, textContent: t}))); s.value = v; return s; };
  const color = (o, k) => el('input', {type: 'color', value: o[k], onchange: e => { o[k] = e.target.value; commit(false); }});
  const range = (z, k, min, max) => el('input', {type: 'range', min, max, value: z[k], oninput: e => { z[k] = +e.target.value; draw(false); }, onchange: () => commit(false)});
  const check = (t, z, k, all = false) => el('label', {className: 'i', style: 'margin-top:10px'}, el('input', {type: 'checkbox', checked: z[k], onchange: e => { z[k] = e.target.checked; commit(all); }}), t);

  // ---------- Aperçu et publication ----------
  const preview = run(async () => {
    await flush();
    const f = el('iframe', {src: '/player.html?apercu=' + layout.id, title: 'Aperçu'});
    if (scene.portrait) f.style.cssText = 'aspect-ratio:9/16;height:75vh;width:auto;display:block;margin:auto';
    const d = box('Aperçu', f, el('div', {className: 'foot'}, el('button', {className: 'b', textContent: 'Fermer', onclick: () => d.close()}))); d.classList.add('big');
  });
  const verb = db.me.asks ? 'Proposer' : 'Publier';
  const publish = run(async () => {
    await flush();
    const boxes = db.screens.map(s => {
      const other = s.layoutId && s.layoutId !== layout.id && byId(db.layouts, s.layoutId)?.name;
      const c = el('input', {type: 'checkbox', value: s.id, checked: s.layoutId === layout.id || db.screens.length === 1});
      return el('label', {className: 'i'}, c, s.login + (other ? ` (affiche « ${other} »)` : ''));
    });
    const f = el('form', {}, el('p', {style: 'margin:8px 0 0', textContent: boxes.length ? 'Sur quels écrans cette composition est-elle la présentation permanente ?' : 'Aucun écran pour l’instant. Ajoutez-en un dans l’onglet Écrans.'}), ...boxes,
      el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => d.close()}), el('button', {className: 'b', textContent: verb})));
    f.onsubmit = run(async () => {
      const screenIds = [...f.querySelectorAll('input:checked')].map(i => i.value);
      const r = await api('POST', `/api/admin/layouts/${layout.id}/publish`, {screenIds});
      if (r?.waiting) { d.close(); return say('Envoyé. Un administrateur doit l’accepter avant l’affichage. Suivez-le dans « Mes propositions ».'); }
      for (const s of db.screens) s.layoutId = screenIds.includes(s.id) ? layout.id : s.layoutId === layout.id ? null : s.layoutId;
      d.close(); say(screenIds.length ? 'Publié. L’affichage change dans quelques secondes.' : 'Publié, sans écran associé. Vous pouvez la programmer sur une tranche horaire.');
    });
    const d = box(verb + ' « ' + (title.value || layout.name) + ' »', f);
  });

  const keys = e => {
    if (!(e.ctrlKey || e.metaKey) || /INPUT|TEXTAREA|SELECT/.test(document.activeElement?.tagName) || document.querySelector('dialog[open]')) return;
    const k = e.key.toLowerCase();
    if (k === 'z' && !e.shiftKey) travel(undo, redo); else if (k === 'y' || k === 'z') travel(redo, undo); else return;
    e.preventDefault();
  };
  // Un fichier lâché à côté d'une zone ne doit pas remplacer la page.
  const guard = e => { if (e.dataTransfer?.types.includes('Files')) e.preventDefault(); };
  const unload = e => { if (timer) e.preventDefault(); };
  addEventListener('keydown', keys); addEventListener('dragover', guard); addEventListener('drop', guard); addEventListener('beforeunload', unload);
  root.replaceChildren(el('div', {className: 'edbar'}, el('button', {className: 'l', textContent: 'Retour', onclick: back}), title, status, el('div', {className: 'sp'}), undoB, redoB, el('button', {className: 'l', textContent: 'Aperçu', onclick: preview}), el('button', {className: 'b', textContent: verb, onclick: publish}), tip('Votre travail s’enregistre tout seul. ' + (db.me.asks ? 'Les écrans changent seulement quand un administrateur accepte votre proposition.' : 'Les écrans changent seulement quand vous publiez.'))),
    el('div', {className: 'ed'}, pal, el('div', {className: 'board'}, models, board, el('p', {style: 'margin:0;font-size:15px', textContent: 'Tirez les points pour redimensionner. Cliquez à côté de l’écran pour régler son orientation et son fond.'})), props));
  board.parentElement.onpointerdown = e => { if (e.target === e.currentTarget || e.target === board) { selected = null; draw(); } };
  palette(); draw(); loop();
  return async () => {
    gone = true; clearTimeout(watch);
    removeEventListener('keydown', keys); removeEventListener('dragover', guard); removeEventListener('drop', guard); removeEventListener('beforeunload', unload);
    if (timer) await flush(); else await saving;
  };
}
