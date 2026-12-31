import {db, el, api, run, say, sure, tip, box} from './util.js';

const PLACES = [['none', 'Ne pas lire de lieu'], ['ou', 'Le dossier (OU) du PC'], ['ou2', 'Le dossier au-dessus'], ['both', 'Les deux, par exemple « Bâtiment A, Salle 1 »'], ['location', 'Le champ « Emplacement »'], ['description', 'Le champ « Description »']];
const count = (n, one, many = one) => `${n} ${n > 1 ? many : one}`;

/** Réglage de la connexion à l'annuaire, dans Paramètres. `seal` chiffre le mot de passe avant l'envoi. */
export async function directoryCard(seal) {
  const card = el('div', {className: 'card'}); let c = await api('GET', '/api/admin/settings/ldap'), edit = false;
  const field = (name, input, help) => el('label', {}, el('span', {className: 'lab'}, name, help ? tip(help) : ''), input);
  function draw() {
    const head = [el('h2', {textContent: 'Active Directory (LDAP)'}), el('p', {textContent: 'Sert à importer la liste des PC dans l’onglet « Postes ». SignTower lit l’annuaire et n’y écrit jamais.'})];
    if (c.server && !edit) {
      card.replaceChildren(...head, el('p', {className: 'state ' + (c.lastFailed ? 'warn' : 'ok')}, el('b', {textContent: c.server}), ` avec ${c.user ? 'le compte ' + c.user : 'le compte de ce serveur'}. `, c.daily ? 'Import automatique chaque matin. ' : '', c.lastAt ? el('small', {textContent: `Dernier passage automatique le ${new Date(c.lastAt).toLocaleString('fr-FR', {dateStyle: 'short', timeStyle: 'short'})} : ${c.lastText}`}) : ''),
        el('div', {className: 'row'}, el('button', {className: 'l', textContent: 'Tester la connexion', onclick: e => test(e.target)}), el('button', {className: 'l', textContent: 'Modifier', onclick: () => { edit = true; draw(); }}),
          sure('Supprimer', 'Confirmer la suppression', async () => { c = await api('DELETE', '/api/admin/settings/ldap'); draw(); })), el('p', {className: 'result', hidden: true}));
      return;
    }
    const server = el('input', {value: c.server || c.domain, placeholder: 'ad.exemple.local', required: true, spellcheck: false}), base = el('input', {value: c.base, placeholder: 'OU=Salles,DC=exemple,DC=local', spellcheck: false}), filter = el('input', {value: c.filter, placeholder: c.usual, spellcheck: false});
    const user = el('input', {value: c.user, placeholder: 'signtower@exemple.local', autocomplete: 'off', spellcheck: false}), pass = el('input', {type: 'password', autocomplete: 'new-password', placeholder: c.hasPassword ? 'Inchangé' : ''});
    const mode = el('select', {}, db.docker ? '' : el('option', {value: 'windows', textContent: 'Chiffrée par Windows (conseillé)'}), el('option', {value: 'ldaps', textContent: 'LDAPS, avec certificat'})), port = el('input', {type: 'number', min: 1, max: 65535, value: c.port});
    const own = el('input', {type: 'checkbox', checked: c.server ? !c.user : !!c.domain}), from = el('select', {}, PLACES.map(([v, t]) => el('option', {value: v, textContent: t}))), old = el('input', {type: 'checkbox', checked: c.skipOld}), daily = el('input', {type: 'checkbox', checked: c.daily});
    mode.value = db.docker ? 'ldaps' : c.mode; if (db.docker && !c.server) port.value = 636; from.value = c.placeFrom; mode.onchange = () => port.value = mode.value === 'ldaps' ? 636 : 389;
    const account = el('div', {className: 'two'}, field('Compte', user, 'Un simple compte du domaine suffit, sans droit particulier. Évitez un compte administrateur.'), field('Mot de passe', pass));
    const flip = () => { account.hidden = own.checked; }; own.onchange = flip; if (db.docker) own.checked = false; flip();
    const go = el('button', {className: 'b', textContent: 'Enregistrer et tester'});
    const f = el('form', {className: 'props ldap', onsubmit: run(async e => {
      e.preventDefault(); go.disabled = true;
      try {
        const u = own.checked ? '' : user.value.trim(); if (!own.checked && !u) throw new Error('Entrez un compte, ou cochez « Utiliser le compte de ce serveur ».');
        const sealed = u && pass.value ? seal(pass.value, (await api('GET', '/api/admin/settings')).seal) : '';
        c = await api('PUT', '/api/admin/settings/ldap', {server: server.value, mode: mode.value, port: +port.value, user: u, base: base.value, filter: filter.value, placeFrom: from.value, skipOld: old.checked, daily: daily.checked, sealed, trusted: server.value.trim() === c.server ? c.trusted : ''});
        edit = false; draw(); await test(card.querySelector('.row button'));
      } finally { go.disabled = false; }
    })}, field('Serveur ou domaine', server, 'Le nom de votre domaine convient : Windows trouve alors tout seul un contrôleur disponible.'),
      el('label', {className: 'i'}, own, 'Utiliser le compte de ce serveur, sans mot de passe', tip('Possible si la machine SignTower est membre du domaine.')), account,
      field('Lieu de chaque PC', from, 'L’aperçu de l’import montre les lieux trouvés avant de les créer.'),
      el('label', {className: 'i'}, old, 'Ignorer les PC inactifs depuis plus de 6 mois'), el('label', {className: 'i'}, daily, 'Mettre la liste à jour chaque matin', tip('Les nouveaux PC et les nouveaux lieux sont ajoutés. Un PC retiré de l’annuaire quitte la liste, sauf si SignTower y est installé.')),
      el('details', {}, el('summary', {textContent: 'Réglages avancés'}), el('div', {className: 'props', style: 'margin-top:12px'}, field('Dossier de recherche', base, 'Vide : tout l’annuaire. Pour une partie seulement, collez le « distinguishedName » du dossier.'), field('Filtre', filter, 'Vide : tous les PC actifs, sans les serveurs.'), el('div', {className: 'two'}, field('Connexion', mode), field('Port', port)))),
      el('div', {className: 'row'}, go, c.server ? el('button', {type: 'button', className: 'l', textContent: 'Annuler', onclick: () => { edit = false; draw(); }}) : ''));
    card.replaceChildren(...head, f, el('small', {className: 'soft', textContent: 'Le mot de passe est chiffré avant l’envoi, puis gardé ' + (db.docker ? 'dans le dossier des données, à protéger comme tel' : 'chiffré sur le serveur') + '. Il ne sera plus jamais affiché.'}));
  }
  async function test(button) {
    const out = card.querySelector('.result'); button.disabled = true; out.hidden = false; out.className = 'result'; out.textContent = 'Connexion à l’annuaire…';
    const r = await fetch('/api/admin/settings/ldap/test', {method: 'POST'}).catch(() => null), b = await r?.json().catch(() => ({})) ?? {}; button.disabled = false;
    if (r?.ok) { out.replaceChildren(b.count ? `Connexion réussie : ${count(b.count, 'PC trouvé', 'PC trouvés')}, par exemple ${b.sample.map(x => x.name.replace(/\$$/, '') + (x.place ? ` (${x.place})` : '')).join(', ')}. Pour les importer, ouvrez l’onglet « Postes ».` : 'Connexion réussie, mais aucun PC trouvé. Vérifiez le dossier et le filtre dans les réglages avancés.'); return; }
    out.classList.add('bad'); out.replaceChildren(b.error || 'Serveur injoignable.');
    if (b.sha) out.append(el('br'), el('small', {textContent: `${b.subject}, empreinte SHA-256 : ${b.sha.match(/.{4}/g).join(' ')}`}), el('br'), sure('Accepter ce certificat', 'Confirmer : l’empreinte est la bonne', async () => {
      if (c.user) { edit = true; c.trusted = b.sha; draw(); say('Entrez à nouveau le mot de passe, puis enregistrez.'); return; }
      c = await api('PUT', '/api/admin/settings/ldap', {...c, trusted: b.sha}); draw(); await test(card.querySelector('.row button')); }));
  }
  draw(); return card;
}

