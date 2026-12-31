import {el, db, byId, say, api, run, reload, box, sure, tip, pic, kindName} from './util.js';
import {stillScene} from './scene.js';
import {when, slotBox} from './plan.js';

// ---------- Utilisateurs ----------
export const ROLES = {viewer: 'Lecture seule', contributor: 'Contributeur', editor: 'Éditeur', admin: 'Administrateur'};
const WHAT = {viewer: 'Regarde l’accueil, la programmation et les écrans, sans rien changer.', contributor: 'Programme ses propres informations, et rien d’autre.', editor: 'Gère les fichiers, les listes, les compositions et la programmation.', admin: 'Fait tout, sur tous les écrans, et gère les utilisateurs.'};
const TALK = {none: 'Aucun', inform: '« Mon message » seulement', alert: '« Mon message » et alerte d’urgence'};
const names = ids => db.screens.filter(s => ids.includes(s.id)).map(s => s.login);

/** Choix unique, une carte par réponse. */
function cards(options, value, change) {
  const row = el('div', {className: 'choices rights'}), all = options.map(([v, title, text]) => el('button', {type: 'button', value: v, onclick: () => { value = v; mark(); change(v); }}, el('b', {textContent: title}), text ? el('small', {textContent: text}) : ''));
  const mark = () => all.forEach(b => b.ariaPressed = String(b.value === value)); mark(); row.append(...all); return row;
}

/** Une seule fenêtre pour ajouter quelqu'un ou régler ses droits. */
function userBox(u, done) {
  const v = {role: u?.role ?? 'contributor', all: !u?.screenIds, ids: u?.screenIds ?? [], asks: u?.needsApproval ?? false, messages: u?.messages ?? 'none'};
  const login = el('input', {required: true, maxLength: 80, autocomplete: 'off'}), password = el('input', {type: 'password', minLength: 8, required: true, autocomplete: 'new-password'});
  const checks = db.screens.map(s => el('label', {className: 'i'}, el('input', {type: 'checkbox', checked: v.ids.includes(s.id), onchange: e => { v.ids = e.target.checked ? [...v.ids, s.id] : v.ids.filter(i => i !== s.id); }}), s.login));
  const some = el('div', {className: 'row somescreens'}, checks.length ? checks : 'Aucun écran pour l’instant.');
  const where = el('section', {}, el('h3', {textContent: 'Sur quels écrans ?'}), cards([['all', 'Tous les écrans', 'Y compris ceux que vous ajouterez plus tard.'], ['some', 'Seulement certains', 'Les autres ne lui sont même pas montrés.']], v.all ? 'all' : 'some', k => { v.all = k === 'all'; draw(); }), some);
  const how = el('section', {}, el('h3', {textContent: 'Ses contenus s’affichent…'}), cards([['no', 'Directement'], ['yes', 'Après votre accord', 'Ils attendent dans l’onglet Validation. Un administrateur accepte ou refuse.']], v.asks ? 'yes' : 'no', k => { v.asks = k === 'yes'; }));
  const talk = el('section', {}, el('h3', {className: 'lab'}, 'Messages sur les PC et les écrans', tip('Un message ou une alerte part sur les PC et les écrans des lieux choisis, même en dehors des écrans confiés à cette personne.')),
    db.pc.alertsOn ? cards([['none', 'Aucun'], ['inform', 'Informer', '« Mon message » seulement, sans urgence.'], ['alert', 'Alerter', '« Mon message » et le bouton rouge « Urgence ».']], v.messages, k => { v.messages = k; }) : el('p', {textContent: 'Cette fonction n’est pas activée. Vous pouvez l’activer dans l’onglet Postes.'}));
  const draw = () => { where.hidden = v.role === 'admin'; how.hidden = v.role === 'admin' || v.role === 'viewer'; some.hidden = v.all; };
  const f = el('form', {className: 'userform'}, u ? '' : el('div', {className: 'two'}, el('label', {}, 'Identifiant', login), el('label', {}, 'Mot de passe (8 caractères au moins)', password)),
    el('section', {}, el('h3', {textContent: 'Que peut faire cette personne ?'}), cards(Object.keys(ROLES).map(k => [k, ROLES[k], WHAT[k]]), v.role, k => { v.role = k; draw(); })), where, how, talk,
    el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => d.close()}), el('button', {className: 'b', textContent: u ? 'Enregistrer' : 'Ajouter'})));
  f.onsubmit = run(async () => {
    if (!where.hidden && !v.all && !v.ids.length) return say('Cochez au moins un écran, ou choisissez « Tous les écrans ».');
    await api(u ? 'PUT' : 'POST', '/api/admin/users' + (u ? '/' + u.id : ''), {...(u ? {} : {login: login.value, password: password.value}), role: v.role, allScreens: v.all, screenIds: v.all ? null : v.ids, needsApproval: v.asks, ...(db.pc.alertsOn ? {messages: v.messages} : {})});
    d.close(); await done(); say(u ? 'Droits enregistrés. Ils s’appliquent tout de suite.' : 'Utilisateur ajouté.');
  });
  draw(); const d = box(u ? 'Droits de ' + u.login : 'Ajouter un utilisateur', f); d.classList.add('wide');
}

