import {plainOrigin, $, el, db, byId, say, api, run, reload, kindName, pic, box, sure, tip, busy, whenLoggedOut, kinds} from './util.js';
import {filesPage} from './files.js';
import {finder} from './finder.js';
import {stillScene} from './scene.js';
import {planPage} from './plan.js';
import {openEditor} from './editor.js';
import {helpPage, helpFor} from './help.js';
import {postesPage, alertPage, trailersPage, emergency} from './pc.js';
import {settingsPage} from './settings.js';
import {usersPage, proposalsPage, toReview, ROLES} from './droits.js';

const main = $('#main');
const TITLES = {home: 'Accueil', files: 'Fichiers', lists: 'Listes de lecture', layouts: 'Compositions', plan: 'Programmation', screens: 'Écrans', users: 'Utilisateurs', proposals: 'Validation', postes: 'Postes', settings: 'Paramètres', trailers: 'Trailers', alert: 'Messages sur les PC et les écrans', help: 'Aide'};
let tab = 'home', poll = 0, seen = '', openList = null, leave = null;

async function start() {
  clearTimeout(poll); leave = null;
  const me = await api('GET', '/api/me');
  $('#app').hidden = !me.connected; $('#login').hidden = me.connected;
  $('#loginVer').textContent = 'SignTower ' + me.version;
  if (me.connected) { await reload(); return enter(); }
  const blocked = me.setup && !me.local;
  $('#loginText').textContent = blocked ? 'Première utilisation : ouvrez cette page sur le PC serveur, à l’adresse http://localhost:8085, pour créer le compte administrateur.'
    : me.setup && me.docker ? 'Première utilisation : créez le compte administrateur. Le code d’installation est dans le journal du conteneur (« Logs » dans Unraid).'
    : me.setup ? 'Première utilisation : créez le compte administrateur (mot de passe de 8 caractères au moins).' : 'Entrez votre identifiant et votre mot de passe.';
  $('#lg').disabled = $('#pw').disabled = $('#loginBtn').disabled = blocked;
  $('#codeRow').hidden = !(me.setup && me.docker); $('#cd').required = !$('#codeRow').hidden;
  $('#loginBtn').textContent = me.setup ? 'Créer le compte' : 'Se connecter';
  $('#login form').onsubmit = run(async () => { await api('POST', me.setup ? '/api/setup' : '/api/login', {login: $('#lg').value, password: $('#pw').value, ...(me.setup ? {code: $('#cd').value} : {})}); $('#pw').value = ''; await start(); });
}
whenLoggedOut(run(start));

/** Bandeau visible partout tant qu'un écran ne répond plus. */
async function alerts() {
  if ($('#app').hidden || !db.me || db.me.role === 'contributor') { $('#alerts').hidden = true; return; }
  const lost = await api('GET', '/api/admin/alerts').catch(() => null); if (!lost) return;
  const since = a => { const d = new Date(a.since), o = {hour: '2-digit', minute: '2-digit'}; return new Date().toDateString() === d.toDateString() ? d.toLocaleTimeString('fr-FR', o) : 'le ' + d.toLocaleDateString('fr-FR') + ' à ' + d.toLocaleTimeString('fr-FR', o); };
  const bar = $('#alerts'); bar.hidden = !lost.length;
  if (lost.length) bar.replaceChildren(el('b', {textContent: lost.length > 1 ? `${lost.length} écrans ne répondent plus : ` : 'Un écran ne répond plus : '}), lost.map(a => `${a.login} (depuis ${since(a)})`).join(', ') + '. ', el('button', {className: 'link', textContent: 'Voir les écrans', onclick: () => $('[data-tab=screens]').click()}));
  document.title = (lost.length ? `(${lost.length}) ` : '') + 'SignTower';
}
setInterval(alerts, 15000);
function enter() {
  alerts(); $('#who').textContent = db.me.login; $('#role').textContent = 'Rôle : ' + ROLES[db.me.role]; $('#ver').replaceChildren('SignTower ' + db.version, ...(db.docker ? [' · ', el('a', {href: 'https://github.com/bbtoff/signtower', target: '_blank', rel: 'noopener', style: 'color:inherit', textContent: 'Code source'})] : []));
  const role = db.me.role, limited = role === 'contributor'; // un contributeur ne voit que la programmation
  $('[data-tab=users]').hidden = $('[data-for=admin]').hidden = role !== 'admin'; $('[data-for=edit]').hidden = role !== 'admin' && role !== 'editor';
  for (const n of ['files', 'lists', 'layouts']) $(`[data-tab=${n}]`).hidden = limited || role === 'viewer';
  $('[data-tab=home]').hidden = $('[data-tab=screens]').hidden = limited;
  optional(); if (location.hash === '#urgence' && db.pc.mayAlert) { show('alert'); return db.pc.running && !db.pc.running.info ? undefined : sos(); }
  return show(limited ? 'plan' : db.me.role === 'admin' && location.hash === '#parametres' ? 'settings' : 'home');
}

