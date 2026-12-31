import {el, db, byId, say, api, run, reload, send, kindName, pic, box, sure, tip, ACCEPT} from './util.js';
import {finder} from './finder.js';
import {stillScene} from './scene.js';
import {MODELS} from './widgets.js';

const DAYS = ['Lun', 'Mar', 'Mer', 'Jeu', 'Ven', 'Sam', 'Dim'];
const LONG = ['lundi', 'mardi', 'mercredi', 'jeudi', 'vendredi', 'samedi', 'dimanche'];
const THEMES = [['Violet', '#0b6b75', '#ffffff'], ['Nuit', '#12262f', '#ffffff'], ['Bleu', '#1d5b91', '#ffffff'], ['Jaune', '#ffb81c', '#0c2129'], ['Vert', '#1d6b3a', '#ffffff'], ['Rouge', '#a3260f', '#ffffff'], ['Blanc', '#ffffff', '#0c2129']];
const min = t => +t.slice(0, 2) * 60 + +t.slice(3, 5), endMin = t => min(t) || 1440;
const hm = m => `${String(Math.floor(m / 60) % 24).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;
const at = d => new Date(d + 'T12:00');
const add = (d, n) => { const x = at(d); x.setDate(x.getDate() + n); return `${x.getFullYear()}-${String(x.getMonth() + 1).padStart(2, '0')}-${String(x.getDate()).padStart(2, '0')}`; };
const weekday = d => at(d).getDay() || 7;
const nice = (d, o = {weekday: 'long', day: 'numeric', month: 'long'}) => at(d).toLocaleDateString('fr-FR', o);
const today = () => db.now.slice(0, 10), nowMin = () => min(db.now.slice(11));
const occurs = (p, d) => p.repeat ? d >= p.date && (!p.until || d <= p.until) && p.days.includes(weekday(d)) : d === p.date;
const mine = p => p.may;
const sceneOf = p => p.scene ?? byId(db.layouts, p.layoutId)?.draft;
const hours = p => `de ${p.from.slice(0, 5)} à ${p.to.slice(0, 5)}`;
export function when(p) {
  if (!p.repeat) return `Le ${nice(p.date)}, ${hours(p)}`;
  const d = p.days.join('') === '1234567' ? 'Tous les jours' : p.days.join('') === '12345' ? 'Du lundi au vendredi' : 'Chaque ' + p.days.map(x => LONG[x - 1]).join(', ').replace(/, ([^,]*)$/, ' et $1');
  const o = {day: 'numeric', month: 'long'};
  return `${d}, ${hours(p)}` + (p.date > today() ? `, à partir du ${nice(p.date, o)}` : '') + (p.until ? `, jusqu’au ${nice(p.until, o)}` : '');
}

let day = null;
/** Page Programmation. Rend une fonction qui actualise l'affichage. */
export function planPage(main) {
  day = !day || day < today() ? today() : day;
  const line = el('div', {className: 'plan'}), list = el('div', {className: 'tiles', style: 'grid-template-columns:repeat(auto-fill,minmax(280px,1fr))'});
  const date = el('input', {type: 'date', ariaLabel: 'Jour affiché', style: 'width:auto', onchange: () => { if (date.value) { day = date.value; draw(); } }}), label = el('b');
  const again = async () => { await reload(); draw(); };
  const open = (p, start) => db.me.role === 'viewer' ? undefined : db.screens.length ? slotBox(p, start, again) : say('Ajoutez d’abord un écran dans l’onglet Écrans.');

  function draw() {
    if (document.activeElement !== date) date.value = day;
    label.textContent = nice(day);
    const live = db.slots.filter(p => !p.finished), there = db.slots.filter(p => occurs(p, day));
    const a = Math.min(7 * 60, ...there.map(p => Math.floor(min(p.from) / 60) * 60)), b = Math.max(20 * 60, ...there.map(p => Math.ceil(endMin(p.to) / 60) * 60));
    const pos = m => (m - a) / (b - a) * 100;
    const marks = []; for (let m = a; m < b; m += 60) marks.push(el('span', {textContent: m / 60 + ' h', style: `left:${pos(m)}%`}));
    line.replaceChildren(el('div', {className: 'planrow top'}, el('div'), el('div', {className: 'marks'}, marks)), ...db.screens.map(s => {
      const base = byId(db.layouts, s.layoutId)?.name;
      const lane = el('div', {className: 'lane', title: 'Cliquez sur une heure pour y programmer une information', onclick: e => {
        const r = lane.getBoundingClientRect(), m = Math.floor((a + (e.clientX - r.left) / r.width * (b - a)) / 30) * 30;
        open(null, {date: day, from: Math.min(m, 1380), screen: s.id});
      }}, el('span', {className: 'base', textContent: base ? 'Présentation permanente : ' + base : 'Aucune présentation permanente'}));
      // Une date précise passe avant ce qui se répète : elle est dessinée par-dessus.
      lane.append(...there.filter(p => p.screenIds.includes(s.id)).sort((x, y) => y.repeat - x.repeat).map(p => {
        const from = min(p.from), to = endMin(p.to);
        const c = el('button', {className: 'slot' + (p.repeat ? ' rep' : ''), title: `${p.title}, ${hours(p)}` + (p.owner ? ', par ' + p.owner : ''), style: `left:${pos(from)}%;width:${pos(to) - pos(from)}%`, onclick: e => { e.stopPropagation(); mine(p) ? open(p) : say(`« ${p.title} », ${hours(p)}` + (p.owner ? `, programmé par ${p.owner}.` : '.')); }},
          el('b', {textContent: p.title}), el('small', {textContent: `${p.from.slice(0, 5)} à ${p.to.slice(0, 5)}`}));
        return c;
      }));
      if (day === today() && nowMin() >= a && nowMin() <= b) lane.append(el('i', {className: 'nowline', style: `left:${pos(nowMin())}%`}));
      return el('div', {className: 'planrow'}, el('b', {textContent: s.login}), lane);
    }));
    if (!db.screens.length) line.replaceChildren(el('div', {className: 'emptybox', textContent: !db.me.everywhere ? 'Aucun écran ne vous est confié. Demandez à un administrateur.' : 'Aucun écran pour l’instant.' + (db.me.role === 'admin' ? ' Ajoutez-en un dans l’onglet Écrans.' : ' Demandez à un administrateur d’en ajouter un.')}));
    const key = p => (p.repeat && p.date < today() ? today() : p.date) + p.from;
    list.replaceChildren(...live.sort((x, y) => key(x) < key(y) ? -1 : 1).map(p => {
      const on = db.screens.filter(s => s.slotId === p.id), where = db.screens.filter(s => p.screenIds.includes(s.id)).map(s => s.login).join(', ');
      return el('div', {className: 'tile'}, el('div', {className: 'thumb'}, sceneOf(p) ? stillScene(sceneOf(p)) : ''), el('div', {className: 'name'}, p.title, el('small', {textContent: when(p)}), el('small', {textContent: 'Sur ' + where + (p.owner ? ', par ' + p.owner : '')})),
        on.length ? el('span', {className: 'tag ok', textContent: 'Affiché en ce moment'}) : null,
        mine(p) && el('div', {className: 'row'}, el('button', {className: 'b', textContent: 'Modifier', onclick: () => open(p)}), sure('Supprimer', 'Confirmer', async () => { await api('DELETE', '/api/admin/slots/' + p.id); await again(); })));
    }));
    if (!live.length) list.append(el('div', {className: 'emptybox', style: 'grid-column:1/-1', textContent: 'Rien de programmé. Les écrans montrent leur présentation permanente.'}));
  }
  const go = n => () => { day = n ? add(day, n) : today(); draw(); };
  main.replaceChildren(el('div', {className: 'head'}, el('div', {}, el('h1', {textContent: 'Programmation'}), el('p', {textContent: 'La présentation permanente tourne toute la journée. Une information programmée prend sa place, puis la présentation revient toute seule.'})),
    db.me.role === 'viewer' ? '' : el('button', {className: 'b big', textContent: db.me.asks ? 'Proposer une information' : 'Programmer une information', onclick: () => open(null, {})})),
    el('div', {className: 'bar2'}, el('button', {className: 'l', textContent: '‹', ariaLabel: 'Jour précédent', onclick: go(-1)}), el('button', {className: 'l', textContent: 'Aujourd’hui', onclick: go(0)}), el('button', {className: 'l', textContent: '›', ariaLabel: 'Jour suivant', onclick: go(1)}), date, label),
    line, el('h2', {textContent: 'En cours et à venir', style: 'margin:28px 0 12px'}), list);
  draw();
  return draw;
}

function messageScene(title, body, theme) {
  const [, background, color] = THEMES[theme], long = body.length;
  const zone = (id, y, h, text, size) => ({id, x: 4, y, w: 92, h, type: 'text', text, size, color, background, clear: true});
  const size = long <= 40 ? 13 : long <= 110 ? 9 : long <= 260 ? 6.5 : 4.5;
  return {fill: true, background, zones: [...(title ? [zone('titre', 5, 25, title, title.length <= 24 ? 13 : 8)] : []), ...(body ? [zone('texte', title ? 32 : 5, title ? 62 : 90, body, size)] : [])]};
}

const month = d => { const x = at(d); x.setMonth(x.getMonth() + 1); return x.toLocaleDateString('sv'); };
/** Ce que chaque affiche propose en exemple. */
const HINTS = {info: ['Accueil fermé vendredi', 'Le secrétariat vous reçoit de nouveau lundi à 8 h.'], sante: ['Lavons-nous les mains', 'Trente secondes avec du savon, avant chaque repas.'], evenement: ['Portes ouvertes', 'Venez découvrir nos locaux et rencontrer nos équipes.'], rappel: ['Dossiers à rendre', 'Dernier jour pour déposer votre dossier au secrétariat.'], bienvenue: ['Bienvenue à nos visiteurs', 'Présentez-vous à l’accueil, nous vous guidons.']};

/** Fenêtre unique : quoi, quand, où. */
export function slotBox(p, start, done) {
  const zones = p?.scene?.zones ?? [], media = zones.find(z => z.type === 'media'), get = id => zones.find(z => z.id === id)?.text ?? '';
  const layouts = db.layouts.filter(l => l.published);
  const poster = zones.find(z => z.type === 'model');
  let kind = !p || poster ? 'model' : p.layoutId ? 'layout' : media ? 'file' : 'message', model = poster?.model ?? 'info', photo = poster?.mediaId ?? null, theme = Math.max(0, THEMES.findIndex(t => t[1] === p?.scene?.background));
  let file = media?.mediaId ?? null, sending = false;
  const first = start?.from ?? Math.min(Math.floor(nowMin() / 30) * 30 + 30, 1380);

  // ---------- Quoi ----------
  const redraw = () => draw();
  const title = el('input', {maxLength: 60, value: get('titre'), placeholder: 'Infirmerie', oninput: redraw}), body = el('textarea', {rows: 4, maxLength: 600, value: get('texte'), placeholder: 'Écrivez votre message', oninput: redraw});
  const pTitle = el('input', {maxLength: 80, value: poster?.title ?? '', oninput: redraw}), pText = el('textarea', {rows: 3, maxLength: 600, value: poster?.text ?? '', oninput: redraw}), pWhere = el('input', {maxLength: 80, value: poster?.where ?? '', placeholder: 'Amphithéâtre', oninput: redraw}), pHours = el('input', {maxLength: 40, value: poster?.hours ?? '', placeholder: '18 h à 20 h', oninput: redraw});
  const pDay = el('input', {type: 'date', value: poster?.day ?? '', onchange: () => { if (repeat && !ended && pDay.value >= date.value) until.value = pDay.value; draw(); }}); // une affiche d'évènement s'arrête le jour même
  const kinds = MODELS.map(([k, name]) => el('button', {type: 'button', textContent: name, onclick: () => { model = k; draw(); }})), photoName = el('span', {className: 'soft'}), photoPick = el('input', {type: 'file', accept: 'image/*', className: 'upfile'}), noPhoto = el('button', {type: 'button', className: 'link', textContent: 'Retirer la photo', onclick: () => { photo = null; draw(); }});
  photoPick.onchange = run(async () => { const f = photoPick.files[0]; photoPick.value = ''; if (!f) return; photoName.textContent = 'Envoi…'; try { const r = await send(f, t => photoName.textContent = t); await reload(); photo = r.id; files.draw(); } finally { draw(); } });
  const swatches = el('div', {className: 'row'}, THEMES.map(([name, bg], i) => el('button', {type: 'button', className: 'swatch', title: name, ariaLabel: 'Couleur ' + name, style: `background:${bg}`, onclick: () => { theme = i; draw(); }})));
  const seconds = el('input', {type: 'number', min: 1, max: 3600, value: media?.seconds ?? 10}), sound = el('input', {type: 'checkbox', checked: !!media?.sound});
  const pdf = el('label', {className: 'i'}, 'Chaque page reste', seconds, 'secondes'), video = el('label', {className: 'i'}, sound, 'Avec le son');
  const files = finder(m => el('button', {type: 'button', className: 'it', onclick: () => { file = m.id; draw(); }}, pic(m), el('span', {}, m.name, el('small', {textContent: kindName(m)}))));
  const info = el('span', {textContent: 'ou cliquez pour le choisir sur ce PC'}), pick = el('input', {type: 'file', accept: ACCEPT});
  const drop = el('label', {className: 'drop', style: 'padding:14px;margin:0'}, pick, el('b', {textContent: 'Déposez votre fichier ici'}), info);
  const upload = async f => {
    if (!f || sending) return; sending = true; ok.disabled = true;
    await run(async () => {
      const r = await send(f, t => info.textContent = t); await reload(); file = r.id; files.draw();
      if (r.status === 'waiting') say('Ce fichier est en cours de conversion, cela peut prendre du temps. Vous pouvez déjà le programmer : il s’affichera dès qu’il sera prêt.');
    })();
    sending = false; ok.disabled = false; info.textContent = 'ou cliquez pour le choisir sur ce PC'; draw();
  };
  pick.onchange = () => { const f = pick.files[0]; pick.value = ''; upload(f); };
  drop.ondragover = e => { e.preventDefault(); drop.classList.add('over'); }; drop.ondragleave = () => drop.classList.remove('over');
  drop.ondrop = e => { e.preventDefault(); drop.classList.remove('over'); upload(e.dataTransfer.files[0]); };
  const layout = el('select', {onchange: redraw}, layouts.map(l => el('option', {value: l.id, textContent: l.name}))); if (p?.layoutId) layout.value = p.layoutId;
  const parts = {
    model: el('div', {className: 'props'}, el('div', {className: 'models'}, kinds), el('label', {}, 'Titre', pTitle), el('label', {}, 'Texte', pText), el('div', {className: 'two'}, el('label', {}, 'Date (facultatif)', pDay), el('label', {}, 'Heure (facultatif)', pHours)), el('label', {}, 'Lieu (facultatif)', pWhere),
      el('div', {className: 'row'}, el('button', {type: 'button', className: 'l', textContent: 'Ajouter une photo', onclick: () => photoPick.click()}), photoPick, photoName, noPhoto), db.me.role === 'admin' && !db.brand.logoId ? el('small', {className: 'soft', textContent: 'Pour ajouter vos couleurs et votre logo, ouvrez Paramètres, puis « Votre charte ».'}) : ''),
    message: el('div', {className: 'props'}, el('label', {}, 'Titre (facultatif)', title), el('label', {}, 'Message', body), swatches),
    file: el('div', {className: 'props'}, drop, pdf, video, el('div', {className: 'pickfile'}, files.node)),
    layout: el('div', {className: 'props'}, el('label', {}, 'Composition publiée', layout))
  };
  const tabs = Object.entries({model: 'Une affiche', message: 'Un message', file: 'Un fichier', ...(layouts.length ? {layout: 'Une composition'} : {})}).map(([k, t]) => el('button', {type: 'button', className: 'l', textContent: t, onclick: () => { kind = k; draw(); }, value: k}));

  // ---------- Quand ----------
  const date = el('input', {type: 'date', required: true, value: p?.date ?? start?.date ?? today(), onchange: () => { if (date.value && !p && !touched) days = [weekday(date.value)]; if (date.value && !ended) until.value = month(date.value); draw(); }});
  const until = el('input', {type: 'date', value: p ? p.until ?? '' : month(date.value), onchange: () => { ended = true; draw(); }}); let ended = !!p;
  const ends = el('div', {className: 'row'}, [['1 semaine', () => add(date.value, 7)], ['1 mois', () => month(date.value)], ['Sans fin', () => '']].map(([t, f]) => el('button', {type: 'button', className: 'l', textContent: t, onclick: () => { if (!date.value) return; until.value = f(); ended = true; draw(); }})));
  const from = el('input', {type: 'time', required: true, value: p?.from.slice(0, 5) ?? hm(first), onchange: () => { if (from.value && to.value && endMin(to.value) <= min(from.value)) to.value = hm(Math.min(min(from.value) + 60, 1440)); draw(); }});
  const to = el('input', {type: 'time', required: true, value: p?.to.slice(0, 5) ?? hm(first + 60), onchange: redraw});
  let repeat = p?.repeat ?? false, days = p?.days?.length ? [...p.days] : [weekday(date.value)], touched = !!p;
  const mode = [[false, 'Un seul jour'], [true, 'Plusieurs jours']].map(([v, t]) => el('button', {type: 'button', className: 'l', textContent: t, onclick: () => { repeat = v; draw(); }}));
  const dayB = DAYS.map((t, i) => el('button', {type: 'button', className: 'l day', textContent: t, ariaLabel: LONG[i], onclick: () => { touched = true; days = days.includes(i + 1) ? days.filter(d => d !== i + 1) : [...days, i + 1].sort(); draw(); }}));
  const dateText = el('span'), more = el('div', {className: 'props'}, el('label', {}, 'Jusqu’au (vide : sans fin)', until), ends, el('div', {className: 'row days7'}, dayB));

  // ---------- Où ----------
  const where = db.screens.map(s => el('input', {type: 'checkbox', value: s.id, checked: p ? p.screenIds.includes(s.id) : start?.screen ? start.screen === s.id : db.screens.length === 1, onchange: redraw}));
  const view = el('div', {className: 'thumb'}), sum = el('p', {style: 'margin:8px 0 0'}), ok = el('button', {className: 'b', textContent: db.me.asks ? 'Proposer' : p ? 'Enregistrer' : 'Programmer'});

  const poster2 = () => ({id: 'affiche', x: 0, y: 0, w: 100, h: 100, type: 'model', background: '#ffffff', model, title: pTitle.value.trim(), text: pText.value.trim(), day: pDay.value || null, hours: pHours.value.trim(), where: pWhere.value.trim(), mediaId: photo});
  function value() {
    const m = byId(db.media, file), l = byId(db.layouts, layout.value);
    const scene = kind === 'model' ? {fill: true, background: '#ffffff', zones: pTitle.value.trim() || pText.value.trim() ? [poster2()] : []} : kind === 'message' ? messageScene(title.value.trim(), body.value.trim(), theme)
      : kind === 'file' ? {fill: true, background: '#000000', zones: m ? [{id: 'fichier', x: 0, y: 0, w: 100, h: 100, type: 'media', mediaId: m.id, seconds: Math.round(+seconds.value) || 10, fit: 'contain', sound: sound.checked}] : []} : null;
    const name = kind === 'model' ? pTitle.value.trim() || pText.value.trim().split('\n')[0].slice(0, 40) : kind === 'message' ? title.value.trim() || body.value.trim().split('\n')[0].slice(0, 40) : kind === 'file' ? m?.name : l?.name;
    return {title: name || '', scene, layoutId: kind === 'layout' ? l?.id : null, repeat, date: date.value, until: repeat && until.value || null, days: repeat ? days : [], from: from.value + ':00', to: to.value + ':00', screenIds: where.filter(w => w.checked).map(w => w.value)};
  }
  function draw() {
    tabs.forEach(t => t.classList.toggle('on', t.value === kind)); mode[0].classList.toggle('on', !repeat); mode[1].classList.toggle('on', repeat);
    for (const k in parts) parts[k].hidden = k !== kind;
    [...swatches.children].forEach((s, i) => s.classList.toggle('on', i === theme));
    dayB.forEach((b, i) => { b.classList.toggle('on', days.includes(i + 1)); b.ariaPressed = days.includes(i + 1); });
    dateText.textContent = repeat ? 'À partir du' : 'Le'; more.hidden = !repeat;
    const m = byId(db.media, file); pdf.hidden = m?.kind !== 'pdf'; video.hidden = m?.kind !== 'video';
    kinds.forEach((b, i) => b.ariaPressed = String(MODELS[i][0] === model)); [pTitle.placeholder, pText.placeholder] = HINTS[model]; const ph = byId(db.media, photo); photoName.textContent = ph ? ph.name + (ph.status === 'ready' ? '' : ' (conversion en cours)') : ''; noPhoto.hidden = !ph;
    const v = value(); let scene = v.scene ?? byId(db.layouts, v.layoutId)?.draft;
    if (kind === 'model' && !scene.zones.length) scene = {...scene, zones: [{...poster2(), title: HINTS[model][0], text: HINTS[model][1]}]}; // un exemple, tant que rien n'est écrit
    view.replaceChildren(scene?.zones.length ? stillScene(scene) : 'Aperçu');
    const names = db.screens.filter(s => v.screenIds.includes(s.id)).map(s => s.login);
    sum.textContent = v.date && from.value && to.value && (!repeat || days.length) ? when(v) + (names.length ? ', sur ' + names.join(', ') : '') + '.' : '';
  }
  const form = el('form', {className: 'slotform'}, el('div', {}, el('h3', {textContent: '1. Quoi ?'}), el('div', {className: 'row seg'}, tabs), ...Object.values(parts)),
    el('div', {}, view, sum, el('h3', {}, '2. Quand ?', tip('Un créneau à une date précise passe avant un créneau qui se répète. À la fin, la présentation permanente revient toute seule.')), el('div', {className: 'row seg'}, mode), el('div', {className: 'props'}, el('label', {}, dateText, date), more, el('div', {className: 'two'}, el('label', {}, 'De', from), el('label', {}, 'À', to))),
      el('h3', {textContent: '3. Sur quel écran ?'}), ...where.map((w, i) => el('label', {className: 'i', style: 'margin-bottom:6px'}, w, db.screens[i].login))),
    el('div', {className: 'foot', style: 'grid-column:1/-1'}, el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => d.close()}), ok));
  form.onsubmit = run(async () => {
    const r = await api(p ? 'PUT' : 'POST', '/api/admin/slots' + (p ? '/' + p.id : ''), value());
    d.close(); await done(); say(r?.waiting ? 'Envoyé. Un administrateur doit l’accepter avant l’affichage. Suivez-le dans « Mes propositions ».' : p ? 'Programmation modifiée.' : 'C’est programmé. La présentation permanente reviendra toute seule ensuite.');
  });
  // L'aperçu se met à jour quand la conversion du fichier se termine.
  const watch = setInterval(run(async () => { const m = byId(db.media, file); if (sending || !m || !['waiting', 'converting'].includes(m.status)) return; await reload(); files.draw(); draw(); }), 2000);
  draw();
  const d = box(p ? 'Modifier la programmation' : 'Programmer une information', form); d.classList.add('slotdlg'); d.addEventListener('close', () => clearInterval(watch));
}