/** Aperçu, puis import. `send(createPlaces, apply)` interroge le serveur. */
async function preview(title, send, done) {
  const body = el('div', {className: 'props', style: 'margin-top:12px'}), places = el('input', {type: 'checkbox', checked: true}); let b;
  const show = async () => {
    const r = await send(places.checked, false), changes = r.added + r.updated + r.removed + (places.checked ? r.newPlaces.length : 0);
    body.replaceChildren(el('p', {}, el('b', {textContent: count(r.total, 'PC lu', 'PC lus') + '. '}), [r.added && count(r.added, 'nouveau', 'nouveaux'), r.updated && `${r.updated} avec un autre lieu`, r.same && `${r.same} sans changement`, r.removed && count(r.removed, 'retiré de l’annuaire', 'retirés de l’annuaire')].filter(Boolean).join(', ') + '.'),
      el('table', {}, el('tr', {}, el('th', {textContent: 'PC'}), el('th', {textContent: 'Lieu'})), r.sample.map(x => el('tr', {}, el('td', {textContent: x.name}), el('td', {textContent: x.place || 'Non indiqué'})))), r.total > r.sample.length ? el('small', {textContent: `et ${r.total - r.sample.length} de plus`}) : '',
      r.newPlaces.length ? el('label', {className: 'i'}, places, `Créer ${count(r.newPlaces.length, 'lieu', 'lieux')} : ${r.newPlaces.slice(0, 6).join(', ')}${r.newPlaces.length > 6 ? '…' : ''}`) : '',
      r.ignored.length ? el('p', {className: 'warnbox', textContent: `Lignes ignorées : ${r.ignored.slice(0, 8).join(', ')}${r.ignored.length > 8 ? '…' : ''}`}) : '',
      el('div', {className: 'foot'}, el('button', {type: 'button', className: 'l', textContent: 'Annuler', onclick: () => b.close()}), el('button', {className: 'b', textContent: changes ? 'Importer' : 'Rien à changer', disabled: !changes, onclick: run(async e => { e.target.disabled = true; const x = await send(places.checked, true); b.close(); await done(); say(`Import terminé : ${count(x.added, 'PC ajouté', 'PC ajoutés')}, ${count(x.updated, 'PC mis à jour')}.`); })})));
  };
  await show(); places.onchange = run(show); b = box(title, body);
}
/** Excel enregistre souvent les CSV français dans l'ancien codage de Windows. */
async function text(file) {
  if (file.size > 2_000_000) throw new Error('Ce fichier est trop gros pour une liste de PC.');
  const b = await file.arrayBuffer(), h = new Uint8Array(b, 0, Math.min(2, b.byteLength));
  if (h[0] === 0xff && h[1] === 0xfe) return new TextDecoder('utf-16le').decode(b);
  try { return new TextDecoder('utf-8', {fatal: true}).decode(b); } catch { return new TextDecoder('windows-1252').decode(b); }
}
export function importCard(d, done, settings) {
  const pick = el('input', {type: 'file', accept: '.csv,.txt,text/csv', hidden: true, onchange: run(async () => { const f = pick.files[0]; pick.value = ''; if (!f) return; const t = await text(f); await preview('Importer ' + f.name, (createPlaces, apply) => api('POST', '/api/admin/pc/import/csv', {text: t, createPlaces, apply}), done); })});
  const model = 'data:text/csv;charset=utf-8,' + encodeURIComponent('\uFEFFNom;Lieu\r\nPC-A101;Bâtiment A\r\nPC-B201;Bâtiment B\r\n');
  const ldap = el('button', {className: 'l', textContent: d.ldap ? 'Active Directory' : 'Régler Active Directory…', onclick: run(async () => { if (!d.ldap) return settings(); ldap.disabled = true; ldap.textContent = 'Lecture de l’annuaire…'; try { await preview('Importer depuis Active Directory', (createPlaces, apply) => api('POST', '/api/admin/pc/import/ldap', {createPlaces, apply}), done); } finally { ldap.disabled = false; ldap.textContent = 'Active Directory'; } })});
  return el('div', {className: 'card', style: 'margin-top:18px'}, el('h2', {className: 'lab'}, 'Importer la liste des PC', tip('Un import n’installe rien. Il range d’avance chaque PC dans son lieu, et montre ceux où le programme manque encore.')),
    el('p', {textContent: 'SignTower saura où se trouve chaque PC et vous montrera ceux qui restent à installer. Vous verrez un aperçu avant de valider.'}),
    el('div', {className: 'row'}, pick, el('button', {className: 'l', textContent: 'Fichier CSV', onclick: () => pick.click()}), ldap, el('a', {href: model, download: 'modele-postes.csv', textContent: 'Télécharger un modèle'})));
}
