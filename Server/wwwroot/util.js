export const $ = (s, root = document) => root.querySelector(s);
export const el = (tag, props = {}, ...kids) => {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) if (v !== undefined) e[k] = v;
  e.append(...kids.flat().filter(k => k !== null && k !== undefined && k !== false));
  return e;
};
export const db = {media: [], playlists: [], layouts: [], screens: [], folders: [], users: [], slots: [], proposals: [], agendas: [], weather: {}, pc: {}, me: null};
export const ACCEPT = 'image/*,video/*,.pdf,.ppt,.pptx,.pptm,.pps,.ppsx,.ppsm,.pot,.potx,.odp,.otp,.fodp,.sxi,.key,.heic,.mkv,.mts,.m2ts,.flv';
export const size = n => n >= 1e9 ? (n / 1e9).toFixed(1).replace('.', ',') + ' Go' : n >= 1e6 ? (n / 1e6).toFixed(1).replace('.', ',') + ' Mo' : Math.max(1, Math.round(n / 1e3)) + ' Ko';
/** Adresse des écrans et des PC : toujours l'ancienne, qui marche partout sans certificat. */
export const plainOrigin = () => db.address || (location.protocol === 'https:' ? `http://${location.hostname}:8085` : location.origin).replace('localhost', 'ADRESSE-DU-SERVEUR');
export const uid = () => Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, '0')).join('');
export const byId = (list, id) => list.find(x => x.id === id);

let msgTimer = 0, onLogout = () => {};
export const whenLoggedOut = f => onLogout = f;
export function say(text, action, act) {
  const m = $('#msg');
  m.replaceChildren(text + ' ');
  if (action) m.append(el('button', {className: 'link', textContent: action, style: 'color:#8fdcdf', onclick: () => { m.hidden = true; act(); }}));
  // Dans une fenêtre ouverte, le message doit s'afficher par-dessus.
  (document.querySelector('dialog[open]') || document.body).append(m);
  m.hidden = false; clearTimeout(msgTimer); msgTimer = setTimeout(() => m.hidden = true, 6000);
}
export async function api(method, url, body) {
  const r = await fetch(url, {method, headers: body ? {'Content-Type': 'application/json'} : {}, body: body && JSON.stringify(body)})
    .catch(() => { throw new Error('Serveur injoignable.'); });
  if (r.status === 401 && url.startsWith('/api/admin')) { onLogout(); throw new Error('Reconnectez-vous.'); }
  if (!r.ok) throw new Error((await r.json().catch(() => ({}))).error || (r.status === 429 ? 'Trop d’essais. Attendez une minute.' : r.status === 401 ? 'Identifiant ou mot de passe incorrect.' : r.status === 403 ? 'Votre rôle ne permet pas cette action.' : 'Erreur ' + r.status));
  return r.headers.get('content-type')?.includes('json') ? r.json() : null;
}
export const run = f => async e => { e?.preventDefault?.(); try { return await f(e); } catch (x) { say(x.message); } };
export const reload = async () => { Object.assign(db, await api('GET', '/api/admin/state')); dispatchEvent(new Event('etat')); };

