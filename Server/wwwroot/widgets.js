import {el, db} from './util.js';

const SUN = '<circle cx="32" cy="32" r="12" fill="#ffb81c"/><g stroke="#ffb81c" stroke-width="4" stroke-linecap="round"><path d="M32 6v7M32 51v7M6 32h7M51 32h7M13.6 13.600l5 5M45.4 45.400l5 5M50.4 13.600l-5 5M18.6 45.400l-5 5"/></g>';
const MOON = '<path d="M42 40A20 20 0 0 1 25 12a21 21 0 1 0 27 27 20 20 0 0 1-10 1z" fill="#ffe08a"/>';
const cloud = (c, y = 0) => `<path transform="translate(0 ${y})" d="M18 48a11 11 0 0 1-1-22 16 16 0 0 1 30-3 12.5 12.5 0 0 1 1 25z" fill="${c}"/>`;
const lines = c => `<g stroke="${c}" stroke-width="4" stroke-linecap="round"><path d="M21 48l-3 9M33 48l-3 9M45 48l-3 9"/></g>`;
const ICONS = {
  sun: d => d ? SUN : MOON,
  part: d => `<g transform="translate(16 -4) scale(.75)">${d ? SUN : MOON}</g>` + cloud('#e0ecec', 4),
  cloud: () => cloud('#c9cad8', -2),
  fog: () => cloud('#c9cad8', -8) + '<g stroke="#c9cad8" stroke-width="4" stroke-linecap="round"><path d="M12 48h40M18 57h28"/></g>',
  rain: () => cloud('#a9abc4', -6) + lines('#5aa2ff'),
  snow: () => cloud('#c9cad8', -6) + '<g fill="#8fc4ff"><circle cx="20" cy="51" r="3.5"/><circle cx="32" cy="56" r="3.5"/><circle cx="44" cy="51" r="3.5"/></g>',
  storm: () => cloud('#a9abc4', -6) + '<path d="M34 40l-9 12h7l-3 10 11-14h-7l4-8z" fill="#ffb81c"/>'
};
const sky = c => c === 0 ? ['sun', 'Ciel dégagé'] : c === 1 ? ['part', 'Peu nuageux'] : c === 2 ? ['part', 'Partiellement nuageux'] : c === 3 ? ['cloud', 'Couvert'] : c <= 48 ? ['fog', 'Brouillard']
  : c <= 57 ? ['rain', 'Bruine'] : c <= 65 ? ['rain', 'Pluie'] : c <= 67 ? ['rain', 'Pluie verglaçante'] : c === 68 ? ['snow', 'Pluie et neige'] : c <= 77 ? ['snow', 'Neige'] : c <= 82 ? ['rain', 'Averses'] : c <= 86 ? ['snow', 'Averses de neige'] : ['storm', 'Orage'];
function icon(code, day) {
  const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 64 64'); s.innerHTML = ICONS[sky(code)[0]](day); return s;
}
export const isWidget = z => z.type === 'clock' || z.type === 'weather' || z.type === 'agenda' || z.type === 'model';
/** Les scènes envoyées aux écrans portent leur météo, sans coordonnées : pas de clé dans ce cas. */
export const placeKey = z => z.lat == null || z.lon == null ? '' : z.lat.toFixed(2) + ',' + z.lon.toFixed(2);

const svg = (box, html) => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', box); s.innerHTML = html; return s; };
const two = n => String(n).padStart(2, '0');

