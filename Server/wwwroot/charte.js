import {el, db, byId, api, run, say, sure, tip, reload, send} from './util.js';
import {stillScene} from './scene.js';

/** Réglage de la charte, dans Paramètres : toutes les affiches toutes faites la reprennent. */
export function brandCard() {
  const card = el('div', {className: 'card'}), b = {...db.brand};
  const view = el('div', {className: 'thumb'}), logo = el('div', {className: 'logobox'}), pick = el('input', {type: 'file', accept: 'image/*', className: 'upfile'});
  const color = (k, label) => el('label', {}, label, el('input', {type: 'color', value: b[k], oninput: e => { b[k] = e.target.value; draw(); }}));
  const name = el('input', {maxLength: 80, value: b.name, placeholder: 'Résidence du Parc', oninput: () => { b.name = name.value; draw(); }});
  function draw() {
    const m = byId(db.media, b.logoId);
    logo.replaceChildren(m?.files[0] ? el('img', {src: '/media/' + m.files[0], alt: 'Logo'}) : el('span', {textContent: 'Aucun logo'}));
    view.replaceChildren(stillScene({fill: true, background: '#ffffff', zones: [{id: 'x', x: 0, y: 0, w: 100, h: 100, type: 'model', model: 'evenement', title: 'Portes ouvertes', text: 'Venez découvrir nos locaux et rencontrer nos équipes.', day: db.now.slice(0, 10), hours: '9 h à 17 h', where: 'Hall d’accueil', brand: b}]}));
  }
  pick.onchange = run(async () => {
    const f = pick.files[0]; pick.value = ''; if (!f) return; const r = await send(f); await reload(); if (r.status !== 'ready') throw new Error('Ce format demande une conversion. Choisissez plutôt un fichier PNG ou JPEG.'); b.logoId = r.id; draw();
  });
  const save = el('button', {className: 'b', textContent: 'Enregistrer'});
  card.replaceChildren(el('h2', {textContent: 'Votre charte'}), el('p', {textContent: 'Les affiches toutes faites de l’onglet « Programmation » reprennent ces couleurs et ce logo. Un changement ici met à jour celles qui sont déjà à l’écran.'}),
    el('form', {className: 'charte', onsubmit: run(async e => { e.preventDefault(); await api('PUT', '/api/admin/brand', b); await reload(); say('Charte enregistrée.'); })},
      el('div', {className: 'props'}, el('label', {}, 'Nom de l’établissement', name), el('div', {className: 'two'}, color('color', 'Couleur principale'), color('accent', 'Couleur d’accent')),
        el('div', {}, el('b', {className: 'lab'}, 'Logo', tip('Un PNG à fond transparent donne le meilleur résultat. Il est posé sur un fond blanc.')), logo, el('div', {className: 'row'}, el('button', {type: 'button', className: 'l', textContent: 'Choisir un logo', onclick: () => pick.click()}), el('button', {type: 'button', className: 'l', textContent: 'Sans logo', onclick: () => { b.logoId = null; draw(); }}), pick)), el('div', {}, save)), view));
  draw(); return card;
}

