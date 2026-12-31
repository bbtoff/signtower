import {el, db, byId, pic} from './util.js';
import {widget, isWidget} from './widgets.js';

export const place = (e, z) => Object.assign(e.style, {left: z.x + '%', top: z.y + '%', width: z.w + '%', height: z.h + '%'});
/** `line` : la phrase à montrer, pour un texte affiché ligne par ligne. */
export function text(z, line = 0) {
  const rows = (z.text || 'Votre texte').split('\n').map(t => t.trim()).filter(Boolean), flat = z.type === 'ticker' && !['up', 'lines', 'fade'].includes(z.scroll);
  return el('div', {className: 'txt' + (flat ? ' ticker' : ''), textContent: z.type !== 'ticker' ? z.text || 'Votre texte' : flat ? rows.join('   •   ') : z.scroll === 'up' ? rows.join('\n') : rows[line % rows.length] ?? '',
    style: `font-size:${z.size}cqmin;color:${z.color}`});
}
/** Vue fixe d'une zone, pour l'éditeur et les vignettes. */
export function still(z) {
  const e = el('div', {className: 'zone ' + z.type}); place(e, z);
  e.style.setProperty('--fit', z.fit);
  if (isWidget(z)) { e.style.background = z.clear ? 'none' : z.background; e.append(widget(z, false).node); }
  else if (z.type === 'ticker' || z.type === 'text') { e.style.background = z.clear ? 'none' : z.background; e.append(text(z)); }
  else if (z.type !== 'empty') {
    const m = z.type === 'media' ? byId(db.media, z.mediaId) : byId(db.media, byId(db.playlists, z.playlistId)?.items[0]?.mediaId);
    const p = pic(m); p.classList.remove('pic'); p.style.background = m ? '' : '#4b4d63'; e.append(p);
  }
  return e;
}
export function stage(scene) {
  const s = el('div', {className: 'stage' + (scene.portrait ? ' portrait' : '')});
  s.style.background = scene.background;
  return s;
}
export const stillScene = scene => { const s = stage(scene); s.append(...scene.zones.filter(z => z.type !== 'empty').map(still)); return s; };
