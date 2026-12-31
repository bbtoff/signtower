import {el, db, byId, say, api, run, reload, send, sendAll, kindName, pic, box, size, ACCEPT} from './util.js';

const remember = (k, v) => { try { localStorage.setItem(k, v); } catch {} }, recall = (k, d) => { try { return localStorage.getItem(k) || d; } catch { return d; } };
let here = null, query = '', view = recall('rv-vue', 'icons'), sort = recall('rv-tri', 'name'), down = recall('rv-sens', '') === '1', clip = null, before = [], after = [], closed = new Set();
const chosen = new Set(); // « d:… » pour un dossier, « m:… » pour un fichier
const collate = (a, b) => a.localeCompare(b, 'fr', {numeric: true});
export const path = id => { const p = []; for (let f = byId(db.folders, id); f; f = byId(db.folders, f.parentId)) p.unshift(f); return p; };
export function folderOptions(first) {
  const out = [el('option', {value: '', textContent: first})];
  const walk = (parent, depth) => db.folders.filter(f => f.parentId === parent).sort((a, b) => collate(a.name, b.name)).forEach(f => { out.push(el('option', {value: f.id, textContent: ' '.repeat(depth * 4) + f.name})); walk(f.id, depth + 1); });
  walk(null, 0);
  return out;
}
const longDay = d => new Date(d + 'T12:00').toLocaleDateString('fr-FR', {day: 'numeric', month: 'long'});
const several = (n, one, many) => n > 1 ? n + ' ' + many : '1 ' + one;
const home = m => byId(db.folders, m.folderId)?.id ?? null;
const inside = id => [...db.media.filter(m => home(m) === id), ...db.folders.filter(f => f.parentId === id).flatMap(f => inside(f.id))];

/** Menu posé à un endroit de la page. Chaque ligne : [texte, action, raccourci, inactif] ou null pour un trait. */
function menu(x, y, rows) {
  document.querySelector('.menu')?.close();
  const m = el('div', {className: 'menu'}), back = document.activeElement; m.setAttribute('role', 'menu');
  m.close = () => { m.remove(); removeEventListener('pointerdown', away, true); removeEventListener('blur', m.close); };
  const away = e => { if (!m.contains(e.target)) m.close(); };
  m.append(...rows.map(r => !r ? el('hr') : el('button', {disabled: !!r[3], onclick: () => { m.close(); back?.focus?.({preventScroll: true}); r[1](); }}, el('span', {textContent: r[0]}), r[2] ? el('kbd', {textContent: r[2]}) : '')));
  m.querySelectorAll('button').forEach(b => b.setAttribute('role', 'menuitem'));
  m.onkeydown = e => {
    e.stopPropagation(); const all = [...m.querySelectorAll('button:enabled')], i = all.indexOf(document.activeElement);
    if (e.key === 'Escape') { m.close(); back?.focus?.({preventScroll: true}); }
    else if (e.key === 'ArrowDown') all[(i + 1) % all.length]?.focus(); else if (e.key === 'ArrowUp') all[(i - 1 + all.length) % all.length]?.focus(); else return;
    e.preventDefault();
  };
  m.oncontextmenu = e => e.preventDefault();
  document.body.append(m);
  m.style.left = Math.max(4, Math.min(x, innerWidth - m.offsetWidth - 6)) + 'px'; m.style.top = Math.max(4, Math.min(y, innerHeight - m.offsetHeight - 6)) + 'px';
  m.querySelector('button:enabled')?.focus();
  addEventListener('pointerdown', away, true); addEventListener('blur', m.close);
}
const under = (b, rows) => { const r = b.getBoundingClientRect(); menu(r.left, r.bottom + 4, rows); };