/** Onglets qui n'existent que si un administrateur a activé la fonction. */
function optional() {
  $('[data-tab=postes]').hidden = $('[data-tab=settings]').hidden = db.me.role !== 'admin'; $('[data-tab=trailers]').hidden = !db.pc.trailersOn || !(db.me.role === 'admin' || db.me.role === 'editor' && db.me.everywhere && !db.me.asks);
  const n = toReview(), tabP = $('[data-tab=proposals]'); tabP.hidden = !n && !db.me.asks && !db.users.some(u => u.needsApproval); tabP.replaceChildren(el('i', {textContent: '✅'}), db.me.role === 'admin' ? 'Validation' : 'Mes propositions', n ? el('b', {className: 'count', textContent: n}) : '');
  $('[data-tab=alert]').hidden = !db.pc.alertsOn || !db.pc.mayInform && db.me.role !== 'admin'; $('[data-tab=alert]').classList.toggle('hot', !!db.pc.running);
  const live = db.pc.running && !db.pc.running.info; $('#sos').hidden = !db.pc.mayAlert; $('#sos').textContent = live ? '🚨 Alerte en cours' : '🚨 Urgence'; $('#sos').classList.toggle('hot', !!live);
}
/** Deux gestes depuis n'importe quelle page : ce bouton, puis le message maintenu. */
const sos = () => emergency(() => run(async () => { await reload(); await show('alert'); })(), () => run(() => show('alert'))());
addEventListener('etat', () => optional());
$('#sos').onclick = () => { if (db.pc.running && !db.pc.running.info) return run(() => show('alert'))(); sos(); reload().catch(() => {}); };

async function show(name, at) {
  optional();
  await leave?.(); leave = null; clearTimeout(poll); seen = '';
  tab = name; main.className = ''; $('#top').replaceChildren(name === 'proposals' && db.me.role !== 'admin' ? 'Mes propositions' : TITLES[name], name === 'help' ? '' : el('button', {className: 'l tohelp', textContent: '❓ Aide de cette page', onclick: run(() => show('help', helpFor[name]))})); scrollTo(0, 0);
  document.querySelectorAll('[data-tab]').forEach(b => b.setAttribute('aria-selected', b.dataset.tab === name));
  ({home, files, lists, layouts, plan, screens, users: () => usersPage(main, async () => { await reload(); if (!db.me) return; if (db.me.role === 'admin') users2(); else enter(); }, passwordBox), proposals: validation, settings: () => run(() => settingsPage(main))(), postes: () => run(() => postesPage(main, show))(), trailers: () => run(() => trailersPage(main))(), alert: () => run(() => alertPage(main, show))(), help: () => helpPage(main, at)})[name]();
}
const refresh = async () => { await reload(); await show(tab); };
let clicks = 0; // le dernier onglet demandé l'emporte, même si une réponse plus ancienne arrive après
document.querySelectorAll('[data-tab]').forEach(b => b.onclick = run(async () => { const n = ++clicks; openList = null; await leave?.(); leave = null; await reload(); if (n === clicks) await show(b.dataset.tab); }));
$('#logout').onclick = run(async () => { await leave?.(); await api('POST', '/api/logout'); await start(); });

/** Actualise la page tant que des conversions sont en cours. */
function follow(name, draw) {
  poll = setTimeout(run(async () => {
    if (tab !== name || leave) return;
    if (busy()) { await reload(); if (tab === name && !leave) draw(); }
    follow(name, draw);
  }), 2000);
}

