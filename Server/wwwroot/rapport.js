import {el, api} from './util.js';

const doc = document.getElementById('doc'), day = t => new Date(t).toLocaleDateString('fr-FR', {weekday: 'long', day: 'numeric', month: 'long', year: 'numeric'}), hour = t => new Date(t).toLocaleTimeString('fr-FR');
const span = s => s < 1 ? 'moins d’une seconde' : s < 60 ? `${Math.round(s)} s` : s < 3600 ? `${Math.floor(s / 60)} min ${String(Math.round(s % 60)).padStart(2, '0')} s` : `${Math.floor(s / 3600)} h ${String(Math.floor(s % 3600 / 60)).padStart(2, '0')}`;
const few = (n, one, many) => `${n} ${n > 1 ? many : one}`, kind = t => t.screen ? 'Écran' : 'PC', order = (a, b) => a.place.localeCompare(b.place, 'fr', {numeric: true}) || a.name.localeCompare(b.name, 'fr', {numeric: true});
const table = (heads, rows) => el('table', {}, el('thead', {}, el('tr', {}, heads.map(([t, n]) => el('th', {className: n ? 'n' : '', textContent: t})))), el('tbody', {}, rows.map(r => el('tr', {}, r.map((v, i) => el('td', {className: heads[i][1] ? 'n' : '', textContent: v}))))));

async function show() {
  const {run: a, brand, logo} = await api('GET', '/api/admin/alert/' + encodeURIComponent(new URLSearchParams(location.search).get('id'))), T = a.targets.sort(order), late = t => (new Date(t.shown) - new Date(a.at)) / 1000;
  document.documentElement.style.setProperty('--k', brand.color); document.title = `Compte rendu, ${a.exercise ? 'exercice' : 'alerte'} ${a.name}, ${a.at.slice(0, 10)}`;
  // Le temps d'affichage n'a de sens que pour un appareil déjà allumé à l'envoi.
  const known = T.some(t => t.on !== null); T.forEach(t => { if (t.on === false && t.shown && late(t) < 10) t.on = true; }); // il venait de s'annoncer, ou allait le faire
  const ready = T.filter(t => t.on), quick = ready.filter(t => t.shown).map(late).sort((x, y) => x - y), after = T.filter(t => t.on === false && t.shown), missed = ready.filter(t => !t.shown), off = T.filter(t => t.on === false && !t.shown), lost = known ? [] : T.filter(t => !t.shown), n = T.filter(t => t.shown).length;
  const places = [...new Set(T.map(t => t.place))].map(p => { const all = T.filter(t => t.place === p); return [p || 'Sans lieu', ...[false, true].map(s => { const l = all.filter(t => t.screen === s); return l.length ? `${l.filter(t => t.shown).length} sur ${l.length}` : '-'; }), all.filter(t => t.read).length]; });
  const list = (title, text, l, more = () => []) => l.length ? [el('h2', {textContent: `${title} (${l.length})`}), el('p', {className: 'soft', textContent: text}), table([['Appareil'], ['Type'], ['Lieu'], ...(more(l[0]).length ? [['Affiché à', true]] : [])], l.map(t => [t.name, kind(t), t.place || 'Sans lieu', ...more(t)]))] : [];
  const total = a.endedAt ? (new Date(a.endedAt) - new Date(a.at)) / 1000 : null;
  doc.replaceChildren(el('header', {}, el('div', {}, el('b', {textContent: brand.name || 'Compte rendu'}), el('div', {className: 'soft', textContent: 'Messages d’urgence sur les PC et les écrans'})), logo ? el('img', {src: '/media/' + logo, alt: ''}) : ''),
    el('h1', {textContent: `Compte rendu ${a.exercise ? 'd’exercice' : 'd’alerte'} : ${a.name}`}), el('p', {textContent: `${day(a.at)}, à ${hour(a.at)}. Lieu : ${a.where}. Déclenché par ${a.by}.`}),
    el('p', {textContent: total === null ? 'L’alerte est encore en cours : ce compte rendu n’est pas définitif.' : `Terminé à ${hour(a.endedAt)}, après ${span(total)}, par ${a.endedBy}.`}),
    el('p', {}, 'Message affiché : ', el('b', {textContent: a.title}), ', ' + a.text),
    el('div', {className: 'nums'}, el('div', {}, el('b', {textContent: known ? `${quick.length} sur ${ready.length}` : `${n} sur ${T.length}`}), known ? 'appareils allumés ont affiché le message' : 'appareils ont affiché le message'),
      el('div', {}, el('b', {textContent: quick.length ? span(quick[Math.floor((quick.length - 1) / 2)]) : '-'}), quick.length ? 'pour la moitié des appareils' : 'temps d’affichage non connu'), el('div', {}, el('b', {textContent: quick.length ? span(quick.at(-1)) : '-'}), quick.length ? 'pour le dernier appareil' : 'temps d’affichage non connu')),
    el('p', {textContent: [known && (missed.length ? `${few(missed.length, 'appareil allumé n’a pas affiché', 'appareils allumés n’ont pas affiché')} le message.` : ready.length ? 'Tous les appareils allumés ont affiché le message.' : 'Aucun appareil n’était allumé.'), off.length && `${few(off.length, 'appareil était éteint ou déconnecté', 'appareils étaient éteints ou déconnectés')}.`, after.length && `${few(after.length, 'appareil l’a affiché', 'appareils l’ont affiché')} en s’allumant plus tard.`, `« J’ai compris » a été cliqué sur ${T.filter(t => t.read).length} PC.`].filter(Boolean).join(' ')}),
    el('h2', {textContent: 'Par lieu'}), table([['Lieu'], ['PC ayant affiché', true], ['Écrans ayant affiché', true], ['Lu', true]], places),
    ...list('À vérifier : allumés, mais sans message', 'Ces appareils répondaient au serveur au moment de l’envoi. Contrôlez-les avant le prochain exercice.', missed),
    ...list('Sans message', 'Les appareils allumés n’ont pas été notés pour cette alerte.', lost),
    ...list('Allumés après l’envoi', 'Ils ont affiché le message dès leur démarrage.', after, t => [hour(t.shown)]),
    ...list('Éteints ou déconnectés', 'Ces appareils n’ont pas pu recevoir le message.', off),
    el('h2', {textContent: 'Observations'}), el('div', {className: 'write', contentEditable: 'plaintext-only', role: 'textbox', ariaLabel: 'Observations'}), el('div', {className: 'sign'}, el('div', {textContent: 'Responsable de l’exercice'}), el('div', {textContent: 'Direction'})),
    el('p', {className: 'soft', style: 'margin-top:22px;font-size:.85em', textContent: `Établi par SignTower le ${new Date().toLocaleString('fr-FR', {dateStyle: 'long', timeStyle: 'short'})}. Les heures sont celles du serveur. Ce message complète l’alarme sonore et ne la remplace pas.`}));
  doc.querySelector('.write').dataset.hint = 'Cliquez ici pour écrire ce qui a été constaté pendant l’exercice.';
}
document.getElementById('go').onclick = () => print();
show().catch(e => { doc.textContent = e.message === 'Reconnectez-vous.' ? 'Connectez-vous à SignTower, puis rouvrez ce compte rendu.' : e.message; });