export function send(file, progress, folder, replaces) {
  return new Promise((ok, ko) => {
    const x = new XMLHttpRequest(); x.open('POST', '/api/admin/media?name=' + encodeURIComponent(file.name) + (folder ? '&folder=' + folder : '') + (replaces ? '&replaces=' + replaces : ''));
    x.upload.onprogress = e => progress?.(e.loaded < e.total ? `Envoi de ${file.name} : ${Math.round(e.loaded / e.total * 100)} %` : `Vérification de ${file.name}…`);
    x.onload = () => { let r = {}; try { r = JSON.parse(x.responseText); } catch {} x.status === 200 ? ok(r) : ko(new Error(file.name + ' : ' + (r.error || 'erreur ' + x.status))); };
    x.onerror = () => ko(new Error('Envoi interrompu : ' + file.name)); x.send(file);
  });
}
/** Envoie des fichiers l'un après l'autre et rend les médias créés. */
export async function sendAll(files, progress, folder) {
  const done = [];
  for (const f of files) await run(async () => done.push(await send(f, progress, folder)))();
  await reload();
  return done;
}
/** Les deux sortes de machines : ce qui les distingue et où on les ajoute. */
export const kinds = (here, go) => el('div', {className: 'kinds'}, [
  ['screens', '📺 Un écran', 'Une télé ou un vidéoprojecteur. Il diffuse vos contenus toute la journée, en plein écran.', 'Pour l’ajouter : installez ', 'SignTower-Client', ' sur le PC branché derrière, puis recopiez dans « Écrans » l’adresse et le PIN qu’il affiche.'],
  ['postes', '🖥️ Un PC', 'Un ordinateur de travail. On s’en sert normalement : un message d’urgence ou un trailer s’affiche par-dessus.', 'Pour l’ajouter : installez ', 'SignTower-Poste', ' sur cet ordinateur. Il apparaît tout seul dans « Postes ».']
].map(([tab, title, what, a, file, b]) => el('div', {className: tab === here ? 'on' : ''}, el('b', {textContent: title}), el('p', {textContent: what}), el('p', {}, a, el('b', {textContent: file}), b), tab === here ? el('small', {textContent: 'Vous êtes sur cette page.'}) : el('button', {type: 'button', className: 'link', textContent: tab === 'screens' ? 'Aller aux écrans' : 'Aller aux postes', onclick: () => go(tab)}))));
export const kindName = m => m.kind === 'video' ? 'Vidéo' : m.kind === 'pdf' ? (m.deck ? 'Présentation' : 'PDF') + (m.files.length ? `, ${m.files.length} page${m.files.length > 1 ? 's' : ''}` : '') : 'Image';
function waiting(m) {
  if (m.status === 'failed') return el('div', {className: 'pic wait bad', textContent: m.error || 'Conversion impossible'});
  return el('div', {className: 'pic wait'}, m.status === 'converting' ? `Conversion ${m.progress} %` : 'Conversion en attente', el('progress', {max: 100, value: m.progress}), 'Bientôt disponible');
}
export const busy = () => db.media.some(m => m.status === 'waiting' || m.status === 'converting');
/** Bouton qui demande un second clic. */
export function sure(label, confirm, act) {
  return el('button', {type: 'button', className: 'l', textContent: label, onclick: e => { const b = e.target; if (b.dataset.sure) return run(act)(); b.dataset.sure = 1; b.textContent = confirm; }});
}
export function pic(m) {
  if (!m) return el('div', {className: 'pic none', textContent: 'Vide'});
  if (m.status !== 'ready') return waiting(m);
  if (m.kind !== 'video') return el('img', {className: 'pic', src: '/media/' + m.files[0], alt: '', loading: 'lazy', draggable: false});
  const v = el('video', {className: 'pic', src: '/media/' + m.files[0] + '#t=0.5', muted: true, preload: 'metadata'});
  v.onerror = () => v.replaceWith(el('div', {className: 'pic none', textContent: 'Format vidéo non lisible'}));
  return v;
}
export function box(title, ...kids) {
  const d = el('dialog', {}, el('h2', {textContent: title}), ...kids);
  d.onclose = () => { document.body.append($('#msg')); d.remove(); };
  document.body.append(d); d.showModal();
  return d;
}
let bubble = null, asked = null;
const unbubble = () => { bubble?.remove(); bubble = asked = null; };
addEventListener('scroll', unbubble, {capture: true, passive: true}); addEventListener('click', e => { if (e.target !== asked) unbubble(); }, true);
/** Petite infobulle « ? » : au survol, au clavier ou au toucher. */
export function tip(text) {
  const b = el('button', {type: 'button', className: 'tip', textContent: '?', ariaLabel: 'Aide : ' + text});
  const show = () => {
    if (asked === b) return; unbubble(); asked = b; bubble = el('div', {className: 'bubble', textContent: text}); (b.closest('dialog') ?? document.body).append(bubble);
    const r = b.getBoundingClientRect(), w = bubble.offsetWidth, h = bubble.offsetHeight;
    bubble.style.left = Math.max(8, Math.min(r.left + r.width / 2 - w / 2, innerWidth - w - 8)) + 'px'; bubble.style.top = (r.top > h + 14 ? r.top - h - 8 : r.bottom + 8) + 'px';
  };
  b.onmouseenter = b.onfocus = show; b.onmouseleave = b.onblur = unbubble; b.onclick = e => { e.preventDefault(); e.stopPropagation(); show(); };
  b.onkeydown = e => { if (e.key === 'Escape' && bubble) { e.stopPropagation(); e.preventDefault(); unbubble(); } };
  return b;
}