// ---------- Horloges ----------
function dial(z) { // à aiguilles, avec ou sans chiffres
  const marks = Array.from({length: 60}, (_, i) => i % 5 ? `<path d="M50 5v2" transform="rotate(${i * 6} 50 50)" stroke-width=".8" opacity=".6"/>` : z.look === 'numbers' ? '' : `<path d="M50 5v${i % 15 ? 5 : 8}" transform="rotate(${i * 6} 50 50)" stroke-width="${i % 15 ? 1.8 : 2.8}"/>`).join('');
  const digits = z.look === 'numbers' ? Array.from({length: 12}, (_, i) => `<text x="${50 + 37 * Math.sin((i + 1) * Math.PI / 6)}" y="${50 - 37 * Math.cos((i + 1) * Math.PI / 6)}" text-anchor="middle" dominant-baseline="central">${i + 1}</text>`).join('') : '';
  const s = svg('0 0 100 100', `<g stroke="currentColor" stroke-linecap="round" fill="none"><circle cx="50" cy="50" r="48" stroke-width="2.2"/>${marks}</g><g fill="currentColor" font-size="11" font-weight="600">${digits}</g>`
    + `<g stroke="currentColor" stroke-linecap="round"><path class="hh" d="M50 55V27" stroke-width="4.2"/><path class="mm" d="M50 57V13" stroke-width="2.8"/>${z.showSeconds ? '<path class="ss" d="M50 60V11" stroke-width="1.1" style="stroke:#ff4d5e"/>' : ''}</g><circle cx="50" cy="50" r="3" fill="currentColor"/>`);
  s.classList.add('dial'); const turn = (c, a) => s.querySelector(c)?.setAttribute('transform', `rotate(${a} 50 50)`);
  return [s, d => { const m = d.getMinutes() + d.getSeconds() / 60; turn('.hh', (d.getHours() % 12 + m / 60) * 30); turn('.mm', m * 6); turn('.ss', d.getSeconds() * 6); }];
}
const parts = (d, z) => [two(d.getHours()), two(d.getMinutes()), ...(z.showSeconds ? [two(d.getSeconds())] : [])];
function flip(z) { // à volets : le chiffre qui change bascule
  const e = el('div', {className: 'flip' + (z.showSeconds ? ' long' : '')}); let old = '';
  return [e, d => {
    const now = parts(d, z).join(':'); if (now === old) return;
    if (now.length !== old.length) e.replaceChildren(...[...now].map(c => c === ':' ? el('i', {textContent: ':'}) : el('b', {textContent: c})));
    else [...now].forEach((c, i) => { if (c !== old[i]) { const b = e.children[i]; b.textContent = c; b.getAnimations().forEach(a => a.cancel()); b.animate([{transform: 'rotateX(90deg)', filter: 'brightness(.6)'}, {transform: 'none', filter: 'none'}], {duration: 380, easing: 'ease-out'}); } });
    old = now;
  }];
}
const SEG = ['abcdef', 'bc', 'abged', 'abgcd', 'fgbc', 'afgcd', 'afgedc', 'abc', 'abcdefg', 'abcdfg'], BAR = {a: 'M4 3h12l-3 3H7z', b: 'M17 4v13l-3-2V7z', c: 'M17 19v13l-3-3v-8z', d: 'M4 33h12l-3-3H7z', e: 'M3 19v13l3-3v-8z', f: 'M3 4v13l3-2V7z', g: 'M4.500 18l2-1.700h7l2 1.700-2 1.700h-7z'};
function led(z) { // sept segments, comme un réveil
  const e = el('div', {className: 'led'}); let old = '';
  return [e, d => {
    const now = parts(d, z).join(':'); if (now === old) return; old = now; let x = 0;
    const body = [...now].map(c => { const at = x; x += c === ':' ? 9 : 21; return `<g transform="translate(${at} 0)">` + (c === ':' ? '<circle cx="4.500" cy="12" r="2"/><circle cx="4.500" cy="24" r="2"/>' : Object.entries(BAR).map(([k, p]) => `<path d="${p}"${SEG[+c].includes(k) ? '' : ' opacity=".12"'}/>`).join('')) + '</g>'; }).join('');
    e.replaceChildren(svg(`0 0 ${x} 36`, `<g fill="currentColor" transform="skewX(-4) translate(1.500 0)">${body}</g>`));
  }];
}
const SMALL = ['zéro', 'une', 'deux', 'trois', 'quatre', 'cinq', 'six', 'sept', 'huit', 'neuf', 'dix', 'onze', 'douze', 'treize', 'quatorze', 'quinze', 'seize', 'dix-sept', 'dix-huit', 'dix-neuf'], TENS = ['', '', 'vingt', 'trente', 'quarante', 'cinquante'];
const inWords = n => n < 20 ? SMALL[n] : TENS[Math.floor(n / 10)] + (n % 10 === 0 ? '' : n % 10 === 1 ? ' et une' : '-' + SMALL[n % 10]);
export const spoken = d => { const h = d.getHours(), m = d.getMinutes(), hour = h === 0 ? 'minuit' : h === 12 ? 'midi' : inWords(h) + (h === 1 ? ' heure' : ' heures'); return 'Il est ' + hour + (m ? ' ' + inWords(m) : ''); };
function words() { const e = el('div', {className: 'words'}); return [e, d => { const t = spoken(d); if (e.textContent !== t) e.textContent = t; }]; }
function digits(z) { const e = el('div', {className: 'time' + (z.showSeconds ? ' long' : '')}); return [e, d => e.textContent = parts(d, z).join(':')]; }
function clock(z, box, live) {
  const look = z.look || 'digital', [face, set] = ({analog: dial, numbers: dial, flip, led, words}[look] ?? digits)(z), date = el('div', {className: 'date'}); let timer = 0;
  box.classList.add(z.clock, 'k-' + look); if (z.clock !== 'date') box.append(face); if (z.clock !== 'time') box.append(date);
  if (look === 'flip') box.style.setProperty('--card', z.clear ? '#12262f' : z.background);
  const tick = () => { const d = new Date(); set(d); date.textContent = d.toLocaleDateString('fr-FR', {weekday: 'long', day: 'numeric', month: 'long'}); if (live) timer = setTimeout(tick, 1000 - d.getMilliseconds() + 5); };
  tick(); return () => clearTimeout(timer);
}