// ---------- Accueil ----------
function home() {
  const sentence = p => `${p.from.slice(0, 5)} à ${p.to.slice(0, 5)}`;
  function draw() {
    const today = db.now.slice(0, 10), day = new Date(today + 'T12:00'), wd = day.getDay() || 7;
    const lost = db.screens.filter(s => !s.online && s.lastSeen), on = db.screens.filter(s => s.online);
    const slots = db.slots.filter(p => p.repeat ? today >= p.date && (!p.until || today <= p.until) && p.days.includes(wd) : p.date === today).sort((a, b) => a.from < b.from ? -1 : 1);
    const turning = db.media.filter(m => m.status === 'waiting' || m.status === 'converting').length, failed = db.media.filter(m => m.status === 'failed').length;
    const stat = (label, value, note, color, to) => { const b = el('button', {className: 'stat', onclick: () => $(`[data-tab=${to}]`).click()}, label, el('b', {textContent: value}), el('small', {textContent: note})); b.style.setProperty('--c', color); return b; };
    main.replaceChildren(el('p', {className: 'hello', textContent: 'Bonjour ' + db.me.login}), el('p', {textContent: day.toLocaleDateString('fr-FR', {weekday: 'long', day: 'numeric', month: 'long', year: 'numeric'}), style: 'margin:0'}),
      db.certificate ? el('div', {className: 'notice', textContent: `Le certificat de la connexion chiffrée expire le ${new Date(db.certificate).toLocaleDateString('fr-FR', {dateStyle: 'long'})}. Renouvelez-le dans Paramètres : sinon les navigateurs afficheront un avertissement.`}) : '',
      el('div', {className: 'stats'}, stat('Écrans en ligne', `${on.length} / ${db.screens.length}`, lost.length ? lost.length + ' hors ligne' : !db.screens.length ? 'aucun écran ajouté' : on.length === db.screens.length ? 'tous répondent' : 'à connecter', lost.length ? '#c81e1e' : on.length ? '#15803d' : '#64748b', 'screens'),
        stat('Programmé aujourd’hui', slots.length, slots.length > 1 ? 'informations' : 'information', '#0b6b75', 'plan'), ...(db.me.role === 'viewer' ? [] : [stat('Compositions', db.layouts.length, db.layouts.filter(l => l.changed).length + ' à publier', '#b45309', 'layouts'),
        stat('Fichiers', db.media.length, turning ? turning + ' en conversion' : failed ? failed + ' à vérifier' : 'tous disponibles', failed ? '#c81e1e' : '#1d6fa5', 'files')]),
        ...(db.me.role === 'admin' && toReview() ? [stat('À valider', toReview(), 'avant affichage', '#b45309', 'proposals')] : [])),
      el('div', {className: 'two2'}, el('div', {className: 'card'}, el('h2', {textContent: 'En ce moment sur vos écrans'}), db.screens.length ? el('div', {className: 'rows'}, db.screens.map(s => {
        const p = byId(db.slots, s.slotId), l = byId(db.layouts, s.layoutId), scene = p ? p.scene ?? byId(db.layouts, p.layoutId)?.draft : l?.draft;
        return el('div', {}, el('div', {className: 'thumb'}, scene ? stillScene(scene) : ''), el('div', {className: 'name'}, s.login, el('small', {textContent: p ? `${p.title}, de ${sentence(p)}` : l ? l.name : 'Rien à afficher'})), el('span', {className: s.online ? 'ok' : s.lastSeen ? 'ko' : 'pill off', textContent: s.online ? 'En ligne' : s.lastSeen ? 'Hors ligne' : 'Jamais connecté'}));
      })) : el('p', {style: 'margin:12px 0 0', textContent: 'Ajoutez votre premier écran dans l’onglet Écrans.'})),
      el('div', {className: 'card'}, el('h2', {textContent: 'Programmé aujourd’hui'}), slots.length ? el('div', {className: 'rows'}, slots.map(p => el('div', {}, el('span', {className: 'tag', textContent: sentence(p)}), el('div', {className: 'name'}, p.title, el('small', {textContent: db.screens.filter(s => p.screenIds.includes(s.id)).map(s => s.login).join(', ')}))))) : el('p', {style: 'margin:12px 0', textContent: 'Rien pour aujourd’hui. La présentation permanente tourne toute la journée.'}),
        db.me.role === 'viewer' ? '' : el('button', {className: 'b', style: 'margin-top:12px', textContent: 'Programmer une information', onclick: run(async () => { await show('plan'); $('.head .b').click(); })}))));
  }
  draw();
  const again = async () => { await run(async () => { await reload(); if (tab === 'home') draw(); })(); if (tab === 'home' && !$('#app').hidden) poll = setTimeout(again, 10000); };
  poll = setTimeout(again, 10000);
}

// ---------- Fichiers ----------
function files() { follow('files', filesPage(main, id => { openList = id; run(() => show('lists'))(); })); }

// ---------- Programmation ----------
function plan() {
  const draw = planPage(main); let last = '';
  const again = run(async () => {
    if (tab !== 'plan') return;
    await reload(); const now = db.now + JSON.stringify([db.slots, db.screens.map(s => s.slotId), busy()]);
    if (tab === 'plan' && now !== last && !document.querySelector('dialog[open]') && !main.querySelector('[data-sure]')) { last = now; draw(); }
  });
  const loop = async () => { await again(); if (tab === 'plan' && !$('#app').hidden) poll = setTimeout(loop, 5000); };
  poll = setTimeout(loop, 5000);
}