/** Explorateur de fichiers. Rend une fonction qui actualise l'affichage. */
export function filesPage(main, openPlaylist) {
  if (here && !byId(db.folders, here)) here = null;
  chosen.clear();
  let dragged = null, renaming = false, anchor = null, cursor = null, shown = [], undo = null;
  const crumbs = el('div', {className: 'crumbs'}), tools = el('div', {className: 'xtools'}), tree = el('div', {className: 'xtree'}), pane = el('div', {className: 'xpane', tabIndex: 0}), foot = el('div', {className: 'xfoot'}), info = el('span'), notice = el('div');
  pane.setAttribute('role', 'listbox'); pane.setAttribute('aria-multiselectable', 'true'); pane.ariaLabel = 'Contenu du dossier';
  const again = async () => { await reload(); draw(); };
  const act = f => run(async () => { try { await f(); } finally { await again(); } });
  const media = () => [...chosen].filter(k => k[0] === 'm').map(k => byId(db.media, k.slice(2))).filter(Boolean), folders = () => [...chosen].filter(k => k[0] === 'd').map(k => byId(db.folders, k.slice(2))).filter(Boolean);
  const picked = () => ({ids: media().map(m => m.id), folders: folders().map(f => f.id)});
  const count = p => p.ids.length + p.folders.length;

  // ---------- Se déplacer ----------
  const go = (id, trace = true) => { if (id === here && !query) return; if (trace) { before.push(here); after = []; } here = id; query = search.value = ''; chosen.clear(); anchor = cursor = null; draw(); pane.scrollTop = 0; };
  const travel = (from, to) => { while (from.length) { const id = from.pop(); if (id === null || byId(db.folders, id)) { to.push(here); return go(id, false); } } };
  const up = () => { if (here) { const was = here; go(byId(db.folders, here).parentId); select('d:' + was); } };

  // ---------- Envoi, dossiers du PC compris ----------
  const pick = el('input', {type: 'file', multiple: true, accept: ACCEPT, className: 'upfile'});
  const told = done => { const wait = done.filter(d => d.status === 'waiting'); if (wait.length) say(wait.length > 1 ? `${wait.length} fichiers sont en cours de conversion. Cela peut prendre du temps. Ils seront bientôt disponibles.` : `« ${wait[0].name} » est en cours de conversion. Cela peut prendre du temps. Il sera bientôt disponible.`, 'Choisir une date de fin', () => expire(done.map(d => d.id))); else if (done.length) say(done.length > 1 ? `${done.length} fichiers importés.` : `« ${done[0].name} » est importé.`, 'Choisir une date de fin', () => expire(done.map(d => d.id))); };
  const upload = run(async ({files, to}) => { const done = await sendAll(files, t => info.textContent = t, to); info.textContent = ''; draw(); told(done); });
  pick.onchange = () => { const files = [...pick.files]; pick.value = ''; upload({files, to: here}); };
  const receive = run(async ({entries, files, to}) => {
    if (!entries.some(e => e?.isDirectory)) return upload({files, to});
    const done = [], list = d => new Promise((ok, ko) => { const r = d.createReader(), all = []; const next = () => r.readEntries(x => x.length ? (all.push(...x), next()) : ok(all), ko); next(); });
    const put = async (e, folder) => {
      if (e.isFile) return done.push(...await sendAll([await new Promise((ok, ko) => e.file(ok, ko))], t => info.textContent = t, folder));
      const known = db.folders.find(f => f.parentId === folder && !f.name.localeCompare(e.name, 'fr', {sensitivity: 'accent'}));
      const id = known?.id ?? (await api('POST', '/api/admin/folders', {name: e.name.slice(0, 80), parentId: folder})).id;
      await reload(); for (const k of await list(e)) await put(k, id);
    };
    for (const e of entries.filter(Boolean)) await put(e, to);
    info.textContent = ''; await again(); told(done);
  });

  // ---------- Actions ----------
  const move = (what, folderId) => act(async () => {
    const old = [...what.ids.map(id => ['ids', id, home(byId(db.media, id))]), ...what.folders.map(id => ['folders', id, byId(db.folders, id).parentId])].filter(o => o[2] !== folderId);
    if (!old.length) return;
    await api('POST', '/api/admin/items/move', {...what, folderId}); chosen.clear();
    undo = async () => { for (const to of new Set(old.map(o => o[2]))) await api('POST', '/api/admin/items/move', {ids: old.filter(o => o[2] === to && o[0] === 'ids').map(o => o[1]), folders: old.filter(o => o[2] === to && o[0] === 'folders').map(o => o[1]), folderId: to}); };
    say(several(old.length, 'élément déplacé.', 'éléments déplacés.'), 'Annuler', back);
  })();
  const copy = (what, folderId) => act(async () => { const n = await api('POST', '/api/admin/items/copy', {...what, folderId}); chosen.clear(); say(several(n.copied, 'fichier copié.', 'fichiers copiés.')); })();
  const back = () => { const u = undo; undo = null; if (u) act(async () => { await u(); say('Annulé.'); })(); };
  const paste = () => { if (!clip) return; const c = clip; if (c.cut) { clip = null; move(c.what, here); } else copy(c.what, here); };
  const hold = cut => { const what = picked(); if (!count(what)) return; clip = {cut, what}; draw(); say(cut ? 'Ouvrez le dossier de destination, puis collez (Ctrl + V).' : 'Copié. Collez avec Ctrl + V.'); };
  const newFolder = act(async () => {
    const taken = new Set(db.folders.filter(f => f.parentId === here).map(f => f.name.toLowerCase())); let name = 'Nouveau dossier'; for (let i = 2; taken.has(name.toLowerCase()); i++) name = `Nouveau dossier (${i})`;
    const {id} = await api('POST', '/api/admin/folders', {name, parentId: here}); await reload(); query = search.value = ''; chosen.clear(); draw(); select('d:' + id); setTimeout(rename);
  });
  function rename() { // sur place, comme dans Windows
    const key = chosen.size === 1 && [...chosen][0], node = key && pane.querySelector(`[data-key="${key}"]`), it = key && byId(key[0] === 'd' ? db.folders : db.media, key.slice(2)); if (!node || !it) return;
    const label = node.querySelector('.nm'), i = el('input', {value: it.name, maxLength: 80, ariaLabel: 'Nouveau nom', className: 'rn'}); renaming = true; label.replaceWith(i); i.focus(); i.select(); node.draggable = false;
    let over = false;
    const end = async save => {
      if (over) return; over = true; renaming = false; const name = i.value.trim(), old = it.name;
      if (!save || !name || name === old) { draw(); return pane.focus({preventScroll: true}); }
      const put = n => key[0] === 'd' ? api('PUT', '/api/admin/folders/' + it.id, {name: n, parentId: it.parentId}) : api('PUT', '/api/admin/media/' + it.id, {name: n});
      await act(async () => { await put(name); undo = () => put(old); })(); pane.focus({preventScroll: true});
    };
    i.onblur = () => end(true); i.onpointerdown = i.onclick = i.ondblclick = e => e.stopPropagation();
    i.onkeydown = e => { e.stopPropagation(); if (e.key === 'Enter') end(true); else if (e.key === 'Escape') end(false); };
  }
  function erase() {
    const what = picked(), n = count(what); if (!n) return;
    const deep = folders().reduce((t, f) => t + inside(f.id).length, 0), one = n === 1 && (media()[0] ?? folders()[0]);
    const f = el('form', {}, el('p', {style: 'margin:10px 0 0', textContent: (one ? `« ${one.name} » sera supprimé` : `${n} éléments seront supprimés`) + (deep ? `, avec ${several(deep, 'fichier rangé dedans', 'fichiers rangés dedans')}` : '') + '. Il n’y a pas de corbeille : la suppression est définitive.'}),
      el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => d.close()}), el('button', {className: 'b danger', textContent: 'Supprimer'})));
    f.onsubmit = act(async () => {
      d.close(); const r = await api('POST', '/api/admin/items/delete', what); chosen.clear(); if (clip?.cut) clip = null;
      if (r.kept.length) box('Certains fichiers sont encore utilisés', el('p', {style: 'margin:10px 0', textContent: 'Ils n’ont pas été supprimés, pour ne pas laisser un trou à l’écran :'}), el('ul', {className: 'kept'}, r.kept.map(k => el('li', {}, el('b', {textContent: k.name}), ' : ' + k.where.join(', ')))), el('div', {className: 'foot'}, el('button', {className: 'b', textContent: 'Compris', onclick: e => e.target.closest('dialog').close()})));
      else say(several(r.deleted, 'élément supprimé.', 'éléments supprimés.'));
    });
    const d = box('Supprimer ?', f);
  }
  function replace(one) {
    const i = el('input', {type: 'file', accept: ACCEPT});
    i.onchange = act(async () => {
      const r = await send(i.files[0], t => info.textContent = t, null, one.id); info.textContent = ''; chosen.clear();
      say(r.status === 'waiting' ? `La nouvelle version de « ${one.name} » est en cours de conversion. L’ancienne reste affichée jusque-là.` : `« ${one.name} » est remplacé partout où il est affiché.`);
    }); i.click();
  }
  /** Dernier jour d'affichage d'un ou de plusieurs fichiers. */
  function expire(ids) {
    if (!ids.length) return; const now = db.now.slice(0, 10), plus = (d, m = 0) => { const x = new Date(now + 'T12:00'); m ? x.setMonth(x.getMonth() + m) : x.setDate(x.getDate() + d); return x.toLocaleDateString('sv'); };
    const old = byId(db.media, ids[0])?.until, date = el('input', {type: 'date', min: now, value: old && old >= now ? old : plus(0, 1)});
    const save = until => act(async () => { await api('POST', '/api/admin/media/until', {ids, until}); d.close(); say(until ? `Affiché jusqu’au ${longDay(until)} inclus, puis retiré tout seul.` : 'Plus de date de fin.'); });
    const f = el('form', {className: 'props', onsubmit: e => { e.preventDefault(); if (date.value) save(date.value)(); }}, el('p', {style: 'margin:10px 0 0', textContent: `${ids.length > 1 ? `Ces ${ids.length} fichiers ne passeront plus` : 'Ce fichier ne passera plus'} à l’écran après cette date. ${ids.length > 1 ? 'Ils restent' : 'Il reste'} ici, et vous pouvez choisir une nouvelle date.`}),
      el('div', {className: 'row'}, [['1 semaine', plus(7)], ['2 semaines', plus(14)], ['1 mois', plus(0, 1)], ['3 mois', plus(0, 3)]].map(([t, v]) => el('button', {type: 'button', className: 'l', textContent: t, onclick: () => { date.value = v; }}))), el('label', {}, 'Dernier jour d’affichage', date),
      el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Sans date de fin', onclick: () => save(null)()}), el('button', {className: 'b', textContent: 'Enregistrer'})));
    const d = box('Jusqu’à quand l’afficher ?', f);
  }
  // ---------- Listes de lecture ----------
  const all = what => [...new Set([...what.ids.map(id => byId(db.media, id)), ...what.folders.flatMap(inside)].filter(m => m && m.status !== 'failed' && !m.replacesId).map(m => m.id))];
  const enlist = (what, list) => act(async () => {
    const ids = all(what); if (!ids.length) return say('Il n’y a aucun fichier à ajouter.');
    const p = list ?? await api('POST', '/api/admin/playlists', {name: 'Liste ' + (db.playlists.length + 1)}); await api('POST', `/api/admin/playlists/${p.id}/add`, {ids});
    say(`${several(ids.length, 'fichier ajouté', 'fichiers ajoutés')} à « ${p.name} ».`, 'Ouvrir la liste', () => openPlaylist(p.id));
  })();
  const listRows = what => [...[...db.playlists].sort((a, b) => collate(a.name, b.name)).map(p => [p.name, () => enlist(what, p), String(p.items.length)]), db.playlists.length ? null : undefined, ['Nouvelle liste avec ces fichiers', () => enlist(what)]].filter(r => r !== undefined);

  function open(m) {
    if (m.status !== 'ready') return;
    const src = '/media/' + m.files[0], style = 'width:100%;max-height:70vh;object-fit:contain;background:#0c2129;border-radius:8px;margin:14px 0';
    const d = box(m.name, m.kind === 'video' ? el('video', {src, controls: true, autoplay: true, muted: true, style}) : el('div', {style: 'max-height:74vh;overflow:auto'}, m.files.map(f => el('img', {src: '/media/' + f, alt: '', loading: 'lazy', style}))),
      el('div', {className: 'foot'}, el('button', {className: 'b', textContent: 'Fermer', onclick: () => d.close()})));
    d.classList.add('big');
  }
  const launch = key => key[0] === 'd' ? go(key.slice(2)) : open(byId(db.media, key.slice(2)));

  // ---------- Glisser et déposer ----------
  function target(node, id) { // un dossier, un nom du chemin ou une branche reçoit ce qu'on y dépose
    node.ondragover = e => { if (!dragged && !e.dataTransfer.types.includes('Files')) return; e.preventDefault(); e.stopPropagation(); if (dragged) e.dataTransfer.dropEffect = e.ctrlKey ? 'copy' : 'move'; node.classList.add('over2'); };
    node.ondragleave = () => node.classList.remove('over2');
    node.ondrop = e => {
      node.classList.remove('over2'); e.preventDefault(); e.stopPropagation(); const what = dragged; dragged = null;
      if (!what) return e.dataTransfer.files.length && receive({entries: [...e.dataTransfer.items].filter(i => i.kind === 'file').map(i => i.webkitGetAsEntry?.()), files: [...e.dataTransfer.files], to: id});
      if (what.folders.includes(id)) return; e.ctrlKey ? copy(what, id) : move(what, id);
    };
    return node;
  }
  function listTarget(node, p) {
    node.ondragover = e => { if (dragged) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; node.classList.add('over2'); } }; node.ondragleave = () => node.classList.remove('over2');
    node.ondrop = e => { e.preventDefault(); node.classList.remove('over2'); const what = dragged; dragged = null; if (what) enlist(what, p); };
    return node;
  }

  // ---------- Choix ----------
  function mark() {
    pane.querySelectorAll('[data-key]').forEach(n => { const on = chosen.has(n.dataset.key); n.classList.toggle('sel', on); n.classList.toggle('cur', n.dataset.key === cursor); n.setAttribute('aria-selected', on); });
    status(); bar();
  }
  function select(key, e) {
    if (e?.shiftKey && anchor && shown.includes(anchor)) { const a = shown.indexOf(anchor), b = shown.indexOf(key); if (!e.ctrlKey) chosen.clear(); shown.slice(Math.min(a, b), Math.max(a, b) + 1).forEach(k => chosen.add(k)); }
    else { if (e?.ctrlKey || e?.metaKey) chosen.has(key) ? chosen.delete(key) : chosen.add(key); else { chosen.clear(); chosen.add(key); } anchor = key; }
    cursor = key; mark(); pane.querySelector('.cur')?.scrollIntoView({block: 'nearest'});
  }
  function lasso(e) { // cadre tracé à la souris dans le vide
    if (e.button || e.target.closest('[data-key],.xhead,input')) return;
    const r = pane.getBoundingClientRect(); if (e.clientX > r.left + pane.clientWidth) return; // barre de défilement
    const keep = e.ctrlKey ? new Set(chosen) : new Set(), x0 = e.clientX - r.left + pane.scrollLeft, y0 = e.clientY - r.top + pane.scrollTop; let frame = null;
    if (!e.ctrlKey) { chosen.clear(); mark(); } pane.focus({preventScroll: true}); e.preventDefault();
    const onMove = ev => {
      const x = ev.clientX - r.left + pane.scrollLeft, y = ev.clientY - r.top + pane.scrollTop; if (!frame && Math.hypot(x - x0, y - y0) < 5) return;
      if (!frame) pane.append(frame = el('div', {className: 'lasso'}));
      const l = Math.min(x, x0), t = Math.min(y, y0), w = Math.abs(x - x0), h = Math.abs(y - y0); Object.assign(frame.style, {left: l + 'px', top: t + 'px', width: w + 'px', height: h + 'px'});
      chosen.clear(); keep.forEach(k => chosen.add(k));
      pane.querySelectorAll('[data-key]').forEach(n => { const b = n.getBoundingClientRect(), nx = b.left - r.left + pane.scrollLeft, ny = b.top - r.top + pane.scrollTop; if (nx < l + w && nx + b.width > l && ny < t + h && ny + b.height > t) chosen.add(n.dataset.key); });
      mark();
    };
    const end = () => { removeEventListener('pointermove', onMove); removeEventListener('pointerup', end); removeEventListener('pointercancel', end); frame?.remove(); };
    addEventListener('pointermove', onMove); addEventListener('pointerup', end); addEventListener('pointercancel', end);
  }
  pane.onpointerdown = lasso;
  target(pane, null);
  { // la cible est le dossier ouvert au moment du dépôt
    const over = pane.ondragover, leave = pane.ondragleave;
    pane.ondragover = e => { if (!dragged || e.ctrlKey || query) over(e); if (dragged) pane.classList.remove('over2'); };
    pane.ondrop = e => { const probe = target(el('div'), here); leave(); probe.ondrop(e); };
  }
  pane.onkeydown = e => {
    if (renaming || e.target !== pane) return; const k = e.key, ctrl = e.ctrlKey || e.metaKey, l = k.toLowerCase();
    if (k === 'F2') rename(); else if (k === 'Delete') erase(); else if (k === 'Enter' && chosen.size === 1) launch([...chosen][0]);
    else if (k === 'Backspace' || e.altKey && k === 'ArrowUp') up(); else if (e.altKey && k === 'ArrowLeft') travel(before, after); else if (e.altKey && k === 'ArrowRight') travel(after, before);
    else if (ctrl && l === 'a') { shown.forEach(x => chosen.add(x)); mark(); } else if (ctrl && l === 'x') hold(true); else if (ctrl && l === 'c') hold(false); else if (ctrl && l === 'v') paste(); else if (ctrl && l === 'z') back();
    else if (k === 'Escape') { chosen.clear(); if (clip?.cut) { clip = null; draw(); } mark(); }
    else if (k === 'ContextMenu' || e.shiftKey && k === 'F10') { const b = (pane.querySelector('.cur') ?? pane).getBoundingClientRect(); context(b.left + 30, b.top + 30); }
    else if (/^(Arrow|Home|End)/.test(k) && !e.altKey) {
      const nodes = [...pane.querySelectorAll('[data-key]')]; if (!nodes.length) return; const i = shown.indexOf(cursor), per = view === 'details' ? 1 : nodes.filter(n => n.offsetTop === nodes[0].offsetTop).length;
      const to = i < 0 ? 0 : k === 'Home' ? 0 : k === 'End' ? shown.length - 1 : i + ({ArrowLeft: -1, ArrowRight: 1, ArrowUp: -per, ArrowDown: per})[k]; if (to >= 0 && to < shown.length) select(shown[to], {shiftKey: e.shiftKey});
    }
    else if (k.length === 1 && k !== ' ' && !ctrl && !e.altKey) { const from = shown.indexOf(cursor) + 1, hit = [...shown.slice(from), ...shown.slice(0, from)].find(x => byId(x[0] === 'd' ? db.folders : db.media, x.slice(2)).name.toLowerCase().startsWith(l)); if (hit) select(hit); }
    else return;
    e.preventDefault();
  };
  function context(x, y) {
    const one = chosen.size === 1 && [...chosen][0], m = one && one[0] === 'm' && byId(db.media, one.slice(2)), what = picked(), n = count(what);
    if (!n) return menu(x, y, [['Importer des fichiers', () => pick.click()], ['Nouveau dossier', newFolder], null, ['Coller', paste, 'Ctrl + V', !clip], ['Annuler la dernière action', back, 'Ctrl + Z', !undo], null, ['Tout sélectionner', () => { shown.forEach(k => chosen.add(k)); mark(); }, 'Ctrl + A']]);
    menu(x, y, [...(one ? [['Ouvrir', () => launch(one), 'Entrée', m && m.status !== 'ready']] : []), ...(m?.status === 'failed' ? [['Réessayer la conversion', act(() => api('POST', `/api/admin/media/${m.id}/retry`))]] : []),
      ['Ajouter à une liste…', () => menu(x, y, listRows(what))], ...(what.ids.length ? [['Date de fin d’affichage…', () => expire(what.ids)]] : []), null, ['Couper', () => hold(true), 'Ctrl + X'], ['Copier', () => hold(false), 'Ctrl + C'], ['Coller', paste, 'Ctrl + V', !clip], null,
      ...(one ? [['Renommer', rename, 'F2']] : []), ...(m?.status === 'ready' && !db.me.asks ? [['Remplacer par une nouvelle version', () => replace(m)]] : []), ['Supprimer', erase, 'Suppr']]);
  }
  pane.oncontextmenu = e => {
    if (e.target.closest('input')) return; e.preventDefault(); const key = e.target.closest('[data-key]')?.dataset.key;
    if (key && !chosen.has(key)) select(key); else if (!key) { chosen.clear(); mark(); } context(e.clientX, e.clientY);
  };

  // ---------- Barre d'outils ----------
  const search = el('input', {type: 'search', placeholder: 'Rechercher', ariaLabel: 'Rechercher dans tous les dossiers', oninput: () => { query = search.value; chosen.clear(); draw(); }});
  const SORTS = {name: 'Nom', kind: 'Type', size: 'Taille', added: 'Date d’ajout'}, VIEWS = {icons: 'Grandes icônes', small: 'Petites icônes', details: 'Détails'};
  const order = k => { down = sort === k ? !down : k === 'size' || k === 'added'; sort = k; remember('rv-tri', k); remember('rv-sens', down ? '1' : ''); draw(); };
  const tool = (icon, text, click, off, always = true) => { const b = el('button', {className: 'l', disabled: !!off, onclick: e => click(e.currentTarget)}, el('i', {textContent: icon, ariaHidden: 'true'}), always ? text : ''); if (!always) b.title = b.ariaLabel = text; return b; };
  function bar() {
    const what = picked(), n = count(what);
    tools.replaceChildren(tool('📁', 'Nouveau dossier', newFolder), tool('⬆️', 'Importer', () => pick.click()), pick, el('span', {className: 'sepv'}),
      tool('✂️', 'Couper', () => hold(true), !n, false), tool('📄', 'Copier', () => hold(false), !n, false), tool('📋', 'Coller', paste, !clip, false), tool('✏️', 'Renommer', rename, n !== 1, false), tool('🗑️', 'Supprimer', erase, !n, false), el('span', {className: 'sepv'}),
      tool('🎞️', 'Ajouter à une liste', b => under(b, listRows(what)), !n), tool('📅', 'Date de fin', () => expire(what.ids), !what.ids.length), el('span', {className: 'sp'}),
      tool('↕️', 'Trier', b => under(b, Object.entries(SORTS).map(([k, t]) => [(sort === k ? '✓ ' : '') + t, () => order(k), sort === k ? (down ? '↓' : '↑') : '']))),
      tool('▦', 'Affichage', b => under(b, Object.entries(VIEWS).map(([k, t]) => [(view === k ? '✓ ' : '') + t, () => { view = k; remember('rv-vue', k); draw(); }]))));
  }
  function status() {
    const p = picked(), n = count(p), total = [...media(), ...folders().flatMap(f => inside(f.id))].reduce((t, m) => t + m.size, 0);
    foot.replaceChildren(el('span', {textContent: several(shown.length, 'élément', 'éléments').replace(/^1 (?=élément$)/, shown.length ? '1 ' : '0 ')}), n ? el('span', {textContent: several(n, 'élément sélectionné', 'éléments sélectionnés') + (total ? ', ' + size(total) : '')}) : '', info);
  }

  // ---------- Affichage ----------
  function branch(f, depth) {
    const kids = db.folders.filter(k => k.parentId === f.id).sort((a, b) => collate(a.name, b.name)), shut = closed.has(f.id);
    const b = target(el('button', {className: 'br' + (here === f.id && !query ? ' on' : ''), onclick: () => go(f.id), style: `padding-left:${8 + depth * 16}px`}, el('i', {textContent: kids.length ? shut ? '▸' : '▾' : '', onclick: e => { if (!kids.length) return; e.stopPropagation(); shut ? closed.delete(f.id) : closed.add(f.id); draw(); }}), '📁 ', el('span', {textContent: f.name})), f.id);
    return [b, ...(shut ? [] : kids.flatMap(k => branch(k, depth + 1)))];
  }
  function node(it, folder) {
    const key = (folder ? 'd:' : 'm:') + it.id, n = folder && inside(it.id).length, cut = clip?.cut && (folder ? clip.what.folders : clip.what.ids).includes(it.id);
    const place = query && (folder ? it.parentId : home(it)) ? path(folder ? it.parentId : home(it)).map(f => f.name).join(' › ') : '', kind = folder ? 'Dossier' : kindName(it), nm = el('span', {className: 'nm', textContent: it.name});
    const flags = folder ? [] : [it.until && el('span', {className: 'tag' + (it.expired ? ' warn' : ''), textContent: it.expired ? 'Date de fin passée (' + longDay(it.until) + ')' : 'Jusqu’au ' + longDay(it.until)}), it.replacesId && el('span', {className: 'tag', textContent: 'Remplacera « ' + (byId(db.media, it.replacesId)?.name ?? '') + ' »'}), it.note && it.status === 'ready' && el('span', {className: 'tag warn', textContent: view === 'details' ? 'À vérifier' : it.note, title: it.note}), it.status === 'failed' && view !== 'icons' && el('span', {className: 'tag bad', textContent: 'Échec', title: it.error ?? ''})];
    const face = folder ? el('div', {className: 'fold'}) : pic(it), day = folder ? '' : new Date(it.added).toLocaleString('fr-FR', {dateStyle: 'short', timeStyle: 'short'});
    const e = el('div', {className: (folder ? 'xi dir' : 'xi file') + (cut ? ' cutted' : ''), draggable: true, title: view === 'icons' ? '' : it.name}, face,
      ...(view === 'details' ? [el('div', {className: 'c1'}, nm, place && el('small', {textContent: place}), ...flags), el('span', {textContent: kind}), el('span', {textContent: folder ? several(n, 'fichier', 'fichiers').replace(/^1 fichier$/, n ? '1 fichier' : 'Vide') : size(it.size)}), el('span', {textContent: day})]
        : [el('div', {className: 'cap'}, nm, view === 'icons' && el('small', {textContent: folder ? n ? several(n, 'fichier', 'fichiers') : 'Vide' : `${kind}, ${size(it.size)}`}), place && el('small', {textContent: place}), ...flags)]));
    e.dataset.key = key; e.setAttribute('role', 'option'); e.ariaLabel = it.name; if (folder) target(e, it.id);
    e.onclick = v => { pane.focus({preventScroll: true}); select(key, v); }; e.ondblclick = () => launch(key);
    e.ondragstart = v => { if (!chosen.has(key)) select(key); dragged = picked(); v.dataTransfer.effectAllowed = 'copyMove'; v.dataTransfer.setData('text/plain', it.name); }; e.ondragend = () => { dragged = null; draw(); };
    return e;
  }
  function draw() {
    if (dragged || renaming) return;
    if (here && !byId(db.folders, here)) here = null;
    const keep = pane.scrollTop, q = query.trim().toLowerCase(), has = f => f.name.toLowerCase().includes(q), sign = down ? -1 : 1;
    crumbs.replaceChildren(tool('←', 'Page précédente', () => travel(before, after), !before.length, false), tool('→', 'Page suivante', () => travel(after, before), !after.length, false), tool('↑', 'Dossier parent', up, !here, false),
      el('div', {className: 'where'}, target(el('button', {textContent: 'Tous les fichiers', onclick: () => go(null)}), null), ...path(here).flatMap(f => ['›', target(el('button', {textContent: f.name, onclick: () => go(f.id)}), f.id)])), search);
    if (q && document.activeElement !== search) search.focus();
    tree.replaceChildren(target(el('button', {className: 'br' + (!here && !q ? ' on' : ''), onclick: () => go(null)}, el('i'), '🗂️ ', el('span', {textContent: 'Tous les fichiers'})), null), ...db.folders.filter(f => !f.parentId).sort((a, b) => collate(a.name, b.name)).flatMap(f => branch(f, 1)),
      el('h3', {textContent: 'Listes de lecture'}), ...[...db.playlists].sort((a, b) => collate(a.name, b.name)).map(p => listTarget(el('button', {className: 'br', title: 'Déposez des fichiers ici pour les ajouter', onclick: () => openPlaylist(p.id)}, '🎞️ ', el('span', {textContent: p.name}), el('small', {textContent: p.items.length})), p)),
      listTarget(el('button', {className: 'br new', title: 'Déposez des fichiers ici pour créer une liste', onclick: () => count(picked()) ? enlist(picked()) : say('Glissez des fichiers ici pour créer une liste avec eux.')}, '＋ ', el('span', {textContent: 'Nouvelle liste'})), null));
    const by = {name: (a, b) => collate(a.name, b.name), kind: (a, b) => collate(kindName(a), kindName(b)) || collate(a.name, b.name), size: (a, b) => a.size - b.size, added: (a, b) => a.added < b.added ? -1 : 1}[sort];
    const dirs = db.folders.filter(f => q ? has(f) : f.parentId === here).sort((a, b) => collate(a.name, b.name) * (sort === 'name' ? sign : 1)), files = db.media.filter(m => q ? has(m) : home(m) === here).sort((a, b) => by(a, b) * sign);
    shown = [...dirs.map(f => 'd:' + f.id), ...files.map(m => 'm:' + m.id)]; for (const k of [...chosen]) if (!shown.includes(k)) chosen.delete(k);
    const n = db.media.filter(m => m.status === 'waiting' || m.status === 'converting').length;
    notice.replaceChildren(...n ? [el('div', {className: 'notice', role: 'status'}, el('b', {textContent: n > 1 ? `${n} fichiers en cours de conversion. ` : 'Un fichier en cours de conversion. '}), 'Cela peut prendre du temps selon leur durée. Ils seront bientôt disponibles, et vous pouvez continuer à travailler.')] : []);
    pane.className = 'xpane v-' + view;
    pane.replaceChildren(...(view === 'details' ? [el('div', {className: 'xhead'}, el('span'), ...Object.entries(SORTS).map(([k, t]) => el('button', {textContent: t + (sort === k ? down ? ' ↓' : ' ↑' : ''), onclick: () => order(k)})))] : []), ...dirs.map(f => node(f, true)), ...files.map(m => node(m, false)));
    if (!shown.length) pane.append(el('div', {className: 'none', textContent: q ? 'Aucun fichier ne correspond.' : 'Ce dossier est vide. Déposez ici des images, des vidéos, des PDF, des présentations ou des dossiers de votre PC.'}));
    mark(); pane.scrollTop = keep;
  }
  main.replaceChildren(el('h1', {textContent: 'Fichiers'}), notice, el('div', {className: 'xp'}, crumbs, tools, el('div', {className: 'xbody'}, tree, pane), foot));
  draw(); pane.focus({preventScroll: true});
  return draw;
}
