import {plainOrigin, kinds, $, el, db, byId, say, api, run, reload, box, sure, tip, pic} from './util.js';
import {importCard} from './annuaire.js';

const clock = t => new Date(t).toLocaleTimeString('fr-FR', {hour: '2-digit', minute: '2-digit'});
const when = t => new Date(t).toLocaleString('fr-FR', {dateStyle: 'short', timeStyle: 'short'});
const plural = (n, one, many) => `${n} ${n > 1 ? many : one}`;
/** Relance une lecture tant que la page est affichée. */
function pulse(root, delay, read) { let t; const go = async () => { if (!root.isConnected) return; try { await read(); } catch {} t = setTimeout(go, delay()); }; t = setTimeout(go, delay()); return () => clearTimeout(t); }
/** Boutons ronds à choix unique ou multiple. */
function pills(options, chosen, change, many) {
  const row = el('div', {className: 'pills'});
  row.append(...options.map(([v, t]) => { const b = el('button', {type: 'button', textContent: t, ariaPressed: String(chosen().includes(v)), onclick: () => { change(v); [...row.children].forEach((x, i) => x.ariaPressed = String(chosen().includes(options[i][0]))); }}); return b; }));
  return row;
}

// ---------- Postes ----------
export async function postesPage(main, refresh) {
  const root = el('div'); main.replaceChildren(root);
  let d, picked = new Set(), filter = '', shown = '', folded;
  const load = async () => { d = await api('GET', '/api/admin/pc'); };
  const act = f => run(async () => { await f(); await load(); await reload(); draw(true); });
  const flip = (name, on) => run(async () => { try { await api('PUT', '/api/admin/pc/features', {[name]: on}); say(on ? 'Activé.' : 'Désactivé.'); } finally { await reload(); refresh('postes'); } })();
  const option = (name, title, text, on) => { const c = el('input', {type: 'checkbox', checked: on, onchange: () => flip(name, c.checked)}); return el('label', {className: 'opt'}, c, el('span', {}, el('b', {textContent: title}), el('small', {textContent: text}))); };
  const command = () => `SignTower-Poste-${db.version}.exe /S /SERVEUR=${plainOrigin()} /CLE=${d.key}`;

  function placeBox(p) {
    const name = el('input', {value: p?.name ?? '', maxLength: 80, required: true, placeholder: 'Bâtiment A'}), rule = el('input', {value: p?.rule ?? '', maxLength: 1000, placeholder: 'A1*, A2*'});
    const checks = db.screens.map(s => el('input', {type: 'checkbox', value: s.id, checked: p?.screenIds.includes(s.id) ?? false}));
    const f = el('form', {className: 'props', style: 'margin-top:12px'}, el('label', {}, 'Nom du lieu', name),
      el('label', {}, el('span', {className: 'lab'}, 'Noms des PC de ce lieu', tip('L’étoile remplace n’importe quelle suite de caractères. « A1* » prend tous les PC dont le nom commence par A1. Séparez plusieurs débuts par une virgule.')), rule),
      db.screens.length && el('fieldset', {}, el('legend', {textContent: 'Écrans SignTower installés dans ce lieu'}), checks.map((c, i) => { const o = d.places.find(x => x.id !== p?.id && x.screenIds.includes(db.screens[i].id)); return el('label', {className: 'i'}, c, db.screens[i].login + (o ? ` (aujourd’hui dans « ${o.name} »)` : '')); })),
      el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => b.close()}), el('button', {className: 'b', textContent: 'Enregistrer'})));
    f.onsubmit = act(async () => { await api(p ? 'PUT' : 'POST', '/api/admin/pc/places' + (p ? '/' + p.id : ''), {name: name.value, rule: rule.value, screenIds: checks.filter(c => c.checked).map(c => c.value)}); b.close(); });
    const b = box(p ? 'Modifier ce lieu' : 'Ajouter un lieu', f);
  }
  /** Lieu d'un PC : un clic le change. */
  const where = p => { const b = el('button', {type: 'button', className: 'link', title: 'Changer de lieu', textContent: byId(d.places, p.placeId)?.name ?? 'Sans lieu', onclick: () => {
    const s = el('select', {ariaLabel: 'Lieu de ' + p.name, onchange: () => { s.onblur = null; act(async () => { await api('POST', '/api/admin/pc/move', {ids: [p.id], placeId: s.value || null}); })(); }, onblur: () => s.replaceWith(b)}, el('option', {value: '', textContent: 'Selon le nom du PC'}), d.places.map(x => el('option', {value: x.id, textContent: x.name})));
    s.value = p.placeId ?? ''; b.replaceWith(s); s.focus(); }}); return p.forced ? el('span', {}, b, el('small', {textContent: ' choisi à la main'})) : b; };
  function draw(force) {
    const now = JSON.stringify([d.places, d.postes.map(p => [p.id, p.name, p.version, p.placeId, p.online, p.activity, p.problem]), db.pc, filter, [...picked], d.missing, d.ldap]);
    if (!force && (now === shown || root.contains(document.activeElement) && /INPUT|SELECT/.test(document.activeElement.tagName))) return; shown = now;
    const on = db.pc.alertsOn || db.pc.trailersOn, words = filter.toLowerCase(), everyone = [...d.postes, ...d.missing], list = everyone.filter(p => (p.name + ' ' + (byId(d.places, p.placeId)?.name ?? 'sans lieu') + (p.source ? ' à installer' : '')).toLowerCase().includes(words));
    picked = new Set([...picked].filter(i => byId(everyone, i)));
    const search = el('input', {type: 'search', placeholder: 'Rechercher un PC ou un lieu', value: filter, oninput: () => { filter = search.value; draw(true); const s = root.querySelector('input[type=search]'); s.focus(); s.setSelectionRange(filter.length, filter.length); }});
    const move = el('select', {ariaLabel: 'Ranger dans un lieu'}, el('option', {value: '', textContent: 'Ranger dans un lieu…'}), el('option', {value: '-', textContent: 'Selon le nom du PC'}), d.places.map(p => el('option', {value: p.id, textContent: p.name})));
    move.disabled = !picked.size; move.onchange = act(async () => { await api('POST', '/api/admin/pc/move', {ids: [...picked], placeId: move.value === '-' ? null : move.value}); picked.clear(); });
    const all = el('input', {type: 'checkbox', ariaLabel: 'Tout choisir', checked: list.length > 0 && list.every(p => picked.has(p.id)), onchange: () => { list.forEach(p => all.checked ? picked.add(p.id) : picked.delete(p.id)); draw(true); }});
    root.replaceChildren(el('h1', {textContent: 'Postes'}), el('p', {textContent: 'Les PC de l’établissement peuvent afficher des messages d’urgence et des trailers. Tout est désactivé tant que vous ne l’avez pas choisi ici.'}), kinds('postes', refresh),
      el('div', {className: 'card opts'}, option('alertsOn', 'Messages d’urgence', 'Un bouton « Urgence » apparaît dans le menu et prévient tous les PC et tous les écrans. Il complète l’alarme sonore et ne la remplace jamais.', db.pc.alertsOn), option('trailersOn', 'Trailers sur les PC', 'Des bandes-annonces passent sur les PC libres. Une invitation discrète s’affiche sur les PC occupés.', db.pc.trailersOn)),
      ...(!on ? [] : [
        el('div', {className: 'card', style: 'margin-top:18px'}, el('h2', {className: 'lab'}, '1. Installer le programme sur les PC', tip('Le programme « SignTower Poste » est un service Windows. ' + (db.posteSetup ? '' : 'Il est dans le même ZIP que le serveur. ') + 'Un PC déjà relié à un écran SignTower n’en a pas besoin.')),
          el('p', {textContent: 'Dans SCCM, créez une application avec cette commande. Sur un PC isolé, ouvrez simplement le fichier et collez l’adresse et la clé.'}), el('code', {className: 'cmd', textContent: command()}),
          el('div', {className: 'row', style: 'margin-top:10px'}, db.posteSetup ? el('a', {className: 'l', href: '/poste', textContent: 'Télécharger le programme'}) : '', el('button', {className: 'l', textContent: 'Copier la commande', onclick: run(() => copy(command()))}), el('button', {className: 'l', textContent: 'Copier la clé seule', onclick: run(() => copy(d.key))}),
            sure('Renouveler la clé', 'Confirmer : tous les PC devront être réinstallés', act(() => api('POST', '/api/admin/pc/key'))), tip('À faire seulement si la clé a été vue par quelqu’un qui ne devait pas la connaître. Les PC déjà installés ne seront plus reconnus tant qu’ils n’auront pas reçu la nouvelle.'))),
        el('div', {className: 'card', style: 'margin-top:18px'}, el('h2', {textContent: `2. Vérifier les PC (${d.postes.filter(p => p.online).length} allumés sur ${d.postes.length}${d.missing.length ? `, ${d.missing.length} à installer` : ''})`}),
          el('div', {className: 'row', style: 'margin:12px 0'}, search, move, picked.size ? sure(`Retirer de la liste (${picked.size})`, 'Confirmer', act(async () => { await api('POST', '/api/admin/pc/forget', {ids: [...picked]}); picked.clear(); })) : ''),
          list.length > 500 ? el('small', {textContent: `Les 500 premiers sur ${list.length} sont affichés. Utilisez la recherche pour trouver les autres.`}) : '',
          everyone.length ? el('div', {className: 'scroll'}, el('table', {}, el('tr', {}, el('th', {}, all), el('th', {textContent: 'PC'}), el('th', {textContent: 'Lieu'}), el('th', {textContent: 'État'}), el('th', {textContent: 'Version'})), list.slice(0, 500).map(p => { const c = el('input', {type: 'checkbox', ariaLabel: 'Choisir ' + p.name, checked: picked.has(p.id), onchange: () => { c.checked ? picked.add(p.id) : picked.delete(p.id); draw(true); }});
            return el('tr', {}, el('td', {}, c), el('td', {}, el('b', {textContent: p.name})), el('td', {}, where(p)), el('td', {}, p.source ? el('span', {className: 'tag warn', textContent: 'À installer'}) : el('span', {className: 'tag ' + (p.online ? 'ok' : ''), textContent: !p.online ? 'Éteint, vu le ' + when(p.lastSeen) : p.activity === 'playing' ? 'Diffuse un trailer' : p.activity === 'busy' ? 'Utilisé' : 'Libre'}), p.problem ? el('small', {className: 'bad', textContent: p.problem}) : ''), el('td', {textContent: p.version ?? ''})); })))
            : el('p', {textContent: 'Aucun PC pour l’instant. Chaque PC apparaît tout seul, moins d’une minute après l’installation.'})),
        el('details', {className: 'optional', open: folded ?? d.places.length > 0, ontoggle: e => { folded = e.target.open; }}, el('summary', {textContent: 'Facultatif : ranger les PC par lieu'}), el('p', {textContent: 'Inutile pour prévenir tout l’établissement. Utile seulement pour viser un bâtiment, ou pour choisir quels PC diffusent des trailers.'}),
        el('div', {className: 'card', style: 'margin-top:18px'}, el('h2', {textContent: 'Lieux'}), el('p', {textContent: 'Un lieu est un groupe de PC et d’écrans SignTower, par exemple un bâtiment ou un étage. C’est lui que l’on choisit pour envoyer une alerte ou un trailer. Un PC sans lieu ne reçoit que les alertes envoyées à tout l’établissement.'}),
          el('div', {className: 'places'}, d.places.map(p => { const n = d.postes.filter(x => x.placeId === p.id).length, w = d.missing.filter(x => x.placeId === p.id).length; return el('div', {}, el('b', {textContent: p.name}), el('small', {textContent: `${plural(n, 'PC', 'PC')}${w ? ` et ${w} à installer` : ''}, ${plural(p.screenIds.length, 'écran', 'écrans')}`}), p.screenIds.length ? el('small', {textContent: '📺 ' + p.screenIds.map(i => byId(db.screens, i)?.login).filter(Boolean).join(', ')}) : '', p.rule ? el('small', {textContent: '🖥️ Noms : ' + p.rule}) : '', el('div', {className: 'row'}, el('button', {className: 'l', textContent: 'Modifier', onclick: () => placeBox(p)}), sure('Supprimer', 'Confirmer', act(() => api('DELETE', '/api/admin/pc/places/' + p.id))))); })),
          el('button', {className: 'b', style: 'margin-top:12px', textContent: 'Ajouter un lieu', onclick: () => placeBox()})),
          importCard(d, async () => { await load(); await reload(); draw(true); }, () => refresh('settings')))]));
  }
  await load(); draw(true); pulse(root, () => 5000, async () => { await load(); draw(); });
}
export async function copy(text) {
  // Le presse-papiers moderne demande une page https : la sélection fonctionne partout.
  const t = el('textarea', {value: text, style: 'position:fixed;opacity:0'}); document.body.append(t); t.select(); const ok = document.execCommand('copy'); t.remove(); say(ok ? 'Copié.' : 'Sélectionnez le texte et faites Ctrl + C.');
}