// ---------- Listes de lecture ----------
function lists() {
  if (openList) return listEditor(byId(db.playlists, openList));
  const create = run(async () => { const p = await api('POST', '/api/admin/playlists', {name: 'Liste ' + (db.playlists.length + 1)}); openList = p.id; await refresh(); });
  main.replaceChildren(el('div', {className: 'head'}, el('div', {}, el('h1', {textContent: 'Listes de lecture'}), el('p', {textContent: 'Plusieurs fichiers qui s’enchaînent dans une même zone. Vous pouvez aussi en ajouter depuis l’onglet Fichiers, en les glissant sur le nom de la liste.'})), el('button', {className: 'b', textContent: 'Nouvelle liste', onclick: create})),
    db.playlists.length ? el('div', {className: 'tiles'}, db.playlists.map(p => el('div', {className: 'tile'}, pic(byId(db.media, p.items[0]?.mediaId)), el('div', {className: 'name'}, p.name, el('small', {textContent: p.items.length + (p.items.length > 1 ? ' fichiers' : ' fichier')})), proposed(p) ? el('span', {className: 'tag warn', textContent: proposed(p).refusal === null ? 'Modification en attente de validation' : 'Modification refusée'}) : '',
      el('div', {className: 'row'}, el('button', {className: 'b', textContent: 'Modifier', onclick: () => { openList = p.id; lists(); }}), el('button', {className: 'l', textContent: 'Dupliquer', onclick: run(async () => { await api('POST', `/api/admin/playlists/${p.id}/copy`); await refresh(); say('Liste dupliquée.'); })}),
        sure('Supprimer', 'Confirmer', async () => { await api('DELETE', '/api/admin/playlists/' + p.id); await refresh(); }))))) : el('div', {className: 'emptybox', textContent: 'Aucune liste. Créez la première avec le bouton ci-dessus.'}));
}

