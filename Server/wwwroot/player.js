/** Un fichier dont la date de fin est passée s'efface, même si le serveur ne répond plus. */
const fresh = s => s && {...s, zones: s.zones.map(z => z.items.some(i => i.until && i.until <= Date.now()) ? {...z, items: z.items.filter(i => !i.until || i.until > Date.now())} : z)};
import {place, text} from './scene.js';
import {widget, isWidget} from './widgets.js';
const vide = document.getElementById('vide'), cut = document.getElementById('coupure'), preview = new URLSearchParams(location.search).get('apercu');
const url = preview ? `/api/admin/layouts/${encodeURIComponent(preview)}/preview` : '/api/screen/scene';
let app = null, name = '', scene = null, stage = null, shown = '', plan = null, zones = new Map();

async function refresh() {
  try {
    const r = await fetch(url, {cache: 'no-store'});
    if (r.ok) {
      const next = await r.json();
      if (app && app !== next.app) return location.reload(); // nouvelle version de SignTower
      app = next.app; name = next.name ?? ''; welcome(true);
      plan = next;
      if (r.headers.has('X-Copie-Locale')) lost(); // le client a répondu à la place du serveur
      else { cut.hidden = true; urgent(next.alert); display(next.scene); } // une alerte déjà affichée le reste sans serveur
    }
    else if (r.status >= 500) lost();
  } catch { lost(); }
  if (!preview) setTimeout(refresh, 5000);
  else if (scene?.zones.some(z => z.type === 'weather' && !z.weather)) setTimeout(refresh, 3000);
}

/** Message d'urgence en plein écran, par-dessus tout le reste. */
let alerted = '', timer = 0, ticking = 0;
/** Temps restant, en mots : la même phrase que sur les PC. */
const rest = s => { const m = Math.ceil(s / 60); return 'Encore ' + (s < 60 ? Math.max(1, Math.ceil(s)) + ' s' : m < 60 ? m + ' min' : Math.floor(m / 60) + ' h' + (m % 60 ? ' ' + String(m % 60).padStart(2, '0') : '')); };
function urgent(a) {
  const now = a ? a.id + a.ended : ''; if (now === alerted) return; alerted = now; clearTimeout(timer); clearInterval(ticking);
  if (a?.left) timer = setTimeout(() => urgent(null), a.left * 1000); // message global : retiré à l'heure, même sans serveur
  document.getElementById('urgence')?.remove(); document.querySelectorAll('video[data-hush]').forEach(v => { v.muted = false; delete v.dataset.hush; }); if (!a) return;
  const box = document.createElement('div'), h = document.createElement('h1'), p = document.createElement('p'); box.id = 'urgence'; box.className = a.style || ''; box.style.setProperty('--k', a.color); h.textContent = a.title; p.textContent = a.text;
  if (a.exercise) { const e = document.createElement('div'); e.textContent = 'EXERCICE'; box.append(e); }
  box.append(h, p);
  if (a.left) { const end = performance.now() + a.left * 1000, f = document.createElement('small'), tick = () => { const t = rest((end - performance.now()) / 1000); if (f.textContent !== t) f.textContent = t; }; tick(); ticking = setInterval(tick, 500); box.append(f); }
  document.body.append(box); if (!a.style || a.style === 'plein') document.querySelectorAll('video').forEach(v => { if (!v.muted) { v.dataset.hush = 1; v.muted = true; } }); // un message discret ne coupe pas le son
  if (!preview) fetch(`/api/screen/alert?id=${encodeURIComponent(a.id)}&ended=${a.ended}`, {method: 'POST'}).catch(() => { alerted = ''; });
}

function display(scene) {
  const next = fresh(scene);
  const now = JSON.stringify(next);
  if (now !== shown) { shown = now; draw(next); }
}
/** Serveur injoignable : la diffusion continue, programmation comprise, avec une petite icône. */
function lost() {
  welcome(false);
  const t = Date.now();
  if (plan) display(plan.plan?.find(p => p.times.some(([from, to]) => t >= from && t < to))?.scene ?? (plan.plan ? plan.usual : plan.scene));
  cut.hidden = !stage;
}