// ---------- Messages d'urgence ----------
/** Bouton à maintenir deux secondes : un clic par erreur ne fait rien. */
function hold(text, cls, ready, act) {
  let t = 0, busy = false; const b = el('button', {type: 'button', className: 'hold ' + cls}, el('u'), el('span', {textContent: text}));
  const off = () => { clearTimeout(t); t = 0; b.classList.remove('go'); };
  const on = () => { if (t || busy) return; const no = ready(); if (no) return say(no); b.classList.add('go'); t = setTimeout(async () => { off(); busy = true; await run(act)(); busy = false; }, 2000); };
  b.onpointerdown = e => { if (e.button === 0) { b.setPointerCapture(e.pointerId); on(); } }; b.onpointerup = b.onpointercancel = b.onlostpointercapture = b.onblur = off; b.oncontextmenu = e => e.preventDefault();
  b.onkeydown = e => { if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); if (!e.repeat) on(); } }; b.onkeyup = off; return b;
}
/** Gros boutons, un par message préparé. Tout l'établissement est prévenu, sans rien d'autre à choisir. */
const bigButtons = done => el('div', {className: 'sosbtns'}, db.pc.messages.map(m => { const b = hold(m.name, 'big', () => '', async () => { await api('POST', '/api/admin/alert', {messageId: m.id, exercise: false, everywhere: true}); done(); }); b.append(el('small', {textContent: m.text})); b.style.background = m.color; return b; }));
/** Exemples pour commencer, à adapter. */
const IDEAS = [['Évacuation', 'Évacuation', 'Quittez le bâtiment par la sortie la plus proche et rejoignez le point de rassemblement.', '#c2410c'], ['Intempéries', 'Alerte météo', 'Restez à l’intérieur et éloignez-vous des fenêtres. Attendez les consignes.', '#1d4ed8'], ['Risque chimique', 'Risque chimique', 'Fermez les portes et les fenêtres. Coupez la ventilation. Ne sortez pas.', '#7c2d12'], ['Secours demandés', 'Secours demandés', 'Laissez libres les couloirs et l’entrée pour les secours.', '#166534']];
/** Crée ou modifie un message préparé : le bouton, ce qui s'affiche, et l'aperçu. */
function messageBox(m, all, done) {
  const v = {id: '', name: '', title: '', text: '', color: '#b3141b', end: false, ...m}, look = el('div', {className: 'msglook'}), put = run(async list => { await api('PUT', '/api/admin/alert/messages', list); d.close(); await done(); });
  const field = (k, o, tag = 'input') => el(tag, {value: v[k], required: true, ...o, oninput: e => { v[k] = e.target.value; draw(); }}), name = field('name', {maxLength: 30, placeholder: 'Évacuation'}), title = field('title', {maxLength: 60, placeholder: 'Évacuation'}), text = field('text', {maxLength: 300, rows: 3, placeholder: 'Quittez le bâtiment par la sortie la plus proche.'}, 'textarea'), color = field('color', {type: 'color', ariaLabel: 'Couleur'});
  const draw = () => { const b = el('div', {className: 'fakebtn'}, v.name || 'Votre bouton', el('small', {textContent: v.text || 'Votre consigne'})); b.style.background = v.color; const w = el('div', {className: 'wallmock'}, el('b', {textContent: v.title || 'Votre titre'}), el('span', {textContent: v.text || 'Votre consigne'})); w.style.background = v.color; look.replaceChildren(...(v.end ? [] : [el('small', {textContent: 'Le bouton à maintenir'}), b]), el('small', {textContent: 'Ce qui s’affiche sur un écran'}), w); };
  const f = el('form', {className: 'msgform'}, el('div', {className: 'props'}, m ? '' : el('div', {}, el('b', {textContent: 'Partir d’un exemple'}), el('div', {className: 'pills', style: 'margin-top:8px'}, IDEAS.map(([n, t, x, c]) => el('button', {type: 'button', textContent: n, onclick: () => { [v.name, v.title, v.text, v.color] = [name.value, title.value, text.value, color.value] = [n, t, x, c]; draw(); }})))),
    v.end ? '' : el('label', {}, 'Nom du bouton', name), el('label', {}, 'Titre affiché', title), el('label', {}, 'Consigne', text), el('label', {}, 'Couleur', color), el('small', {className: 'soft', textContent: 'Faites valider le texte par la direction, et comparez-le au plan de sûreté de l’établissement.'})), look,
    el('div', {className: 'foot', style: 'grid-column:1/-1'}, m && !m.end && all.length > 2 ? sure('Supprimer ce message', 'Confirmer la suppression', () => put(all.filter(x => x !== m))) : '', el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => d.close()}), el('button', {className: 'b', textContent: m ? 'Enregistrer' : 'Créer le message'})));
  if (v.end) name.required = false;
  f.onsubmit = e => { e.preventDefault(); if (!m && all.length >= 12) return say('Douze messages au maximum. Supprimez-en un d’abord.'); put(m ? all.map(x => x === m ? v : x) : [...all.filter(x => !x.end), v, ...all.filter(x => x.end)]); };
  draw(); const d = box(!m ? 'Créer un message d’alerte' : m.end ? 'Message de fin d’alerte' : 'Modifier « ' + m.name + ' »', f); d.classList.add('wide');
}
const SOS = 'Maintenez le bouton 2 secondes. Le message part aussitôt sur tous les PC et tous les écrans allumés.';
/** Fenêtre d'urgence, ouverte depuis toutes les pages. */
export function emergency(done, more) {
  if (document.querySelector('dialog.sos')) return;
  const b = box('Prévenir tout l’établissement', el('p', {textContent: SOS}), bigButtons(() => { b.close(); done(); }), el('p', {className: 'warnbox', textContent: 'Déclenchez aussi l’alarme sonore : ce message ne la remplace pas.'}),
    el('div', {className: 'foot'}, el('button', {type: 'button', className: 'link', textContent: 'Faire un exercice, ou viser un seul lieu', onclick: () => { b.close(); more(); }}), el('button', {type: 'button', className: 'l', textContent: 'Fermer', onclick: () => b.close()})));
  b.classList.add('sos');
}
const STYLES = [['coin', 'Notification', 'une petite carte en bas à droite'], ['haut', 'Bandeau en haut', 'une bande en haut de l’écran'], ['bas', 'Bandeau en bas', 'une bande au-dessus de la barre des tâches'], ['fenetre', 'Fenêtre', 'une fenêtre au milieu'], ['plein', 'Plein écran', 'tout l’écran, pour être sûr d’être vu']];
/** Compte rendu, dans un nouvel onglet, à imprimer ou à garder en PDF. */
const report = (id, text = 'Compte rendu', cls = 'link') => el('button', {type: 'button', className: cls, textContent: text, onclick: () => open('/rapport.html?id=' + id, '_blank')});
export async function alertPage(main, go) {
  const root = el('div'); main.replaceChildren(root);
  let d, own = {title: '', text: '', color: '#08434c', minutes: 30, style: 'coin'}, mine = true, message = null, places = ['*'], real = null, view = '', other = false, shown = '';
  const load = async () => { d = await api('GET', '/api/admin/alert'); };
  let recount = () => {};
  const list = (a, n = 3) => a.slice(0, n).join(', ') + (a.length > n ? ` et ${a.length - n} de plus` : '');
  /** PC et écrans que le message toucherait, avec ce qui est allumé. */
  const reach = ids => { const all = ids.includes('*'), some = d.places.filter(p => ids.includes(p.id)), sum = k => some.reduce((n, p) => n + p[k], 0), screens = all ? d.screens : [...new Map(some.flatMap(p => p.screens).map(s => [s.id, s])).values()]; return {pcs: all ? d.pcs : sum('pcs'), online: all ? d.online : sum('online'), screens, lit: screens.filter(s => s.online).length, name: all ? 'Tout l’établissement' : some.map(p => p.name).join(', ')}; };
  const lonely = () => { const inside = new Set(d.places.flatMap(p => p.screens.map(s => s.id))); return {pcs: d.pcs - d.places.reduce((n, p) => n + p.pcs, 0), screens: d.screens.filter(s => !inside.has(s.id))}; };
  const wall = (m, exercise) => { const w = el('div', {className: 'wallmock'}, exercise ? el('i', {textContent: 'EXERCICE'}) : '', el('b', {textContent: m.title}), el('span', {textContent: m.text})); w.style.background = m.color; return w; };
  /** Aperçu d'un message global dans son format, sur un PC puis sur un écran. */
  const sketch = m => { const [, name, what] = STYLES.find(s => s[0] === m.style), one = cls => { const w = el('div', {className: `msgmini ${cls} ${m.style}`}, cls === 'pc' ? el('i') : pic1(), el('div', {}, el('b', {textContent: m.title}), el('span', {textContent: m.text}), cls === 'pc' ? el('em', {textContent: '× Fermer'}) : '', el('small', {className: 'rest', textContent: (cls === 'pc' ? 'Se ferme tout seul dans ' : 'Encore ') + span(m.minutes)}))); w.style.setProperty('--k', m.color); return w; }; return [el('small', {textContent: `Sur un PC : ${what}`}), one('pc'), el('small', {textContent: 'Sur un écran SignTower : vos contenus ' + (m.style === 'plein' ? 'sont cachés pendant ce temps' : 'continuent derrière')}), one('tv')]; };
  const span = n => n < 60 ? n + ' min' : n / 60 + ' h';
  const pic1 = () => el('u', {textContent: 'Vos contenus'});
  const preview = (m, exercise) => { const w = el('div', {className: 'popmock'}, el('b', {textContent: (exercise ? 'EXERCICE : ' : '') + m.title}), el('span', {textContent: m.text}), el('em', {textContent: m.end ? 'Fermer' : 'J’ai compris'})); w.style.setProperty('--k', m.color); return el('div', {className: 'pcmock'}, w); };
  const running = () => d.current && !d.current.endedAt;
  function draw(force) {
    const v = d.current && !other ? 'live' : 'form', now = v === 'live' ? JSON.stringify(d.current) : JSON.stringify([d.messages, d.places.map(p => [p.id, p.name]), d.may, d.mayInform, d.history.length]);
    if (v === 'live' && view === 'live' && !force) { if (now !== shown) live(); shown = now; return; }
    if (v === view && !force && now === shown) return recount(); view = v; shown = now; v === 'live' ? live(true) : form();
  }
  function form() {
    const shape = () => mine ? {title: own.title || 'Votre titre', text: own.text || 'Votre message', color: own.color, style: own.style, minutes: own.minutes} : message;
    const ap = el('div'), show = () => { const m = shape(), ex = !mine && real === false; ap.replaceChildren(...(m?.style ? sketch(m) : m ? [el('small', {textContent: 'Sur un PC : une fenêtre au milieu, sans son'}), preview(m, ex), el('small', {textContent: 'Sur un écran SignTower : tout l’écran'}), wall(m, ex)] : [el('div', {className: 'pcmock'}, el('p', {textContent: 'Choisissez un message'}))])); recount(); };
    const color = {id: '', name: '✏️ Mon message', text: 'Une information, écrite librement. Elle se retire toute seule.', color: own.color};
    const choices = [color, ...(d.may || !d.mayInform ? d.messages.filter(m => !m.end) : [])].map(m => { const b = el('button', {type: 'button', ariaPressed: String(m === color ? mine : !mine && message?.id === m.id), onclick: () => { mine = m === color; message = mine ? null : m; choices.forEach(x => x.ariaPressed = String(x === b)); free.hidden = !mine; kind.hidden = mine; show(); }}, el('i'), el('b', {textContent: m.name}), el('small', {textContent: m.text})); b.style.setProperty('--k', m.color); return b; });
    const write = (k, o, tag = 'input') => el(tag, {value: own[k], ...o, oninput: e => { own[k] = e.target.value; show(); }}), last = el('select', {onchange: () => { own.minutes = +last.value; show(); }}, [[5, '5 minutes'], [15, '15 minutes'], [30, '30 minutes'], [60, '1 heure'], [120, '2 heures'], [480, 'La journée (8 heures)']].map(([v, n]) => el('option', {value: v, textContent: n}))); last.value = own.minutes;
    const free = el('div', {className: 'props free', hidden: !mine}, el('label', {}, 'Titre', write('title', {maxLength: 60, placeholder: 'Coupure d’internet'})), el('label', {}, 'Message', write('text', {maxLength: 300, rows: 3, placeholder: 'Le réseau sera coupé de 14 h à 15 h.'}, 'textarea')),
      el('div', {}, el('b', {className: 'lab'}, 'Affichage', tip('Ce choix ne concerne que « Mon message ». Une alerte d’urgence s’affiche toujours en grand.')), pills(STYLES.map(s => [s[0], s[1]]), () => [own.style], v => { own.style = v; show(); })),
      el('div', {className: 'two'}, el('label', {}, 'Retirer après', last), el('label', {}, 'Couleur', pills([['#08434c', 'Violet'], ['#1d4ed8', 'Bleu'], ['#166534', 'Vert'], ['#b45309', 'Orange']], () => [own.color], v => { own.color = v; show(); }))));
    const kind = el('div', {className: 'card', hidden: mine}, el('h2', {textContent: 'Réel ou exercice ?'}), pills([[true, 'Alerte réelle'], [false, 'Exercice']], () => real === null ? [] : [real], v => { real = v; show(); }), el('p', {style: 'margin:12px 0 0', textContent: 'Un exercice s’affiche aux mêmes endroits, avec le mot EXERCICE au-dessus du message.'}));
    const lines = {}, summary = el('p', {className: 'reach'}), lost = el('p', {className: 'warnbox', hidden: true});
    const detail = r => [el('small', {textContent: r.pcs ? `🖥️ ${plural(r.pcs, 'PC', 'PC')}, dont ${plural(r.online, 'allumé', 'allumés')}` : '🖥️ Aucun PC'}), el('small', {textContent: r.screens.length ? `📺 ${plural(r.screens.length, 'écran', 'écrans')} : ${list(r.screens.map(s => s.login))}` : '📺 Aucun écran SignTower'})];
    const spots = [['*', 'Tout l’établissement'], ...d.places.map(p => [p.id, p.name])].map(([id, name]) => { lines[id] = el('span'); return el('button', {type: 'button', value: id, onclick: () => { places = id === '*' ? places.includes('*') ? [] : ['*'] : places.includes(id) ? places.filter(p => p !== id) : [...places.filter(p => p !== '*'), id]; recount(); }}, el('b', {textContent: name}), lines[id]); });
    recount = () => {
      for (const b of spots) { b.ariaPressed = String(places.includes(b.value)); lines[b.value].replaceChildren(...detail(reach([b.value]))); }
      const r = reach(places), off = r.pcs - r.online, dark = r.screens.length - r.lit, n = lonely();
      summary.replaceChildren(...(!places.length ? ['Choisissez un lieu pour savoir qui verra le message.'] : !r.pcs && !r.screens.length ? [el('b', {textContent: 'Personne ne verra le message : '}), 'il n’y a ni PC ni écran ici.'] : [...(r.online + r.lit ? ['Le message s’affichera sur ', el('b', {textContent: [r.online ? plural(r.online, 'PC allumé', 'PC allumés') : '', r.lit ? plural(r.lit, 'écran allumé', 'écrans allumés') : ''].filter(Boolean).join(' et ')}), '.'] : [el('b', {textContent: 'Tout est éteint ici : personne ne verra le message pour l’instant.'})]),
        off + dark ? ` ${[off ? plural(off, 'PC éteint', 'PC éteints') : '', dark ? plural(dark, 'écran éteint', 'écrans éteints') : ''].filter(Boolean).join(' et ')} : le message y apparaîtra seulement en cas d’allumage tant que le message est en place.` : '']));
      const who = [n.pcs ? plural(n.pcs, 'PC', 'PC') : '', n.screens.length ? `${plural(n.screens.length, 'écran', 'écrans')} (${list(n.screens.map(s => s.login))})` : ''].filter(Boolean).join(' et '), one = n.pcs + n.screens.length === 1;
      lost.hidden = !who || !d.places.length; lost.textContent = `${who} ${one ? 'n’est' : 'ne sont'} dans aucun lieu : ${one ? 'il ne reçoit' : 'ils ne reçoivent'} que les messages envoyés à « Tout l’établissement ». Un administrateur peut ${one ? 'le' : 'les'} ranger dans l’onglet Postes.`;
      go2.querySelector('span').textContent = mine ? 'Maintenir 2 secondes pour envoyer' : message && places.length && real !== null ? `Maintenir 2 secondes : ${real ? 'ALERTE RÉELLE' : 'exercice'} « ${message.name} »` : 'Maintenir 2 secondes pour déclencher'; go2.classList.toggle('calm', mine);
    };
    const go2 = hold('', 'red', () => !(mine ? d.mayInform : d.may) ? 'Vous n’êtes pas dans la liste des personnes autorisées.' : mine && !(own.title.trim() && own.text.trim()) ? 'Écrivez un titre et un message.' : !mine && !message ? 'Choisissez un message.' : !places.length ? 'Choisissez où l’afficher.' : !mine && real === null ? 'Précisez : alerte réelle ou exercice ?' : '',
      async () => { await api('POST', '/api/admin/alert', {...(mine ? own : {messageId: message.id, exercise: !real}), everywhere: places.includes('*'), placeIds: places.filter(p => p !== '*')}); own.title = own.text = ''; mine = true; message = null; places = ['*']; real = null; other = false; await load(); await reload(); draw(true); });
    root.replaceChildren(el('h1', {textContent: 'Messages sur les PC et les écrans'}),
      d.may ? el('div', {className: 'card soscard'}, el('h2', {textContent: '🚨 Urgence : prévenir tout le monde'}), el('p', {textContent: SOS + ' Le bouton « Urgence », en haut du menu, fait la même chose depuis toutes les pages.'}), bigButtons(async () => { other = false; await load(); await reload(); draw(true); }), prepared(), el('p', {textContent: 'Ce message complète l’alarme sonore et ne la remplace pas. Un appareil éteint ou déconnecté ne le reçoit pas.'}))
        : db.me.role === 'admin' ? el('div', {className: 'card soscard'}, el('p', {className: 'warnbox', textContent: d.mayInform ? 'Vous pouvez envoyer « Mon message », mais pas déclencher d’alerte : vous n’êtes pas dans la liste des personnes autorisées, plus bas.' : 'Vous pouvez préparer les messages, mais pas en envoyer : vous n’êtes pas dans la liste des personnes autorisées, plus bas.'}), prepared()) : '',
      el('h2', {className: 'calmtitle', textContent: d.may ? '📣 Sans urgence : informer, ou faire un exercice' : '📣 Informer, sans urgence'}),
      el('div', {className: 'alertgrid'}, el('div', {}, el('div', {className: 'card'}, el('h2', {textContent: 'Quel message ?'}), el('div', {className: 'choices'}, choices), free), kind,
        d.places.length ? el('div', {className: 'card'}, el('h2', {textContent: 'Qui doit le voir ?'}), el('p', {}, 'Tout l’établissement, ou seulement certains ', el('b', {textContent: 'lieux'}), '. Un lieu est un groupe de PC et d’écrans, par exemple un bâtiment. ', el('button', {type: 'button', className: 'link', textContent: 'Comprendre les lieux', onclick: () => go('help', 'alerte')})), el('div', {className: 'spots'}, spots), lost) : ''),
      el('div', {}, el('div', {className: 'card'}, el('h2', {textContent: 'Ce qui va s’afficher'}), ap), summary, go2, el('p', {textContent: 'Chaque envoi est noté dans l’historique, avec votre nom.'}), running() ? el('button', {className: 'l', textContent: 'Revenir au message en cours', onclick: () => { other = false; draw(true); }}) : '')),
      d.history.length ? el('div', {className: 'card', style: 'margin-top:18px'}, el('h2', {textContent: 'Historique'}), el('div', {className: 'scroll'}, el('table', {}, el('tr', {}, ['Date', 'Message', 'Lieu', 'Par', 'Affiché', 'Lu', 'Fin', ''].map(t => el('th', {textContent: t}))), d.history.map(h => el('tr', {}, el('td', {textContent: when(h.at)}), el('td', {}, el('b', {textContent: h.name}), h.exercise ? ' (exercice)' : h.info ? ' (information)' : ''), el('td', {textContent: h.where}), el('td', {textContent: h.by}), el('td', {textContent: `${h.shown} / ${h.total}`}), el('td', {textContent: h.read}), el('td', {textContent: h.endedAt ? when(h.endedAt) + ', ' + h.endedBy : 'en cours'}), el('td', {}, h.info ? '' : report(h.id))))))) : '',
      db.me.role === 'admin' ? settings() : '');
    show();
  }
  /** Les messages préparés se créent et se modifient là où on les voit. */
  function prepared() {
    if (db.me.role !== 'admin') return '';
    const saved = async () => { message = null; mine = true; await load(); await reload(); draw(true); say('Message enregistré.'); };
    return el('div', {className: 'prepared'}, el('button', {type: 'button', className: 'b', textContent: '➕ Créer un message d’alerte', onclick: () => messageBox(null, d.messages, saved)}), el('span', {textContent: 'Modifier :'}), d.messages.map(m => el('button', {type: 'button', className: 'l', textContent: m.end ? 'Fin d’alerte' : m.name, onclick: () => messageBox(m, d.messages, saved)})));
  }
  function live(first) {
    const a = d.current, info = a.info, over = !!a.endedAt, T = a.targets, done = t => over ? t.endShown : t.shown, order = t => !done(t) && t.online ? 0 : !done(t) ? 1 : t.read || t.screen ? 3 : 2;
    const tell = t => over ? t.endShown ? 'fin affichée' : t.shown ? 'fin en attente' : t.online ? 'message non affiché' : 'éteint' : t.read ? 'affiché et lu' : t.shown ? 'affiché' : t.online ? 'envoi…' : 'éteint';
    const box1 = (label, list, note) => el('div', {}, label, el('b', {textContent: `${list.filter(t => t.shown).length} / ${list.length}`}), el('small', {textContent: note})), pcs = T.filter(t => !t.screen), screens = T.filter(t => t.screen);
    const head = el('div', {className: 'live' + (over ? ' over' : info ? ' info' : '')}, el('div', {}, el('b', {textContent: (over ? 'Fin d’alerte envoyée' : a.exercise ? 'Exercice en cours' : info ? 'Message affiché' : 'Alerte en cours') + ' : ' + (info ? a.name : a.name.toLowerCase())}), el('p', {textContent: `${a.where}. ${info ? 'Envoyé' : 'Déclenchée'} par ${a.by} à ${clock(a.at)}${info ? `, retiré tout seul à ${clock(a.until)}` : ''}${over ? `, terminée par ${a.endedBy} à ${clock(a.endedAt)}` : ''}.`})), el('time'));
    const body = [el('div', {className: 'counts'}, box1('PC', pcs, info ? `message affiché, fermé sur ${pcs.filter(t => t.read).length}` : `message affiché, ${pcs.filter(t => t.read).length} avec « J’ai compris »`), box1('Écrans SignTower', screens, 'message affiché')),
      ...(!T.length ? [el('div', {className: 'card'}, el('p', {textContent: 'Aucun PC ni écran dans ce lieu.'}))] : [...new Set(T.map(t => t.place))].sort((x, y) => !x - !y || x.localeCompare(y, 'fr', {numeric: true})).map(place => { const here = T.filter(t => t.place === place), yes = here.filter(done).length;
        return el('div', {className: 'card group'}, el('h2', {textContent: place || 'Dans aucun lieu'}), el('p', {textContent: `${over ? 'Fin affichée' : 'Message affiché'} sur ${yes} des ${plural(here.length, 'appareil', 'appareils')} de ce groupe.`}), el('div', {className: 'targets'}, here.sort((x, y) => order(x) - order(y) || x.name.localeCompare(y.name, 'fr', {numeric: true})).map(t => el('div', {className: done(t) ? 'ok' : t.online ? '' : 'ko', title: t.screen ? 'Écran SignTower' : 'PC'}, (t.screen ? '📺 ' : '🖥️ ') + t.name, el('small', {textContent: tell(t)}))))); }))];
    if (!first && root.querySelector('.live') && root.querySelector('.live').classList.contains('over') === over) { root.querySelector('.livebody').replaceChildren(...body); return; } // le bouton maintenu n'est pas remplacé sous le doigt
    head.append(over ? el('div', {className: 'row'}, report(a.id, 'Compte rendu à imprimer', 'l'), el('button', {className: 'l', textContent: 'Nouveau message', onclick: () => { other = true; draw(true); }})) : d.may || info && d.mayInform ? el('div', {className: 'row'}, el('button', {className: 'l', textContent: 'Changer de message', onclick: () => { other = true; draw(true); }}), info ? el('button', {className: 'l', textContent: 'Retirer maintenant', onclick: run(async () => { await api('POST', `/api/admin/alert/${a.id}/end`); await load(); await reload(); draw(true); say('Message retiré.'); })}) : hold('Maintenir : fin d’alerte', 'white', () => '', async () => { await api('POST', `/api/admin/alert/${a.id}/end`); await load(); await reload(); draw(true); })) : '');
    root.replaceChildren(el('h1', {textContent: 'Messages sur les PC et les écrans'}), head, el('div', {className: 'livebody'}, body)); beat();
  }
  function beat() { const t = root.querySelector('.live time'); if (!t || !d.current) return; const s = Math.max(0, Math.round((new Date(d.current.endedAt ?? Date.now() + skew) - new Date(d.current.at)) / 1000)); t.textContent = `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`; }
  function settings() {
    const people = el('div', {className: 'row'}, 'Chargement…'); let checks = [];
    run(async () => { const p = await api('GET', '/api/admin/pc'); checks = db.users.map(u => el('input', {type: 'checkbox', value: u.id, checked: p.alerters.includes(u.id), onchange: run(async () => { await api('PUT', '/api/admin/pc/alerters', {ids: checks.filter(c => c.checked).map(c => c.value)}); await reload(); await load(); say('Liste enregistrée.'); if (view === 'form') draw(true); })})); people.replaceChildren(...checks.map((c, i) => el('label', {className: 'i'}, c, db.users[i].login))); })();
    return el('details', {className: 'card', style: 'margin-top:18px', open: !d.may}, el('summary', {}, el('b', {textContent: 'Réglages (administrateurs)'})),
      el('h3', {className: 'lab'}, 'Personnes autorisées à déclencher', tip('L’administrateur qui active les messages est coché d’office. Chacun utilise son propre compte : son nom est noté à chaque alerte.')), people,
      el('p', {style: 'margin:12px 0 0'}, 'Pour autoriser quelqu’un à envoyer seulement « Mon message », sans l’alerte d’urgence, ouvrez ', el('button', {type: 'button', className: 'link', textContent: 'Utilisateurs', onclick: () => go('users')}), '.'));
  }
  let skew = 0; await load(); skew = new Date(d.now) - Date.now(); draw(true);
  pulse(root, () => running() ? 1500 : 6000, async () => { await load(); if (view === 'live' || !root.contains(document.activeElement)) draw(); });
  const t = setInterval(() => root.isConnected ? beat() : clearInterval(t), 500);
}