/** Ma version de cette liste, encore en attente ou refusée. */
const proposed = p => db.proposals.find(x => x.kind === 'playlist' && x.targetId === p.id && x.authorId === db.me.id);
function listEditor(p) {
  if (!p) { openList = null; return lists(); }
  let from = null; // {media} depuis la gauche, {item} depuis la liste
  const status = el('span', {className: 'tag', textContent: proposed(p) ? 'En attente de validation' : 'Enregistrement automatique'});
  const save = async () => {
    try { const r = await api('PUT', '/api/admin/playlists/' + p.id, p); if (r?.waiting) { status.textContent = 'En attente de validation'; status.classList.add('warn'); await reload(); } }
    catch (x) { await reload(); listEditor(byId(db.playlists, p.id)); throw x; } // on remontre ce qui est vraiment enregistré
  };
  const change = run(async () => { draw(); await save(); });
  const name = el('input', {value: p.name, ariaLabel: 'Nom de la liste', maxLength: 80, onchange: run(async () => { p.name = name.value || p.name; await save(); })});
  const list = el('ul', {className: 'list'}), total = el('p');
  const drop = to => {
    if (from?.media) p.items.splice(to, 0, {mediaId: from.media.id, seconds: 10, pages: ''});
    else if (from) { const i = p.items.indexOf(from.item); p.items.splice(i, 1); p.items.splice(to, 0, from.item); }
    from = null; change();
  };
  const area = el('div', {ondragover: e => { if (from) e.preventDefault(); }, ondrop: e => { e.preventDefault(); if (from) drop(from.media ? p.items.length : p.items.length - 1); }}, list, total);
  function draw() {
    list.replaceChildren(...p.items.map((it, i) => {
      const m = byId(db.media, it.mediaId); if (!m) return '';
      const li = el('li', {draggable: true}, el('div', {style: 'width:112px;flex:none'}, pic(m)), el('div', {className: 'name'}, m.name, el('small', {textContent: m.kind === 'video' ? 'Vidéo, lue en entier' : kindName(m)})));
      if (m.kind === 'pdf') li.append(el('label', {className: 'i'}, 'Pages', el('input', {value: it.pages, placeholder: 'toutes', style: 'width:96px', title: 'Par exemple 1-3, 5', onchange: e => { it.pages = e.target.value; change(); }})));
      if (m.kind !== 'video') li.append(el('label', {className: 'i'}, el('input', {type: 'number', min: 1, max: 3600, value: it.seconds, onchange: e => { it.seconds = Math.min(3600, Math.max(1, Math.round(+e.target.value) || 10)); change(); }}), m.kind === 'pdf' ? 's par page' : 's'));
      const step = d => { p.items.splice(i, 1); p.items.splice(i + d, 0, it); change(); };
      li.append(el('div', {className: 'arrows'}, el('button', {className: 'l', textContent: '↑', ariaLabel: 'Monter', disabled: !i, onclick: () => step(-1)}), el('button', {className: 'l', textContent: '↓', ariaLabel: 'Descendre', disabled: i === p.items.length - 1, onclick: () => step(1)})),
        el('button', {className: 'l', textContent: 'Retirer', onclick: () => { p.items.splice(i, 1); change(); }}));
      li.ondragstart = e => { from = {item: it}; e.dataTransfer.setData('text/plain', m.name); li.classList.add('drag'); };
      li.ondragend = () => { from = null; li.classList.remove('drag'); };
      li.ondragover = e => { if (from) e.preventDefault(); };
      li.ondrop = e => { if (!from) return; e.preventDefault(); e.stopPropagation(); drop(i); };
      return li;
    }));
    if (!p.items.length) list.append(el('div', {className: 'emptybox', textContent: 'Glissez des fichiers ici, ou cliquez dessus.'}));
  }
  draw();
  main.replaceChildren(el('button', {className: 'link', textContent: 'Retour aux listes', onclick: run(async () => { openList = null; await refresh(); })}),
    el('div', {className: 'head', style: 'margin-top:12px'}, el('div', {}, name), status),
    el('div', {className: 'cols'}, el('div', {className: 'pal'}, finder(m => {
      const b = el('button', {className: 'it', draggable: true, onclick: () => { p.items.push({mediaId: m.id, seconds: 10, pages: ''}); change(); }}, pic(m), el('span', {}, m.name, el('small', {textContent: kindName(m)})));
      b.ondragstart = e => { from = {media: m}; e.dataTransfer.setData('text/plain', m.name); }; b.ondragend = () => from = null;
      return b;
    }).node), area),
    el('p', {style: 'margin-top:16px', textContent: db.me.asks ? 'Si cette liste est déjà affichée, vos changements attendent l’accord d’un administrateur. Les écrans gardent la version précédente.' : 'Une liste modifiée est mise à jour tout de suite sur les écrans qui la diffusent.'}));
}

// ---------- Compositions ----------
function layouts() {
  const open = id => { clearTimeout(poll); leave = openEditor(main, byId(db.layouts, id), run(async () => { await leave?.(); leave = null; await refresh(); })); };
  const create = run(async () => { const l = await api('POST', '/api/admin/layouts', {name: 'Composition ' + (db.layouts.length + 1)}); await reload(); open(l.id); });
  main.replaceChildren(el('div', {className: 'head'}, el('div', {}, el('h1', {textContent: 'Compositions'}), el('p', {textContent: 'Ce que vos écrans affichent. Cliquez sur une composition pour la modifier.'})), el('button', {className: 'b', textContent: 'Nouvelle composition', onclick: create})),
    db.layouts.length ? el('div', {className: 'tiles', style: 'grid-template-columns:repeat(auto-fill,minmax(280px,1fr))'}, db.layouts.map(l => {
      const on = db.screens.filter(s => s.layoutId === l.id).map(s => s.login);
      return el('div', {className: 'tile'}, el('button', {className: 'tile', style: 'border:0;padding:0', ariaLabel: 'Modifier ' + l.name, onclick: () => open(l.id)}, el('div', {className: 'thumb'}, stillScene(l.draft)), el('span', {className: 'name', textContent: l.name})),
        el('span', {className: 'tag ' + (on.length ? 'ok' : ''), textContent: on.length ? 'Présentation permanente de ' + on.join(', ') : 'Sur aucun écran en permanence'}),
        l.elsewhere && el('span', {className: 'tag warn', textContent: 'Affichée aussi sur des écrans que vous ne gérez pas'}), db.proposals.some(p => p.targetId === l.id && p.authorId === db.me.id && p.refusal === null) && el('span', {className: 'tag', textContent: 'En attente de validation'}),
        l.changed && el('div', {className: 'lab'}, el('span', {className: 'tag warn', textContent: l.published ? 'Modifications non publiées' : 'Brouillon'}), tip(l.published ? 'Les écrans affichent encore la version précédente. Ouvrez la composition et cliquez sur Publier.' : 'Aucun écran ne peut encore l’afficher. Ouvrez la composition et cliquez sur Publier.')),
        el('div', {className: 'row'}, el('button', {className: 'b', textContent: 'Modifier', onclick: () => open(l.id)}), el('button', {className: 'l', textContent: 'Dupliquer', onclick: run(async () => { await api('POST', `/api/admin/layouts/${l.id}/copy`); await refresh(); say('Composition dupliquée.'); })}), sure('Supprimer', 'Confirmer', async () => { await api('DELETE', '/api/admin/layouts/' + l.id); await refresh(); })));
    })) : el('div', {className: 'emptybox', textContent: 'Aucune composition. Créez la première avec le bouton ci-dessus.'}));
}

