"""Dessine la marque SignTower : un beffroi dont la chambre est un écran, avec un feu d'alerte au sommet.
Usage : python3 make.py sora-latin-700-normal.woff2   puis   node images.cjs   (police Sora, licence OFL)"""
import sys
from fontTools.ttLib import TTFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen

NUIT, PETROLE, CLAIR, AMBRE = '#08434c', '#0b6b75', '#5cc4c9', '#ffb020'

def text(s, size, x, font=TTFont(sys.argv[1])):
    gs, cm, k, out = font.getGlyphSet(), font.getBestCmap(), size / font['head'].unitsPerEm, ''
    for c in s:
        g = cm[ord(c)]; p = SVGPathPen(gs, lambda v: f'{v:.1f}')
        gs[g].draw(TransformPen(p, (k, 0, 0, -k, x, 0))); out += p.getCommands(); x += gs[g].width * k
    return out, x

def tower(wall=NUIT, door='#fff'):  # 200 x 240
    return f'''<g id="ondes" fill="none" stroke="{AMBRE}" stroke-width="7" stroke-linecap="round"><path class="o1" d="M80 13a24 24 0 0 0 0 26M120 13a24 24 0 0 1 0 26"/><path class="o2" d="M62 3a44 44 0 0 0 0 46M138 3a44 44 0 0 1 0 46"/></g>
<circle id="feu" cx="100" cy="26" r="10" fill="{AMBRE}"/>
<path d="M100 42 154 88H46Z" fill="{wall}" stroke="{wall}" stroke-width="8" stroke-linejoin="round"/>
<path d="M62 160H138L150 236H50Z" fill="{wall}" stroke="{wall}" stroke-width="8" stroke-linejoin="round"/>
<path d="M86 240V212a14 14 0 0 1 28 0V240Z" fill="{door}"/>
<rect x="20" y="82" width="160" height="96" rx="13" fill="{wall}"/>
<g id="ecran"><rect x="31" y="93" width="138" height="74" rx="5" fill="{PETROLE}"/><rect x="39" y="101" width="74" height="43" rx="3" fill="#fff"/><rect x="120" y="101" width="41" height="18" rx="3" fill="{CLAIR}"/><rect x="120" y="126" width="41" height="18" rx="3" fill="{CLAIR}"/><path d="M69 112v21l18-10.500z" fill="{PETROLE}"/><rect id="bandeau" x="39" y="151" width="122" height="9" rx="3" fill="{AMBRE}"/></g>'''

a, w = text('Sign', 60, 0); b, w2 = text('Tower', 60, w)
S = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="{}" role="img" aria-label="SignTower">{}</svg>'
def word(x, y, one, two): return f'<g transform="translate({x:.1f} {y})"><path d="{a}" fill="{one}"/><path d="{b}" fill="{two}"/></g>'
def write(name, box, body): open(name, 'w').write(S.format(box, body))

# Vertical : page de connexion et menu. Même format que les emplacements d'origine.
write('logo.svg', '0 0 460 350', f'<g transform="translate(120 4) scale(1.1)">{tower()}</g>' + word(230 - w2 / 2, 336, NUIT, PETROLE))
write('icone.svg', '0 0 256 256', f'<rect width="256" height="256" rx="56" fill="{PETROLE}"/><g transform="translate(38 14) scale(.9)">{tower("#fff", PETROLE)}</g>')
write('large.svg', f'0 0 {w2 + 128:.0f} 130', f'<g transform="translate(4 4) scale(.5)">{tower()}</g>' + word(116, 88, NUIT, PETROLE))
write('large-sombre.svg', f'0 0 {w2 + 128:.0f} 130', f'<g transform="translate(4 4) scale(.5)">{tower("#fff", NUIT)}</g>' + word(116, 88, '#fff', CLAIR))