// ---------- Agenda ----------
const midnight = (t, n = 0) => { const d = new Date(t); d.setHours(0, 0, 0, 0); d.setDate(d.getDate() + n); return +d; };
const hour = t => new Date(t).toLocaleTimeString('fr-FR', {hour: '2-digit', minute: '2-digit'});
const dayName = (t, now) => t === midnight(now) ? 'Aujourd’hui' : t === midnight(now, 1) ? 'Demain' : new Date(t).toLocaleDateString('fr-FR', {weekday: 'long', day: 'numeric', month: 'long'});
const range = e => e.allDay ? 'Toute la journée' : e.end > e.start && midnight(e.end - 1) === midnight(e.start) ? `${hour(e.start)} à ${hour(e.end)}` : hour(e.start);
function agenda(z, box, live) {
  box.style.setProperty('--s', z.size); box.style.fontSize = `min(${+z.size || 6}cqmin, ${(z.w ?? 100) / 11}cqw, ${(z.h ?? 100) / 8}cqh)`; box.classList.add('v-' + z.agendaView); let timer = 0, page = 0, turn = 0;
  const info = z.events ? null : db.agendas?.find(a => a.id === z.agendaId), events = z.events ?? info?.events, title = z.agendaTitle || info?.name || '';
  const none = t => box.replaceChildren(el('div', {className: 'none', textContent: t}));
  const line = (e, now) => el('div', {className: 'ev' + (e.start <= now && e.end > now && !e.allDay ? ' on' : '')}, el('time', {textContent: range(e)}), el('div', {}, el('b', {textContent: e.title}), e.place && (z.showPlace ?? true) ? el('small', {textContent: e.place}) : ''));
  function draw() {
    const now = Date.now(), days = z.agendaView === 'day' ? 1 : z.agendaDays, list = events.filter(e => (e.end > now || e.end === e.start && e.start > now) && e.start < midnight(now, days));
    if (z.agendaView === 'next') {
      const e = list.find(e => !e.allDay) ?? list[0]; if (!e) return none('Aucun évènement à venir');
      const wait = Math.ceil((e.start - now) / 6e4), soon = e.start <= now ? 'En ce moment' : wait < 60 ? `Dans ${wait} min` : dayName(midnight(e.start), now);
      return box.replaceChildren(el('div', {className: 'soon', textContent: soon}), el('div', {className: 'big', textContent: e.title}), el('div', {className: 'when', textContent: range(e) + (e.place && (z.showPlace ?? true) ? ', ' + e.place : '')}));
    }
    const body = el('div', {className: 'evs'}), kids = []; let last = null;
    for (const e of list) { const d = Math.max(midnight(e.start), midnight(now)); if (z.agendaView !== 'day' && d !== last) kids.push(el('h4', {textContent: dayName(d, now)})); last = d; kids.push(line(e, now)); }
    box.replaceChildren(el('div', {className: 'ttl', textContent: title || (z.agendaView === 'day' ? 'Aujourd’hui' : 'Agenda')}), body);
    if (!kids.length) return body.append(el('p', {textContent: z.agendaView === 'day' ? 'Rien de prévu pour le reste de la journée' : 'Aucun évènement à venir'}));
    body.append(...kids);
    // Ce qui ne tient pas passe sur des pages suivantes, plutôt que d'être coupé.
    if (!body.clientHeight) return; const pages = [[]]; let top = 0;
    kids.forEach((k, i) => { const bottom = k.offsetTop + k.offsetHeight, follow = k.tagName === 'H4' && kids[i + 1] ? kids[i + 1].offsetTop + kids[i + 1].offsetHeight : bottom; if (follow - top > body.clientHeight && pages.at(-1).length && pages.at(-1).at(-1).tagName !== 'H4') { top = k.offsetTop; pages.push([]); } pages.at(-1).push(k); });
    page %= pages.length; body.replaceChildren(...pages[page]); if (pages.length > 1) box.append(el('div', {className: 'pages'}, pages.map((_, i) => el('i', {className: i === page ? 'on' : ''}))));
  }
  if (!z.agendaId && !z.events) none('Choisissez un agenda'); else if (!events) none('Agenda indisponible');
  else { draw(); const o = new ResizeObserver(draw); o.observe(box); if (live) timer = setInterval(() => { if (++turn % 2 === 0) page++; draw(); }, 6000); return () => { o.disconnect(); clearInterval(timer); }; }
  return () => {};
}