/** Écran d'accueil, visible seulement quand il n'y a rien d'autre à montrer. */
function welcome(connected) {
  vide.querySelector('h1').textContent = connected ? 'Rien à afficher pour le moment' : 'Le serveur ne répond pas';
  vide.querySelector('p').textContent = !connected ? 'L’affichage reprendra tout seul dès que le serveur sera de nouveau joignable.'
    : preview ? 'Ajoutez un contenu dans cette composition.'
      : `${name ? `L’écran « ${name} » est bien connecté. ` : ''}Publiez une composition pour cet écran : elle apparaîtra ici toute seule.`;
}

function draw(next) {
  scene = next;
  const empty = !scene?.zones.some(z => z.type === 'ticker' || z.type === 'text' || isWidget(z) || z.items.length);
  vide.style.display = empty ? '' : 'none';
  if (empty) { zones.forEach(z => z.stop()); zones.clear(); stage?.remove(); stage = null; return; }
  if (!stage) { stage = document.createElement('div'); stage.className = 'stage'; document.body.append(stage); }
  stage.style.background = document.body.style.background = scene.background;
  fit();
  // Une zone inchangée poursuit sa lecture : seule celle qui a été modifiée repart du début.
  const keep = new Map();
  for (const z of scene.zones) {
    // Un média lu sur le PC plutôt que sur le serveur reste le même média.
    const key = JSON.stringify({...z, items: z.items.map(i => ({...i, src: i.src.split('/').pop()}))}), old = zones.get(key);
    zones.delete(key);
    if (old) z.items.forEach((i, n) => old.items[n].src = i.src);
    const zone = old || {...safe(z), items: z.items};
    keep.set(key, zone);
    stage.append(zone.node);
  }
  zones.forEach(z => z.stop());
  zones = keep;
}

function fit() {
  if (!stage) return;
  const W = innerWidth, H = innerHeight, same = scene.portrait === (H > W), ratio = scene.portrait ? 9 / 16 : 16 / 9;
  const w = same || scene.fill ? W : Math.min(W, H * ratio), h = same || scene.fill ? H : Math.min(H, W / ratio);
  stage.style.width = w + 'px'; stage.style.height = h + 'px';
}
addEventListener('resize', () => { fit(); zones.forEach(z => z.resize?.()); });

/** Une zone en erreur reste vide : elle n'empêche jamais les autres de s'afficher. */
function safe(z) {
  try { return start(z); }
  catch (e) { console.error('Zone ' + z.type, e); const node = document.createElement('div'); node.className = 'zone'; place(node, z); return {node, stop: () => node.remove()}; }
}

const passage = z => z.transition || (z.fade ? 'fade' : 'none');
function start(z) {
  const node = document.createElement('div');
  node.className = 'zone ' + z.type + ' tr-' + passage(z); place(node, z);
  node.style.setProperty('--fit', z.fit);
  if (isWidget(z)) {
    node.style.background = z.clear ? 'none' : z.background;
    const w = widget(z, true); w.node.style.opacity = 1; node.append(w.node);
    return {node, stop: () => { w.stop(); node.remove(); }};
  }
  if (z.type === 'ticker' || z.type === 'text') {
    node.style.background = z.clear ? 'none' : z.background;
    if (z.type === 'ticker' && (z.scroll === 'lines' || z.scroll === 'fade')) return phrases(node, z);
    const t = text(z); t.style.opacity = 1; node.append(t);
    if (z.type === 'text') return {node, stop: () => node.remove()};
    const rise = z.scroll === 'up'; Object.assign(t.style, rise ? {height: 'max-content', position: 'absolute', left: 0, top: 0} : {width: 'max-content', position: 'absolute', left: 0, top: 0});
    let anim;
    const resize = () => {
      anim?.cancel();
      const speed = stage.clientWidth * [0, .05, .09, .16][z.speed], room = node.clientWidth, wide = t.offsetWidth;
      const [a, b] = rise ? [node.clientHeight, -t.offsetHeight] : z.scroll === 'right' ? [-wide, room] : z.scroll === 'bounce' ? [0, room - wide] : [room, -wide], axis = rise ? 'Y' : 'X';
      anim = t.animate([{transform: `translate${axis}(${a}px)`}, {transform: `translate${axis}(${b}px)`}], {duration: Math.max(800, Math.abs(a - b) / (rise ? speed / 2.5 : speed) * 1000), iterations: Infinity, ...(z.scroll === 'bounce' ? {direction: 'alternate', easing: 'ease-in-out'} : {})});
    };
    requestAnimationFrame(resize);
    return {node, resize, stop: () => { anim?.cancel(); node.remove(); }};
  }
  const stop = loop(node, z);
  return {node, stop: () => { stop(); node.remove(); }};
}

