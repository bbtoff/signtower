import {el, db, byId} from './util.js';
import {folderOptions} from './files.js';

/** Choix d'un fichier : recherche, dossier, puis la liste. `row` crée une ligne. */
export function finder(row) {
  const find = el('input', {type: 'search', placeholder: 'Rechercher', ariaLabel: 'Rechercher un fichier', oninput: () => draw()});
  const where = el('select', {ariaLabel: 'Dossier', onchange: () => draw()}), list = el('div', {style: 'display:grid;gap:8px'});
  function draw() {
    const now = where.value; where.replaceChildren(...folderOptions('Tous les dossiers')); where.value = byId(db.folders, now) ? now : '';
    where.hidden = !db.folders.length;
    const q = find.value.trim().toLowerCase();
    const media = db.media.filter(m => m.status !== 'failed' && !m.replacesId && (!where.value || m.folderId === where.value) && m.name.toLowerCase().includes(q));
    list.replaceChildren(...media.map(row));
    if (!media.length) list.append(el('p', {style: 'margin:8px 0', textContent: db.media.length ? 'Aucun fichier ici.' : 'Aucun fichier. Importez-en, ou déposez-les directement dans une zone.'}));
  }
  draw();
  return {node: el('div', {className: 'find'}, find, where, list), draw};
}