// ---------- Affiches toutes faites ----------
const SIGN = {
  info: ['Information', '<circle cx="32" cy="32" r="25"/><path d="M32 29v16"/><circle cx="32" cy="19.500" r="1.200" fill="currentColor"/>'],
  sante: ['Info santé', '<path d="M32 54S8 40 8 23.500A13 13 0 0 1 32 17a13 13 0 0 1 24 6.500C56 40 32 54 32 54z"/><path d="M14 33h10l4-8 7 15 4-7h11"/>'],
  evenement: ['Événement', '<rect x="9" y="13" width="46" height="42" rx="6"/><path d="M9 26h46M21 7v11M43 7v11"/>'],
  rappel: ['Rappel', '<path d="M32 8a17 17 0 0 1 17 17c0 15 6 18 6 21H9c0-3 6-6 6-21A17 17 0 0 1 32 8z"/><path d="M25 52a7 7 0 0 0 14 0"/>'],
  bienvenue: ['Bienvenue', '<circle cx="24" cy="22" r="10"/><path d="M6 54c0-11 8-17 18-17s18 6 18 17"/><path d="M42 13a10 10 0 0 1 0 18M48 38c6 2 10 8 10 16"/>']
};
export const MODELS = Object.entries(SIGN).map(([k, [name]]) => [k, name]);
/** Noir ou blanc, selon ce qui se lit le mieux sur cette couleur. */
const ink = hex => { const [r, g, b] = [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255).map(v => v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4); return .2126 * r + .7152 * g + .0722 * b > .32 ? '#0c2129' : '#ffffff'; };
function model(z, box) {
  // Un écran reçoit la charte et les images avec la zone ; la page de gestion les a déjà.
  const sent = z.model && typeof z.model === 'object', files = [...(z.items ?? [])].map(i => i.src), own = id => { const m = db.media.find(m => m.id === id); return m?.status === 'ready' && m.kind === 'image' ? '/media/' + m.files[0] : null; };
  const m = sent ? z.model : {...z, kind: z.model}, b = sent ? m : z.brand ?? db.brand ?? {color: '#08434c', accent: '#ffb81c', name: ''}, photo = sent ? m.photo && files.shift() : own(z.mediaId), logo = sent ? m.logo && files.shift() : own(b.logoId);
  const [label, sign] = SIGN[m.kind] ?? SIGN.info, d = m.day && new Date(m.day + 'T12:00'), say = (o) => d.toLocaleDateString('fr-FR', o), draw = svg('0 0 64 64', `<g fill="none" stroke="currentColor" stroke-width="3.500" stroke-linecap="round" stroke-linejoin="round">${sign}</g>`);
  box.classList.add('m-' + (SIGN[m.kind] ? m.kind : 'info')); box.style.setProperty('--k', b.color); box.style.setProperty('--a', b.accent); box.style.setProperty('--ink', ink(b.color)); box.style.color = '';
  const date = d ? [el('span', {textContent: say({weekday: 'long'})}), el('b', {textContent: d.getDate()}), el('span', {textContent: say({month: 'long'})})] : null, small = d ? say({weekday: 'long', day: 'numeric', month: 'long'}) : '';
  const facts = [photo && small, m.hours, m.where].filter(Boolean), title = m.title || '', text = z.text || '';
  const body = el('div', {className: 'mbody'}, el('em', {textContent: label}), title && el('div', {className: 'mtitle', textContent: title}), text && el('p', {textContent: text}), facts.length > 0 && el('div', {className: 'mfacts'}, facts.map(f => el('span', {textContent: f}))));
  body.style.setProperty('--t', title.length <= 18 ? 11 : title.length <= 34 ? 9 : 7); body.style.setProperty('--p', text.length <= 80 ? 5.4 : text.length <= 200 ? 4.4 : text.length <= 380 ? 3.5 : 2.9);
  box.append(el('div', {className: 'mside' + (photo ? ' shot' : '')}, photo ? el('img', {src: photo, alt: ''}) : date ?? draw), el('div', {className: 'mmain'}, body, logo || b.name ? el('div', {className: 'mfoot'}, logo ? el('img', {src: logo, alt: ''}) : '', b.name ? el('span', {textContent: b.name}) : '') : ''));
  // Un long message rétrécit jusqu'à tenir, plutôt que d'être coupé.
  const fit = () => { let s = 1; body.style.setProperty('--s', s); while (body.clientHeight && (body.scrollHeight > body.clientHeight + 1 || body.scrollWidth > body.clientWidth + 1) && s > .35) body.style.setProperty('--s', s -= .05); };
  const o = new ResizeObserver(fit); o.observe(body); return () => o.disconnect();
}

