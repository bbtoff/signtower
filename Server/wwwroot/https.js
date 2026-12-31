import {db, el, api, run, say, sure, tip} from './util.js';

const base64 = f => new Promise((ok, ko) => { const r = new FileReader(); r.onload = () => ok(r.result.split(',')[1] ?? ''); r.onerror = ko; r.readAsDataURL(f); });
/** Réglage de la connexion chiffrée, dans Paramètres. */
export async function httpsCard(seal) {
  const card = el('div', {className: 'card'}); let c = await api('GET', '/api/admin/settings/https'), adding = false;
  const link = () => el('a', {href: c.address + '/#parametres', textContent: c.address});
  function draw() {
    const head = [el('h2', {textContent: 'Connexion chiffrée (HTTPS)'}), el('p', {textContent: 'Elle protège les mots de passe et le droit d’envoyer une alerte. Les écrans, les PC et les téléviseurs n’ont besoin d’aucun changement.'})];
    if (!c.ready) return card.replaceChildren(...head, el('p', {className: 'state warn', textContent: c.problem + ' La connexion chiffrée n’est pas disponible.'}));
    const day = new Date(c.expires).toLocaleDateString('fr-FR', {dateStyle: 'long'}), old = new Date(c.expires) - Date.now() < 60 * 864e5;
    card.replaceChildren(...head,
      el('p', {className: 'state ' + (c.forced && !old ? 'ok' : 'warn')}, el('b', {textContent: c.forced ? 'Obligatoire pour toutes les pages de gestion. ' : c.secure ? 'Cette page est chiffrée, mais l’ancienne adresse reste acceptée. ' : 'Cette page n’est pas chiffrée. '}),
        c.own ? 'Certificat créé par SignTower' : `Certificat signé par ${c.issuer}`, `, valable jusqu’au ${day}`, el('small', {textContent: ` pour ${c.names.join(', ')}.`})),
      ...(c.own ? [el('h3', {textContent: '1. Faire connaître le certificat à vos PC'}), el('p', {}, 'Sans cette étape, le navigateur affiche un avertissement. Téléchargez le certificat, puis installez-le sur les PC des personnes qui ouvrent SignTower.'),
        el('div', {className: 'row'}, el('button', {type: 'button', className: 'l', textContent: 'Télécharger le certificat', onclick: () => { location.href = '/api/admin/settings/https/certificat'; }})),
        el('details', {}, el('summary', {textContent: 'Comment l’installer ?'}), el('ul', {}, el('li', {}, el('b', {textContent: 'Tous les PC du domaine : '}), 'dans une stratégie de groupe, ouvrez Configuration ordinateur, Stratégies, Paramètres Windows, Paramètres de sécurité, Stratégies de clé publique, puis « Autorités de certification racines de confiance ». Clic droit, Importer.'),
          el('li', {}, el('b', {textContent: 'Un seul PC : '}), 'ouvrez le fichier, « Installer un certificat », « Ordinateur local », puis le magasin « Autorités de certification racines de confiance ».'),
          el('li', {}, el('b', {textContent: 'Un téléphone : '}), 'il faut aussi l’y installer, dans ses réglages de sécurité. Sinon il affiche un avertissement avant la page d’alerte.'), el('li', {textContent: 'Ce certificat ne vaut que pour ce serveur : il ne peut pas en signer d’autres.'})))] : []),
      el('h3', {textContent: (c.own ? '2. ' : '1. ') + 'Ouvrir la nouvelle adresse'}), el('p', {}, c.secure ? 'C’est fait : cette page est chiffrée. Son adresse est ' : 'Ouvrez cette adresse et connectez-vous : ', link(), '. Mettez-la en favori.'),
      el('h3', {textContent: (c.own ? '3. ' : '2. ') + 'La rendre obligatoire'}), el('p', {textContent: c.forced ? 'L’ancienne adresse renvoie vers la nouvelle. ' + (db.docker ? 'En cas de problème, ajoutez la variable HttpsLibre=true au conteneur, puis redémarrez-le.' : 'En cas de problème, http://localhost:8085 fonctionne toujours sur le serveur lui-même.') : 'L’ancienne adresse renverra vers la nouvelle. Vérifiez d’abord que chaque personne autorisée à envoyer une alerte l’ouvre sans avertissement.'}),
      el('div', {className: 'row'}, c.forced ? sure('Ne plus l’obliger', 'Confirmer', async () => { c = await api('PUT', '/api/admin/settings/https', {forced: false}); draw(); }) : el('button', {type: 'button', className: 'b', disabled: !c.secure, textContent: 'Rendre obligatoire', onclick: run(async () => { c = await api('PUT', '/api/admin/settings/https', {forced: true}); draw(); say('La connexion chiffrée est maintenant obligatoire.'); })}), !c.forced && !c.secure ? el('small', {className: 'soft', textContent: 'Possible depuis la nouvelle adresse seulement, pour être sûr qu’elle fonctionne.'}) : ''),
      el('details', {open: adding}, el('summary', {textContent: 'Utiliser le certificat de l’établissement'}), form()));
  }
  function form() {
    const file = el('input', {type: 'file', accept: '.pfx,.p12', required: true}), pass = el('input', {type: 'password', autocomplete: 'new-password'}), go = el('button', {className: 'b', textContent: 'Installer ce certificat'});
    return el('form', {className: 'props ldap', style: 'margin-top:12px', onsubmit: run(async e => {
      e.preventDefault(); go.disabled = true;
      try { c = await api('PUT', '/api/admin/settings/https/pfx', {data: await base64(file.files[0]), sealed: seal(pass.value, (await api('GET', '/api/admin/settings')).seal)}); adding = false; draw(); say('Certificat installé. Il sert dès la prochaine connexion.'); } finally { go.disabled = false; }
    })}, el('p', {textContent: 'Si votre domaine a sa propre autorité de certification, vos PC la connaissent déjà : il n’y a rien à installer sur eux.'}), el('label', {}, 'Fichier PFX, avec sa clé privée', file), el('label', {}, el('span', {className: 'lab'}, 'Mot de passe du fichier', tip('Il est chiffré avant l’envoi et n’est pas gardé.')), pass), el('div', {className: 'row'}, go,
      sure(c.own ? 'Recréer celui de SignTower' : 'Revenir à celui de SignTower', 'Confirmer : il faudra l’installer sur les PC', async () => { c = await api('POST', '/api/admin/settings/https/new'); draw(); say('Nouveau certificat créé.'); })));
  }
  draw(); return card;
}