// ---------- Trailers ----------
const DAYS = [[1, 'lun.'], [2, 'mar.'], [3, 'mer.'], [4, 'jeu.'], [5, 'ven.'], [6, 'sam.'], [7, 'dim.']];
export async function trailersPage(main) {
  const root = el('div'); main.replaceChildren(root); let d, shown = '';
  const load = async () => { d = await api('GET', '/api/admin/trailers'); };
  const act = f => run(async () => { await f(); await load(); draw(true); });
  const names = t => t.placeIds.map(i => byId(d.places, i)?.name).filter(Boolean).join(', ');
  function edit(t) {
    const videos = db.media.filter(m => m.kind === 'video' && m.status === 'ready'); let chosen = t?.placeIds ?? [];
    const media = el('select', {required: true}, el('option', {value: '', textContent: 'Choisissez une vidéo'}), videos.map(m => el('option', {value: m.id, textContent: m.name}))), title = el('input', {value: t?.title ?? '', maxLength: 80}), info = el('input', {value: t?.info ?? '', maxLength: 120, placeholder: 'Jeudi à 18 h, amphithéâtre'}), from = el('input', {type: 'date', value: t?.from ?? ''}), until = el('input', {type: 'date', value: t?.until ?? ''});
    media.value = t?.mediaId ?? ''; media.onchange = () => { if (!title.value) title.value = byId(videos, media.value)?.name ?? ''; };
    const f = el('form', {className: 'props', style: 'margin-top:12px'}, videos.length ? '' : el('p', {className: 'warnbox', textContent: 'Importez d’abord la vidéo dans l’onglet Fichiers.'}), el('label', {}, 'Vidéo', media), el('label', {}, 'Titre', title), el('label', {}, el('span', {className: 'lab'}, 'Où et quand voir le film', tip('Cette ligne apparaît dans l’invitation, sous le titre.')), info),
      el('div', {}, el('b', {textContent: 'Sur les PC de'}), d.places.length ? pills(d.places.map(p => [p.id, p.name]), () => chosen, v => chosen = chosen.includes(v) ? chosen.filter(x => x !== v) : [...chosen, v]) : el('p', {textContent: 'Un administrateur doit d’abord créer des lieux dans l’onglet Postes.'})),
      el('div', {className: 'two'}, el('label', {}, 'À partir du', from), el('label', {}, 'Jusqu’au', until)), el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => b.close()}), el('button', {className: 'b', textContent: 'Enregistrer'})));
    f.onsubmit = act(async () => { await api(t ? 'PUT' : 'POST', '/api/admin/trailers' + (t ? '/' + t.id : ''), {mediaId: media.value, title: title.value, info: info.value, placeIds: chosen, from: from.value || null, until: until.value || null}); b.close(); say('Enregistré. Les PC copient la vidéo à l’avance.'); });
    const b = box(t ? 'Modifier ce trailer' : 'Ajouter un trailer', f);
  }
  function draw(force) {
    const now = JSON.stringify(d); if (!force && (now === shown || root.contains(document.activeElement) && /INPUT|SELECT/.test(document.activeElement.tagName))) return; shown = now;
    const r = {...d.rules, days: [...d.rules.days]}, save = act(async () => { await api('PUT', '/api/admin/trailers/rules', r); say('Horaires enregistrés.'); }), on = d.postes.filter(p => p.online), field = (k, o, get) => el('input', {...o, onchange: e => { r[k] = get(e.target); save(); }});
    const stop = el('button', {className: r.stopped ? 'b' : 'b danger', textContent: r.stopped ? 'Reprendre la diffusion' : 'Tout arrêter', onclick: () => { r.stopped = !r.stopped; save(); }});
    root.replaceChildren(el('h1', {textContent: 'Trailers'}), el('div', {className: 'bandrow'}, el('p', {textContent: r.stopped ? 'La diffusion est arrêtée sur tous les PC.' : d.active ? 'La diffusion est ouverte en ce moment.' : 'Hors des horaires : rien n’est diffusé en ce moment.'}), stop, tip('L’arrêt est immédiat sur tous les PC allumés. Il dure jusqu’à ce que vous repreniez la diffusion.')),
      el('div', {className: 'counts'}, el('div', {}, 'PC concernés', el('b', {textContent: `${on.length} / ${d.postes.length}`}), el('small', {textContent: 'allumés'})), el('div', {}, 'Diffusent en ce moment', el('b', {textContent: on.filter(p => p.activity === 'playing').length}), el('small', {textContent: 'PC libres'})), el('div', {}, 'Vidéos copiées', el('b', {textContent: `${d.postes.filter(p => p.ready === p.wanted).length} / ${d.postes.length}`}), el('small', {textContent: 'PC prêts'}))),
      el('div', {className: 'two2'}, el('div', {className: 'card'}, el('h2', {textContent: 'À l’affiche'}), el('div', {className: 'rows'}, d.trailers.map(t => { const m = byId(db.media, t.mediaId); return el('div', {}, el('div', {className: 'thumb'}, m ? pic(m) : ''), el('div', {className: 'name'}, el('b', {textContent: t.title}), el('small', {style: 'display:block', textContent: [t.info, names(t), t.until && 'jusqu’au ' + new Date(t.until + 'T12:00').toLocaleDateString('fr-FR')].filter(Boolean).join(' · ')}), el('small', {style: 'display:block', textContent: `${plural(t.plays, 'passage', 'passages')}, ${plural(t.views, 'lecture demandée', 'lectures demandées')}`})), el('div', {className: 'row'}, el('button', {className: 'l', textContent: 'Modifier', onclick: () => edit(t)}), sure('Retirer', 'Confirmer', act(() => api('DELETE', '/api/admin/trailers/' + t.id))))); }), !d.trailers.length ? el('p', {textContent: 'Aucun trailer. Les PC restent comme d’habitude.'}) : ''), el('button', {className: 'b', style: 'margin-top:12px', textContent: 'Ajouter un trailer', onclick: () => edit()})),
        el('div', {className: 'card props'}, el('h2', {textContent: 'Quand et comment'}), pills(DAYS, () => r.days, v => { r.days = r.days.includes(v) ? r.days.filter(x => x !== v) : [...r.days, v]; save(); }), el('div', {className: 'two'}, el('label', {}, 'De', field('from', {type: 'time', value: r.from.slice(0, 5)}, e => e.value)), el('label', {}, 'À', field('to', {type: 'time', value: r.to.slice(0, 5)}, e => e.value))),
          el('label', {}, el('span', {className: 'lab'}, 'PC libre : attendre (minutes)', tip('Un PC est libre quand personne n’y a ouvert de session. La vidéo commence après ce temps sans clavier ni souris. Au premier mouvement, l’écran de connexion revient.')), field('idle', {type: 'number', min: 1, max: 120, value: r.idle}, e => +e.value || 3)),
          el('label', {className: 'i'}, field('sound', {type: 'checkbox', checked: r.sound}, e => e.checked), 'Avec le son sur les PC libres'), el('div', {className: 'lab'}, el('label', {className: 'i'}, field('invite', {type: 'checkbox', checked: r.invite}, e => e.checked), 'Inviter sur les PC occupés'), tip('Une petite carte propose la bande-annonce en bas à droite, une seule fois par session. Elle n’apparaît jamais pendant une présentation en plein écran et n’interrompt pas le travail.')))),
      d.postes.length ? el('div', {className: 'card', style: 'margin-top:18px'}, el('h2', {textContent: 'PC par PC'}), el('div', {className: 'targets'}, d.postes.map(p => el('div', {className: p.problem ? 'ko' : p.activity === 'playing' ? 'ok' : ''}, p.name, el('small', {textContent: (p.place ? p.place + ' : ' : '') + (p.problem ?? (!p.online ? 'éteint' : p.playing ? '« ' + p.playing + ' »' : p.ready < p.wanted ? `copie, ${p.ready} sur ${p.wanted}` : p.activity === 'busy' ? 'utilisé' : 'libre'))}))))) : '');
  }
  await load(); draw(true); pulse(root, () => 5000, async () => { await load(); draw(); });
}