/** Contenu d'un widget. `live` : l'heure avance toute seule. */
export function widget(z, live) {
  const box = el('div', {className: 'widget ' + z.type}); box.style.color = z.color;
  let stop = () => {};
  if (z.type === 'clock') stop = clock(z, box, live);
  else if (z.type === 'agenda') stop = agenda(z, box, live);
  else if (z.type === 'model') stop = model(z, box);
  else {
    const w = z.weather ?? db.weather?.[placeKey(z)];
    if (!z.city || !w) box.append(el('div', {className: 'none', textContent: z.city ? (live ? z.city + ' : météo indisponible' : 'Météo de ' + z.city + '…') : 'Choisissez une ville'}));
    else {
      box.classList.toggle('short', !z.days);
      box.append(el('div', {className: 'city', textContent: z.city}), el('div', {className: 'now'}, icon(w.code, w.daylight), el('span', {textContent: w.temp + '°'})), el('div', {className: 'sky', textContent: sky(w.code)[1]}));
      const today = new Date(), key = `${today.getFullYear()}-${two(today.getMonth() + 1)}-${two(today.getDate())}`;
      const next = w.days.filter(d => d.date > key).slice(0, z.days);
      if (next.length) box.append(el('div', {className: 'days'}, next.map(d => el('div', {}, el('b', {textContent: new Date(d.date + 'T12:00').toLocaleDateString('fr-FR', {weekday: 'short'}).replace('.', '')}), icon(d.code, true), el('span', {textContent: `${d.min}° / ${d.max}°`})))));
      box.append(el('div', {className: 'src', textContent: 'Données : MET Norway'}));
    }
  }
  return {node: box, stop};
}