/** Une phrase à la fois : chaque ligne du texte monte, ou apparaît en fondu. */
function phrases(node, z) {
  const n = z.text.split('\n').filter(t => t.trim()).length || 1, slide = z.scroll === 'lines'; let i = 0, timer = 0, old = null;
  const next = () => {
    const t = text(z, i++); Object.assign(t.style, {position: 'absolute', inset: 0, opacity: 1}); node.append(t);
    if (n > 1) t.animate([slide ? {transform: 'translateY(100%)'} : {opacity: 0}, slide ? {transform: 'none'} : {opacity: 1}], {duration: 600, easing: 'ease-out'});
    if (old) { const o = old; o.animate([slide ? {transform: 'none'} : {opacity: 1}, slide ? {transform: 'translateY(-100%)'} : {opacity: 0}], {duration: 600, easing: 'ease-out', fill: 'forwards'}); setTimeout(() => o.remove(), 620); }
    old = t; if (n > 1) timer = setTimeout(next, [0, 9000, 6000, 3500][z.speed]);
  };
  next(); return {node, stop: () => { clearTimeout(timer); node.remove(); }};
}

function loop(node, z) {
  const smooth = passage(z) !== 'none';
  const items = z.items, n = items.length;
  let index = -1, current = null, timer = 0, turn = 0, failures = 0;
  function play() {
    clearTimeout(timer);
    if (!n) return;
    const me = ++turn; index = (index + 1) % n;
    const m = items[index], video = m.kind === 'video', e = document.createElement(video ? 'video' : 'img');
    const next = () => { if (me === turn) play(); };
    const fail = () => {
      if (me !== turn) return;
      e.remove(); clearTimeout(timer);
      timer = setTimeout(next, ++failures >= n ? 5000 : 0); // si tout échoue, attendre avant de recommencer
    };
    const show = () => {
      if (me !== turn) return;
      clearTimeout(timer); failures = 0;
      const old = current; current = e;
      e.getBoundingClientRect(); e.classList.add('on'); old?.classList.replace('on', 'off');
      if (old) setTimeout(() => { old.pause?.(); old.remove(); }, smooth ? 800 : 0);
      if (!video) { if (n > 1) timer = setTimeout(next, m.seconds * 1000); return; }
      let last = -1; // une vidéo figée ne doit pas bloquer la zone
      const watch = () => { if (e.currentTime === last) return next(); last = e.currentTime; timer = setTimeout(watch, 15000); };
      watch();
    };
    e.onerror = fail; timer = setTimeout(fail, 20000);
    if (video) {
      e.muted = !z.sound; e.playsInline = true; e.loop = n === 1;
      e.onplaying = () => { e.onplaying = null; show(); }; e.onended = next;
    } else e.onload = show;
    e.src = m.src; node.append(e);
    if (video) e.play().catch(() => { e.muted = true; return e.play(); }).catch(fail);
  }
  play();
  return () => { turn = -1; clearTimeout(timer); node.querySelectorAll('video').forEach(v => v.pause()); };
}
refresh();