const MODES = [['starttls', 'STARTTLS (port 587, le plus courant)', 587], ['ssl', 'SSL/TLS (port 465)', 465], ['none', 'Sans chiffrement, relais interne sans compte (port 25)', 25]], DAYS = ['Lun', 'Mar', 'Mer', 'Jeu', 'Ven', 'Sam', 'Dim'];
/** Réglage des mails, dans Paramètres. `seal` chiffre le mot de passe avant l'envoi. */
export async function mailCard(seal) {
  const card = el('div', {className: 'card'}); let c = await api('GET', '/api/admin/settings/mail'), edit = false;
  const field = (name, input, help) => el('label', {}, el('span', {className: 'lab'}, name, help ? tip(help) : ''), input);
  function draw() {
    const head = [el('h2', {textContent: 'Mail quand un écran tombe'}), el('p', {textContent: 'SignTower écrit aux personnes de votre choix quand un écran ne répond plus, puis quand il revient.'})];
    if (c.server && !edit) {
      const days = c.days.length === 7 ? 'tous les jours' : c.days.map(d => DAYS[d - 1].toLowerCase()).join(', ');
      card.replaceChildren(...head, el('p', {className: 'state ' + (c.lastFailed ? 'warn' : 'ok')}, el('b', {textContent: 'Prévient ' + c.to.join(', ')}), ` après ${c.minutes} minutes sans réponse, ${days}, de ${c.start.slice(0, 5)} à ${c.end.slice(0, 5)}. `,
        c.lastAt ? el('small', {textContent: (c.lastFailed ? 'Le dernier mail n’est pas parti' : 'Dernier mail') + ` le ${new Date(c.lastAt).toLocaleString('fr-FR', {dateStyle: 'short', timeStyle: 'short'})} : ${c.lastText}`}) : ''),
        el('div', {className: 'row'}, el('button', {className: 'l', textContent: 'Envoyer un mail d’essai', onclick: e => test(e.target)}), el('button', {className: 'l', textContent: 'Modifier', onclick: () => { edit = true; draw(); }}), sure('Ne plus prévenir', 'Confirmer', async () => { c = await api('DELETE', '/api/admin/settings/mail'); draw(); })), el('p', {className: 'result', hidden: true}));
      return;
    }
    if (!edit) { card.replaceChildren(...head, el('button', {className: 'l', textContent: 'Régler l’envoi des mails', onclick: () => { edit = true; draw(); }})); return; }
    const to = el('input', {value: c.to.join(', '), required: true, placeholder: 'informatique@exemple.fr, accueil@exemple.fr', spellcheck: false}), server = el('input', {value: c.server, required: true, placeholder: 'smtp.exemple.fr', spellcheck: false}), from = el('input', {value: c.from, required: true, placeholder: 'signtower@exemple.fr', spellcheck: false});
    const mode = el('select', {onchange: () => { port.value = MODES.find(m => m[0] === mode.value)[2]; flip(); }}, MODES.map(([v, t]) => el('option', {value: v, textContent: t}))), port = el('input', {type: 'number', min: 1, max: 65535, value: c.port}); mode.value = c.security;
    const user = el('input', {value: c.user, autocomplete: 'off', spellcheck: false, placeholder: 'signtower@exemple.fr'}), pass = el('input', {type: 'password', autocomplete: 'new-password', placeholder: c.hasPassword ? 'Inchangé' : ''});
    const account = el('div', {className: 'two'}, field('Compte', user, 'Laissez vide si votre serveur de mail interne n’en demande pas.'), field('Mot de passe', pass, 'Avec Gmail ou Microsoft 365, créez un mot de passe d’application.')), flip = () => { account.hidden = mode.value === 'none'; }; flip();
    const minutes = el('input', {type: 'number', min: 2, max: 120, value: c.minutes}), start = el('input', {type: 'time', required: true, value: c.start.slice(0, 5)}), end = el('input', {type: 'time', required: true, value: c.end.slice(0, 5)}); let days = [...c.days];
    const dayB = DAYS.map((t, i) => el('button', {type: 'button', className: 'l day' + (days.includes(i + 1) ? ' on' : ''), textContent: t, ariaPressed: String(days.includes(i + 1)), onclick: e => { days = days.includes(i + 1) ? days.filter(d => d !== i + 1) : [...days, i + 1].sort(); e.target.classList.toggle('on'); e.target.ariaPressed = String(days.includes(i + 1)); }}));
    const go = el('button', {className: 'b', textContent: 'Enregistrer et envoyer un essai'});
    card.replaceChildren(...head, el('form', {className: 'props ldap', onsubmit: run(async e => {
      e.preventDefault(); go.disabled = true;
      try {
        const u = mode.value === 'none' ? '' : user.value.trim(), sealed = u && pass.value ? seal(pass.value, (await api('GET', '/api/admin/settings')).seal) : '';
        c = await api('PUT', '/api/admin/settings/mail', {server: server.value, port: +port.value, security: mode.value, user: u, from: from.value, to: to.value, minutes: +minutes.value, days, start: start.value + ':00', end: end.value + ':00', sealed, trusted: server.value.trim() === c.server ? c.trusted : ''});
        edit = false; draw(); await test(card.querySelector('.row button'));
      } finally { go.disabled = false; }
    })}, field('Qui prévenir ?', to, 'Séparez les adresses par une virgule.'),
      el('div', {className: 'two'}, field('Serveur de mail (SMTP)', server, 'Votre service informatique le connaît. Par exemple smtp.gmail.com ou smtp.office365.com.'), field('Expéditeur', from)), el('div', {className: 'two'}, field('Chiffrement', mode), field('Port', port)), account,
      el('div', {}, el('b', {className: 'lab'}, 'Jours et heures surveillés', tip('Indiquez les heures où vos écrans doivent être allumés. En dehors, un écran éteint ne déclenche aucun mail.')), el('div', {className: 'row days7'}, dayB)),
      el('div', {className: 'two'}, el('label', {}, 'De', start), el('label', {}, 'À', end)), field('Prévenir après combien de minutes sans réponse ?', minutes), el('div', {className: 'row'}, go, el('button', {type: 'button', className: 'l', textContent: 'Annuler', onclick: () => { edit = false; draw(); }}))),
      el('small', {className: 'soft', textContent: 'Le mot de passe est chiffré avant l’envoi, puis gardé ' + (db.docker ? 'dans le dossier des données, à protéger comme tel' : 'chiffré sur le serveur') + '. Il ne sera plus jamais affiché.'}));
  }
  async function test(button) {
    let out = card.querySelector('.result'); button.disabled = true; out.hidden = false; out.className = 'result'; out.textContent = 'Envoi du mail d’essai…';
    const r = await fetch('/api/admin/settings/mail/test', {method: 'POST'}).catch(() => null), b = await r?.json().catch(() => ({})) ?? {}; button.disabled = false;
    if (r?.ok) { c = b; draw(); out = card.querySelector('.result'); out.hidden = false; out.textContent = `Mail d’essai envoyé à ${c.to.join(', ')}. Regardez aussi dans les indésirables.`; return; }
    out.classList.add('bad'); out.replaceChildren(b.error || 'Serveur injoignable.');
    if (b.sha) out.append(el('br'), el('small', {textContent: `${b.subject}, empreinte SHA-256 : ${b.sha.match(/.{4}/g).join(' ')}`}), el('br'), sure('Accepter ce certificat', 'Confirmer : l’empreinte est la bonne', async () => {
      if (c.user) { edit = true; c.trusted = b.sha; draw(); say('Entrez à nouveau le mot de passe, puis enregistrez.'); return; }
      c = await api('PUT', '/api/admin/settings/mail', {...c, to: c.to.join(','), trusted: b.sha}); draw(); await test(card.querySelector('.row button')); }));
  }
  draw(); return card;
}