// ---------- Écrans ----------
function screens() {
  const grid = el('div', {className: 'grid'}), news = el('div', {className: 'card updates', hidden: true});
  const form = el('form', {className: 'new'}, el('label', {}, 'Identifiant', el('input', {name: 'login', maxLength: 60, required: true, autocomplete: 'off'})),
    el('label', {}, 'Mot de passe', el('input', {name: 'password', type: 'password', minLength: 8, required: true, autocomplete: 'new-password'})), el('button', {className: 'l', textContent: 'Créer l’identifiant'}));
  form.onsubmit = run(async () => { await api('POST', '/api/admin/screens', {login: form.elements.login.value, password: form.elements.password.value}); form.reset(); await update(); say('Écran ajouté. Entrez maintenant cet identifiant sur l’écran.'); });
  // Le plus simple : recopier ce que l'écran affiche.
  const address = el('input', {name: 'address', required: true, maxLength: 21, placeholder: '192.168.1.42', autocomplete: 'off', inputMode: 'decimal'}), pin = el('input', {name: 'pin', required: true, maxLength: 9, placeholder: '482 913', autocomplete: 'off', inputMode: 'numeric'}), named = el('input', {name: 'name', required: true, maxLength: 60, placeholder: 'Hall', autocomplete: 'off'});
  const which = el('select', {name: 'which', onchange: () => { named.disabled = !!which.value; named.parentNode.hidden = !!which.value; }}), joinB = el('button', {className: 'b', textContent: 'Ajouter cet écran'}), whichL = el('label', {}, 'C’est', which);
  const join = el('form', {className: 'new join'}, el('label', {}, 'Adresse affichée', address), el('label', {}, 'Code PIN', pin), whichL, el('label', {}, 'Nom de l’écran', named), joinB);
  join.onsubmit = run(async () => {
    joinB.disabled = true; joinB.textContent = 'Appel de l’écran…';
    try { const screenId = which.value || null; await api('POST', '/api/admin/screens/join', {address: address.value, pin: pin.value, login: named.value, screenId}); join.reset(); which.onchange(); document.activeElement?.blur(); await update(); say(screenId ? 'C’est fait. Cet écran reprend sa programmation.' : 'Écran ajouté. Il s’allume dans quelques secondes.'); }
    finally { joinB.disabled = false; joinB.textContent = 'Ajouter cet écran'; }
  });
  const owner = db.me.role === 'admin', viewer = db.me.role === 'viewer';
  main.replaceChildren(el('h1', {textContent: 'Écrans'}), el('p', {textContent: 'La vignette est la dernière capture envoyée par chaque écran.'}), owner && (db.pc.alertsOn || db.pc.trailersOn) ? kinds('screens', show) : '', news, grid,
    !owner ? '' : el('div', {className: 'card'}, el('h2', {textContent: 'Ajouter un écran'}), el('p', {}, 'Au premier lancement, l’écran affiche son adresse et un code PIN. Recopiez-les ici, il n’y a rien à taper sur l’écran.'), join,
      db.clientSetup && el('p', {style: 'margin:18px 0 0'}, 'Rien ne s’affiche encore ? Sur le PC relié à l’écran, ouvrez ', el('b', {textContent: plainOrigin() + '/client'}), ' dans un navigateur et installez le programme. ', el('a', {href: '/client', textContent: 'Le télécharger ici'}), '.'),
      db.tvSetup && el('p', {style: 'margin:8px 0 0'}, 'Sur une TV Android, sans PC, ouvrez ', el('b', {textContent: plainOrigin() + '/tv'}), ' avec l’application gratuite « Downloader », puis installez SignTower. ', el('a', {href: '/tv', textContent: 'Télécharger l’APK ici'}), tip('Vous pouvez aussi copier l’APK sur une clé USB et l’ouvrir avec un gestionnaire de fichiers sur la TV. L’onglet Aide donne les réglages de la TV.')),
      el('details', {style: 'margin-top:14px'}, el('summary', {textContent: 'Le serveur n’arrive pas à joindre l’écran ? Utiliser un identifiant'}), el('p', {}, 'Créez un identifiant ici, puis entrez-le sur l’écran avec l’adresse du serveur.', tip('Utile si l’écran est sur un autre réseau ou derrière un pare-feu. Un identifiant ne sert que sur un seul écran : le dernier connecté prend la place du précédent.')), form)));
  const time = t => new Date(t).toLocaleString('fr-FR', {dateStyle: 'short', timeStyle: 'short'}), old = s => s.version && s.version !== db.version;
  const upgrade = ids => run(async () => { await api('POST', '/api/admin/screens/update', {screenIds: ids}); await update(); say('Mise à jour demandée. L’écran s’interrompt une minute environ.'); });
  /** Version du client, et bouton de mise à jour quand elle est plus ancienne que le serveur. */
  const version = s => !s.version ? '' : !old(s) ? el('small', {textContent: 'Client ' + s.version + ', à jour'})
    : !s.update && !s.online && !s.updateRequested ? el('small', {textContent: `Client ${s.version}, version ${db.version} disponible`})
    : !s.update && !s.updateRequested ? el('small', {className: 'lab'}, `Client ${s.version} : à mettre à jour une fois sur place`, tip(`Ce client est trop ancien pour se mettre à jour seul, ou son service est arrêté. Sur ce PC, ouvrez ${location.host.replace('localhost', 'l’adresse du serveur')}/client et installez le fichier. Les fois suivantes se feront d’ici.`))
      : el('div', {className: 'lab'}, el('small', {textContent: s.updateRequested ? `Client ${s.version} : mise à jour ${s.update.startsWith('en cours') ? s.update : s.online ? 'demandée' : 'faite dès que le PC sera allumé'}` : `Client ${s.version}, version ${db.version} disponible`}), owner && !s.updateRequested ? el('button', {className: 'l', textContent: 'Mettre à jour', onclick: upgrade([s.id])}) : '', s.update.startsWith('erreur') ? el('small', {className: 'bad', textContent: s.update}) : '');
  /** Lieu de l'écran : il décide quelles alertes s'y affichent. */
  function placePick(s) {
    const set = async id => { await api('PUT', `/api/admin/screens/${s.id}/place`, {placeId: id || null}); await update(); say('Lieu enregistré.'); };
    const p = el('select', {onchange: run(async () => { document.activeElement?.blur(); if (p.value !== '+') return set(p.value); p.value = s.placeId || '';
      const name = el('input', {maxLength: 80, required: true, placeholder: 'Bâtiment A'}), f = el('form', {className: 'props', style: 'margin-top:12px'}, el('label', {}, 'Nom du lieu', name), el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => b.close()}), el('button', {className: 'b', textContent: 'Créer'})));
      f.onsubmit = run(async () => { await api('POST', '/api/admin/pc/places', {name: name.value, rule: '', screenIds: [s.id]}); b.close(); await update(); say('Lieu créé.'); }); const b = box('Nouveau lieu', f); })},
      el('option', {value: '', textContent: 'Aucun lieu'}), db.pc.places.map(x => el('option', {value: x.id, textContent: x.name})), el('option', {value: '+', textContent: 'Nouveau lieu…'}));
    p.value = s.placeId || ''; return el('label', {}, el('span', {className: 'lab'}, 'Lieu', tip('Le lieu est un groupe d’écrans et de PC, par exemple un bâtiment. Une alerte envoyée à ce lieu s’affiche sur cet écran. Sans lieu, l’écran ne reçoit que les alertes envoyées à tout l’établissement.')), p);
  }
  async function update() { await reload(); draw(); }
  function draw() {
    const now = JSON.stringify([db.pc.places, db.screens, db.slots.length, db.layouts.map(l => [l.id, l.name, l.published])]);
    if (now === seen || (grid.contains(document.activeElement) && /INPUT|SELECT/.test(document.activeElement.tagName))) return;
    seen = now;
    { const v = which.value; which.replaceChildren(el('option', {value: '', textContent: 'Un nouvel écran'}), ...db.screens.map(s => el('option', {value: s.id, textContent: 'Le remplaçant de ' + s.login}))); which.value = db.screens.some(s => s.id === v) ? v : ''; which.onchange(); whichL.hidden = !db.screens.length; }
    const ready = db.screens.filter(s => old(s) && s.update && !s.updateRequested), count = db.screens.filter(old).length;
    news.hidden = !count || !owner; news.replaceChildren(el('p', {textContent: `${count} ${count > 1 ? 'écrans ont' : 'écran a'} un client plus ancien que le serveur (${db.version}).`}), ready.length ? el('button', {className: 'b', textContent: ready.length > 1 ? `Mettre à jour les ${ready.length} écrans` : 'Mettre à jour cet écran', onclick: upgrade(ready.map(s => s.id))}) : '');
    grid.replaceChildren(...db.screens.map(s => {
      const put = run(async () => { document.activeElement?.blur(); await api('PUT', '/api/admin/screens/' + s.id, {intervalMinutes: Math.round(+n.value) || 5, layoutId: pick.value || null}); await update(); });
      const n = el('input', {type: 'number', min: 1, max: 1440, value: s.intervalMinutes, onchange: put, disabled: viewer});
      const pick = el('select', {onchange: put, disabled: viewer || db.me.asks}, el('option', {value: '', textContent: 'Rien'}), db.layouts.filter(l => l.published).map(l => el('option', {value: l.id, textContent: l.name})));
      pick.value = s.layoutId || '';
      return el('div', {className: 'card screen'},
        s.lastCapture ? el('img', {className: 'shot', alt: 'Dernière capture de ' + s.login, src: `/api/admin/screens/${s.id}/capture.jpg?t=${encodeURIComponent(s.lastCapture)}`}) : el('div', {className: 'shot', textContent: 'Aucune capture reçue'}),
        el('div', {}, el('h2', {textContent: s.login}), el('span', {className: s.online ? 'ok' : s.lastSeen ? 'ko' : 'pill off', textContent: s.online ? 'En ligne' : s.lastSeen ? 'Hors ligne depuis le ' + time(s.lastSeen) : 'Jamais connecté'}), version(s), el('div', {textContent: s.lastCapture ? 'Capture du ' + time(s.lastCapture) : ''})),
        s.slotId && el('div', {className: 'tag ok', textContent: 'En ce moment : ' + (byId(db.slots, s.slotId)?.title ?? '')}),
        el('label', {}, el('span', {className: 'lab'}, 'Présentation permanente', tip('Elle tourne toute la journée. Une information programmée prend sa place pendant son créneau, puis elle revient toute seule. Seules les compositions publiées sont proposées.' + (db.me.asks ? ' Pour la changer, ouvrez la composition et cliquez sur Proposer.' : ''))), pick), owner && db.pc.alertsOn ? placePick(s) : '', el('div', {className: 'lab'}, el('label', {className: 'i'}, 'Capture toutes les', n, 'min'), tip('Le PC envoie une image de ce qu’il affiche. Elle vous permet de vérifier l’écran à distance.')),
        viewer ? '' : el('div', {className: 'row'}, el('button', {className: 'b', textContent: s.captureRequested ? 'Capture demandée' : 'Capturer maintenant', disabled: s.captureRequested || !s.online, onclick: run(async () => { await api('POST', `/api/admin/screens/${s.id}/capture`); await update(); })}),
          owner ? sure('Supprimer', 'Confirmer', async () => { await api('DELETE', '/api/admin/screens/' + s.id); await update(); }) : ''));
    }));
  }
  const again = async () => { await run(update)(); if (tab === 'screens' && !$('#app').hidden) poll = setTimeout(again, 4000); };
  draw(); poll = setTimeout(again, 4000);
}

// ---------- Utilisateurs ----------
const users2 = () => show('users');
function validation() {
  const draw = proposalsPage(main, async (name, id) => { if (name === 'lists') openList = id; await show(name); });
  const again = async () => { await run(async () => { await reload(); if (tab === 'proposals') draw(); })(); if (tab === 'proposals' && !$('#app').hidden) poll = setTimeout(again, 8000); };
  poll = setTimeout(again, 8000);
}
function passwordBox(title, current, save) {
  const old = el('input', {type: 'password', required: true, autocomplete: 'current-password'}), next = el('input', {type: 'password', minLength: 8, required: true, autocomplete: 'new-password'});
  const f = el('form', {style: 'margin-top:12px'}, current && el('label', {}, 'Mot de passe actuel', old), el('label', {}, 'Nouveau mot de passe (8 caractères au moins)', next),
    el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => d.close()}), el('button', {className: 'b', textContent: 'Enregistrer'})));
  f.onsubmit = run(async () => { await save({current: old.value, password: next.value}); d.close(); say('Mot de passe changé.'); });
  const d = box(title, f);
}
$('#pass').onclick = () => passwordBox('Changer mon mot de passe', true, v => api('PUT', '/api/admin/me/password', v));
run(start)();