export function usersPage(main, after, passwordBox) {
  const act = f => run(async () => { try { await f(); } finally { await after(); } });
  main.replaceChildren(el('div', {className: 'head'}, el('div', {}, el('h1', {textContent: 'Utilisateurs'}), el('p', {textContent: 'Pour chaque personne, choisissez ce qu’elle peut faire, sur quels écrans, et si ses contenus attendent votre accord.'})), el('button', {className: 'b', textContent: 'Ajouter un utilisateur', onclick: () => userBox(null, after)})),
    el('div', {style: 'overflow-x:auto'}, el('table', {className: 'users'}, el('tr', {}, ['Identifiant', 'Rôle', 'Écrans', 'Affichage', ...(db.pc.alertsOn ? ['Messages'] : []), ''].map(t => el('th', {textContent: t}))), db.users.map(u => el('tr', {}, el('td', {}, el('b', {textContent: u.login}), u.id === db.me.id ? ' (vous)' : ''), el('td', {textContent: ROLES[u.role]}),
      el('td', {textContent: !u.screenIds ? 'Tous' : names(u.screenIds).join(', ') || 'Aucun'}), el('td', {textContent: u.role === 'viewer' ? 'Ne change rien' : u.needsApproval ? 'Après validation' : 'Direct'}), db.pc.alertsOn && el('td', {textContent: TALK[u.messages]}),
      el('td', {}, el('div', {className: 'row'}, el('button', {className: 'l', textContent: 'Régler les droits', ariaLabel: 'Régler les droits de ' + u.login, onclick: () => userBox(u, after)}),
        u.id === db.me.id ? '' : el('button', {className: 'l', textContent: 'Nouveau mot de passe', onclick: () => passwordBox('Nouveau mot de passe pour ' + u.login, false, v => api('PUT', '/api/admin/users/' + u.id, {password: v.password}))}),
        u.id === db.me.id ? '' : sure('Supprimer', 'Confirmer', act(() => api('DELETE', '/api/admin/users/' + u.id))))))))));
}

// ---------- Validation ----------
const waitingFor = p => p.refusal === null;
/** Propositions à regarder par cette personne : celles des autres pour un administrateur, les siennes sinon. */
export const toReview = () => db.me?.role === 'admin' ? db.proposals.filter(waitingFor).length : db.proposals.length;
const files = p => [...new Set([...(p.scene?.zones ?? []).flatMap(z => z.mediaId ? [z.mediaId] : byId(db.playlists, z.playlistId)?.items.map(i => i.mediaId) ?? []), ...(p.playlist?.items ?? []).map(i => i.mediaId)])].map(id => byId(db.media, id)).filter(Boolean);
const what = p => p.kind === 'slot' ? (p.targetId ? 'Programmation modifiée' : 'Nouvelle programmation') : p.kind === 'layout' ? 'Composition à publier' : 'Liste modifiée';
const place = p => p.screenIds.length ? 'Sur ' + names(p.screenIds).join(', ') : 'Sur aucun écran pour l’instant';

