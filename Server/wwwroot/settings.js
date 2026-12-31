import {el, api, run, say, sure, tip, size} from './util.js';
import {copy} from './pc.js';
import {brandCard, mailCard} from './charte.js';
import {httpsCard} from './https.js';
import {directoryCard} from './annuaire.js';

/**
 * Chiffre un texte avec la clé publique du serveur (RSA, remplissage PKCS #1). La page est en http : le chiffrement
 * intégré du navigateur n'y est pas disponible, et la clé GitHub ne doit pas passer en clair sur le réseau.
 */
function seal(text, modulus) {
  const n = BigInt('0x' + modulus), size = modulus.length / 2, data = [...new TextEncoder().encode(text)];
  if (data.length > size - 11) throw new Error('Cette clé est trop longue.');
  const pad = Array.from(crypto.getRandomValues(new Uint8Array(size - 3 - data.length)), b => b || 1);
  let m = BigInt('0x' + [0, 2, ...pad, 0, ...data].map(b => b.toString(16).padStart(2, '0')).join('')), r = 1n;
  for (let e = 65537n; e; e >>= 1n) { if (e & 1n) r = r * m % n; m = m * m % n; }
  return r.toString(16).padStart(modulus.length, '0').toUpperCase();
}
const when = t => new Date(t).toLocaleString('fr-FR', {dateStyle: 'short', timeStyle: 'short'});

export async function settingsPage(main) {
  let d = await api('GET', '/api/admin/settings');
  const updates = el('div', {className: 'card'}), s = d.server;
  let change = false;
  const line = (name, value, ok = true) => el('tr', {}, el('th', {textContent: name}), el('td', {className: ok ? '' : 'bad', textContent: value}));
  const draw = () => {
    const u = d.update, key = el('input', {type: 'password', autocomplete: 'off', spellcheck: false, placeholder: 'github_pat_…', ariaLabel: 'Clé GitHub'});
    const send = el('button', {className: 'b', textContent: 'Enregistrer et vérifier'});
    const form = el('form', {className: 'keyform', onsubmit: run(async e => {
      e.preventDefault(); const text = key.value.trim(); if (!text) return key.focus();
      send.disabled = true; send.textContent = 'Vérification…';
      try { d.seal = (await api('GET', '/api/admin/settings')).seal; d.update = await api('PUT', '/api/admin/settings/github', {sealed: seal(text, d.seal)}); key.value = ''; change = false; draw(); say('Clé enregistrée.'); }
      finally { send.disabled = false; send.textContent = 'Enregistrer et vérifier'; }
    })}, key, send, u.ready ? el('button', {type: 'button', className: 'l', textContent: 'Annuler', onclick: () => { change = false; draw(); }}) : '');
    updates.replaceChildren(el('h2', {textContent: 'Mises à jour'}),
      el('p', {className: 'state ' + (!u.ready ? 'off' : u.failed || u.newer ? 'warn' : 'ok')}, el('b', {textContent: `Version ${s.version} installée. `}), u.text, u.ready && u.at ? el('small', {textContent: ` Vérifié le ${when(u.at)}.`}) : ''),
      ...(u.newer ? [el('p', {textContent: u.docker ? 'Pour l’installer, mettez à jour le conteneur : « Update » dans Unraid, ou « docker compose pull » puis « docker compose up -d ». Vos données et vos médias sont conservés.' : 'Pour l’installer, ouvrez « État du serveur » sur le serveur et cliquez sur « Mettre à jour ». Windows y demandera votre accord.'})] : []),
      ...(!u.ready || change ? [el('ol', {}, el('li', {}, 'Ouvrez ', el('a', {href: 'https://github.com/settings/personal-access-tokens/new', target: '_blank', rel: 'noopener', textContent: 'la page des clés GitHub'}), '.'),
        el('li', {}, 'Dans « Repository access », choisissez seulement ', el('b', {textContent: d.repository}), '.'), el('li', {textContent: 'Dans « Permissions », ajoutez « Contents » en lecture seule (Read-only).'}), el('li', {textContent: 'Créez la clé, copiez-la et collez-la ici.'})), form,
        el('small', {className: 'soft', textContent: 'La clé est chiffrée avant l’envoi, puis gardée chiffrée sur le serveur. Elle ne sera plus jamais affichée.'})]
      : [el('div', {className: 'row'}, el('button', {className: 'l', textContent: 'Vérifier maintenant', onclick: run(async () => { d.update = await api('POST', '/api/admin/settings/check'); draw(); say(d.update.text); })}),
        ...(u.docker ? [] : [el('button', {className: 'l', textContent: 'Changer la clé', onclick: () => { change = true; draw(); }}), sure('Supprimer la clé', 'Confirmer la suppression', async () => { d.update = await api('DELETE', '/api/admin/settings/github'); draw(); }),
        tip('La recherche se fait toute seule, toutes les 6 heures. Une clé GitHub a une date de fin : quand elle expire, créez-en une autre et collez-la ici.')]))]));
  };
  draw();
  const journal = el('pre', {className: 'journal', textContent: 'Chargement…'}), load = async () => { journal.textContent = (await api('GET', '/api/admin/settings/journal')).text || 'Rien à signaler.'; journal.scrollTop = journal.scrollHeight; };
  const page = el('div', {className: 'stack'}, brandCard(), await httpsCard(seal), await mailCard(seal), updates, await directoryCard(seal),
    el('div', {className: 'card'}, el('h2', {textContent: 'Serveur'}), el('table', {className: 'facts'}, line('Adresse de cette page', location.origin), line('Nom du serveur', s.machine), line('En marche depuis', when(s.started)),
      line('Dossier des médias', s.mediaDir + (s.mediaOk ? '' : ' (introuvable)'), s.mediaOk), line('Place occupée par les médias', size(s.mediaBytes)), line('Place libre', s.mediaOk ? size(s.freeBytes) : 'Inconnue', !s.mediaOk || s.freeBytes > 5e9), line('Dossier des données', s.dataDir),
      line('Conversion des vidéos', s.videos ? 'Prête' : 'Absente' + (s.docker ? '' : ' : relancez l’installateur du serveur'), s.videos), line('Conversion des présentations', s.decks ? 'Prête' : 'LibreOffice n’est pas installé', s.decks)),
      el('p', {className: 'soft', textContent: s.docker ? 'Le dossier des médias et les ports se règlent dans le conteneur : modèle Unraid ou fichier docker-compose.yml.' : 'Le dossier des médias, l’installation de LibreOffice et le redémarrage se règlent dans « État du serveur », sur le serveur, car Windows y demande l’accord d’un administrateur.'})),
    el('div', {className: 'card'}, el('h2', {textContent: 'Journal'}), el('p', {textContent: 'Les derniers événements du serveur, utiles en cas de problème.'}), journal,
      el('div', {className: 'row', style: 'margin-top:10px'}, el('button', {className: 'l', textContent: 'Copier le journal', onclick: () => copy(journal.textContent)}), el('button', {className: 'l', textContent: 'Actualiser', onclick: run(load)}))));
  if (!document.querySelector('[data-tab=settings][aria-selected=true]')) return; // on a changé d'onglet pendant les demandes
  main.replaceChildren(page); await load();
}