/** Tout le contenu, en grand : chaque page et chaque vidéo. */
function look(p) {
  const one = m => m.status !== 'ready' ? pic(m) : m.kind === 'video' ? el('video', {src: '/media/' + m.files[0], controls: true}) : m.files.map(f => el('img', {src: '/media/' + f, alt: m.name, loading: 'lazy'}));
  const d = box(p.title, p.scene ? el('div', {className: 'thumb'}, stillScene(p.scene)) : '', el('div', {className: 'lookall'}, files(p).flatMap(m => [el('b', {textContent: `${m.name} (${kindName(m)})`}), ...[one(m)].flat()])), el('div', {className: 'foot'}, el('button', {className: 'b', textContent: 'Fermer', onclick: () => d.close()}))); d.classList.add('big');
}
export function proposalsPage(main, go) {
  const boss = db.me.role === 'admin', grid = el('div', {className: 'tiles', style: 'grid-template-columns:repeat(auto-fill,minmax(300px,1fr))'}); let shown = '';
  const again = async () => { await reload(); draw(); };
  const act = f => run(async () => { try { await f(); } finally { await again(); } });
  function refuse(p) {
    const note = el('textarea', {rows: 3, maxLength: 300, placeholder: 'La date n’est pas la bonne.'}), f = el('form', {className: 'props', style: 'margin-top:12px'}, el('label', {}, `Raison, montrée à ${p.author} (facultatif)`, note), el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Revenir', onclick: () => d.close()}), el('button', {className: 'b', textContent: 'Refuser'})));
    f.onsubmit = act(async () => { await api('POST', `/api/admin/proposals/${p.id}/refuse`, {note: note.value}); d.close(); say(`Refusé. ${p.author} le verra dans ses propositions.`); }); const d = box('Refuser « ' + p.title + ' »', f);
  }
  const resume = p => p.kind === 'slot' ? slotBox(p.slot, null, again) : go(p.kind === 'layout' ? 'layouts' : 'lists', p.targetId);
  function draw() {
    const list = db.proposals.filter(p => !boss || waitingFor(p)), now = JSON.stringify([list, list.map(files), db.screens.map(s => s.login)]); if (now === shown) return; shown = now;
    grid.replaceChildren(...list.map(p => { const all = files(p); return el('div', {className: 'tile proposal'}, el('button', {className: 'thumb', type: 'button', ariaLabel: 'Voir en grand ' + p.title, onclick: () => look(p)}, p.scene ? stillScene(p.scene) : all[0] ? pic(all[0]) : ''),
      el('div', {className: 'name'}, p.title, el('small', {textContent: what(p) + (boss ? ', par ' + p.author : '')}), p.slot ? el('small', {textContent: when(p.slot)}) : '', el('small', {textContent: place(p)}), el('small', {textContent: (all.length ? `${all.length} ${all.length > 1 ? 'fichiers' : 'fichier'}. ` : '') + 'Proposé le ' + new Date(p.at).toLocaleString('fr-FR', {dateStyle: 'short', timeStyle: 'short'})})),
      boss ? '' : el('span', {className: 'tag ' + (waitingFor(p) ? '' : 'warn'), textContent: waitingFor(p) ? 'En attente de validation' : 'Refusé' + (p.refusal ? ' : ' + p.refusal : '')}),
      el('div', {className: 'row'}, el('button', {className: 'l', textContent: 'Voir en grand', onclick: () => look(p)}), ...(boss ? [el('button', {className: 'b', textContent: 'Accepter', onclick: act(async () => { await api('POST', `/api/admin/proposals/${p.id}/accept`, {mark: p.mark}); say('Accepté. ' + (p.kind === 'slot' ? 'L’information s’affichera à l’heure prévue.' : 'L’affichage change dans quelques secondes.')); })}), el('button', {className: 'l', textContent: 'Refuser', onclick: () => refuse(p)})]
        : [el('button', {className: 'l', textContent: 'Modifier', onclick: run(() => resume(p))}), sure('Retirer', 'Confirmer', act(() => api('DELETE', '/api/admin/proposals/' + p.id)))]))); }));
    if (!list.length) grid.append(el('div', {className: 'emptybox', style: 'grid-column:1/-1', textContent: boss ? 'Rien à valider. Les contenus proposés apparaîtront ici.' : 'Aucune proposition en cours. Ce que vous programmez ou publiez arrivera ici, le temps qu’un administrateur l’accepte.'}));
  }
  main.replaceChildren(el('h1', {textContent: boss ? 'Validation' : 'Mes propositions'}), el('p', {textContent: boss ? 'Ces contenus ont été préparés par des personnes dont les envois attendent votre accord. Rien n’est affiché avant.' : 'Vos contenus s’affichent après l’accord d’un administrateur. Vous pouvez encore les modifier ou les retirer.'}), grid);
  draw(); return draw;
}
