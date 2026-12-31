"""Dessine la marque SignTower : une tour dont le sommet est un écran, surmontée d'un feu d'alerte.
Deux dessins : le détaillé pour le logo, le simple pour les petites icônes et le fond sombre.
Usage : python3 make.py sora-latin-700-normal.woff2   puis   node images.cjs   (police Sora, licence OFL)"""
import sys
from fontTools.ttLib import TTFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen

NUIT, PETROLE, CLAIR, AMBRE = '#08434c', '#0b6b75', '#5cc4c9', '#ffb020'
N, P, C, A = NUIT, PETROLE, CLAIR, AMBRE
D, M, L, PA, O = '#052e35', '#0f7f8a', '#e6f4f4', '#bfe3e5', '#e08a00'

def text(s, size, x, font=TTFont(sys.argv[1])):
    gs, cm, k, out = font.getGlyphSet(), font.getBestCmap(), size / font['head'].unitsPerEm, ''
    for c in s:
        g = cm[ord(c)]; p = SVGPathPen(gs, lambda v: f'{v:.1f}')
        gs[g].draw(TransformPen(p, (k, 0, 0, -k, x, 0))); out += p.getCommands(); x += gs[g].width * k
    return out, x

def simple(wall=NUIT, door='#fff'):  # 200 x 240
    return f'''<g id="ondes" fill="none" stroke="{AMBRE}" stroke-width="7" stroke-linecap="round"><path class="o1" d="M80 13a24 24 0 0 0 0 26M120 13a24 24 0 0 1 0 26"/><path class="o2" d="M62 3a44 44 0 0 0 0 46M138 3a44 44 0 0 1 0 46"/></g>
<circle id="feu" cx="100" cy="26" r="10" fill="{AMBRE}"/>
<path d="M100 42 154 88H46Z" fill="{wall}" stroke="{wall}" stroke-width="8" stroke-linejoin="round"/>
<path d="M62 160H138L150 236H50Z" fill="{wall}" stroke="{wall}" stroke-width="8" stroke-linejoin="round"/>
<path d="M86 240V212a14 14 0 0 1 28 0V240Z" fill="{door}"/>
<rect x="20" y="82" width="160" height="96" rx="13" fill="{wall}"/>
<g id="ecran"><rect x="31" y="93" width="138" height="74" rx="5" fill="{PETROLE}"/><rect x="39" y="101" width="74" height="43" rx="3" fill="#fff"/><rect x="120" y="101" width="41" height="18" rx="3" fill="{CLAIR}"/><rect x="120" y="126" width="41" height="18" rx="3" fill="{CLAIR}"/><path d="M69 112v21l18-10.500z" fill="{PETROLE}"/><rect id="bandeau" x="39" y="151" width="122" height="9" rx="3" fill="{AMBRE}"/></g>'''

def R(x,y,w,h,f,r=0,e=''): return f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{r}" fill="{f}" {e}/>'
def T(d,f,e=''): return f'<path d="{d}" fill="{f}" {e}/>'
def tower():  # 300 x 330, axe x=150
    o=[]
    # ondes et lanterne
    o.append(f'<g id="ondes" fill="none" stroke="{A}" stroke-width="5" stroke-linecap="round"><path class="o1" d="M127 12a20 20 0 0 0 0 24M173 12a20 20 0 0 1 0 24"/><path class="o2" d="M113 3a38 38 0 0 0 0 42M187 3a38 38 0 0 1 0 42"/></g>')
    o.append(f'<circle cx="150" cy="24" r="17" fill="{A}" opacity=".28"/><circle id="feu" cx="150" cy="24" r="9" fill="{A}"/><circle cx="147" cy="21" r="3" fill="#fff" opacity=".85"/>')
    o.append(R(138,34,24,5,D,2)+f'<path d="M141 34V16M159 34V16" stroke="{N}" stroke-width="2.4"/>'+T('M138 16a12 9 0 0 1 24 0Z',N)+R(148.7,1,2.6,8,N,1))
    # flèche à trois pans, avec ses ardoises
    o.append(T('M143 39H157L198 108H102Z',P)+T('M143 39H147L128 108H102Z',M)+T('M153 39H157L198 108H172Z',N))
    for i,y in enumerate((52,64,76,88,99)):
        k=(y-39)/69; a=143-41*k; b=157+41*k; n=2+i*2+1; w=(b-a)/n
        o.append(f'<path d="M{a:.1f} {y}'+''.join(f'q{w/2:.2f} 5 {w:.2f} 0' for _ in range(n))+f'" fill="none" stroke="{D}" stroke-opacity=".45" stroke-width="1.5"/>')
    o.append(T('M139 96V84L150 73L161 84V96Z',N)+T('M136 86L150 71L164 86' ,'none',f'stroke="{D}" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"')+T('M145 95V87a5 5 0 0 1 10 0V95Z',A))
    # tourelles d'angle et fanions
    for m in (1,-1):
        g=T('M58 108L72 72L86 108Z',P)+T('M72 72L86 108H74Z',N)+f'<path d="M62 98q3 3 6.500 0t6.500 0 6.500 0" stroke="{D}" stroke-opacity=".5" fill="none" stroke-width="1.400"/>'+f'<path d="M72 73V56" stroke="{N}" stroke-width="2.200" stroke-linecap="round"/>'+T('M72 56C66 53 62 60 55 56V65C62 69 66 62 72 65Z',A)+R(60,108,24,16,N)+R(69.5,111,5,9,A,2.5)
        o.append(g if m>0 else f'<g transform="translate(300 0) scale(-1 1)">{g}</g>')
    # créneaux
    o.append(''.join(R(88+i*14,104,9,12,N,1) for i in range(9))+R(84,112,132,12,N)+R(84,113.5,132,2.5,C,0,'opacity=".55"'))
    # fût : deux pans, pierres, fenêtres
    o.append(T('M88 226H212L220 304H80Z',P)+T('M170 226H212L220 304H174Z',N))
    o.append(f'<path d="M87 240H213M85.500 254H214.500M84 268H216M83 282H217M81.500 294H218.500" stroke="{D}" stroke-opacity=".4" stroke-width="1.400"/>')
    br=''
    for r,(y,h) in enumerate(((226,14),(240,14),(254,14),(268,14),(282,12))):
        for x in range(96+(r%2)*11,214,22):
            br+=f'M{x} {y}v{h}'
    o.append(f'<path d="{br}" stroke="{D}" stroke-opacity=".28" stroke-width="1.300"/>')
    for x,y,w,h in ((90,241.5,17,11),(112,269.5,14,11),(178,255.500,14,11),(192,283.500,18,9.500),(96,283.500,12,9.500)): o.append(R(x,y,w,h,C,1.5,'opacity=".28"'))
    for x in (103,185):
        o.append(T(f'M{x-3} 266V247a9 9 0 0 1 18 0V266Z',D)+T(f'M{x} 264V247.500a6 6 0 0 1 12 0V264Z',A)+f'<path d="M{x+6} 241V264M{x} 253H{x+12}" stroke="{D}" stroke-width="1.600"/>'+R(x-5,265,22,3.5,C,1))
    # porte
    o.append(T('M127 304V269a23 23 0 0 1 46 0V304Z',D)+T('M132 304V270a18 18 0 0 1 36 0V304Z','#fff')+T('M136 304V271a14 14 0 0 1 28 0V304Z',O)+T('M150 257V304M143 259V304M157 259V304','none',f'stroke="#a86300" stroke-width="1.500"')+f'<circle cx="154" cy="286" r="1.900" fill="{D}"/>')
    # corniche et mâchicoulis
    o.append(R(70,216,160,9,N,2)+''.join(T(f'M{74+i*14} 225h10v3a5 5 0 0 1-10 0Z',N) for i in range(11)))
    # soubassement et marches
    o.append(R(72,302,156,9,N,2)+R(62,310,176,8,D,2)+R(122,304,56,7,PA,1)+R(116,310.500,68,7.500,L,1))
    # le grand écran
    o.append(R(40,122,220,98,D,11)+R(43,124.500,214,92,N,9)+R(51,132,198,76,P,4))
    o.append('<g id="ecran"><clipPath id="af"><rect x="56" y="137" width="108" height="50" rx="3"/></clipPath><g clip-path="url(#af)">'+R(56,137,108,50,'#fff4dc')+f'<circle cx="138" cy="153" r="9" fill="{A}"/>'+T('M56 187L84 154L104 176L120 160L148 187Z',C)+T('M84 154L93 164L86 162L80 166L76 163.500Z','#fff')+T('M56 187C78 174 96 184 116 180S150 176 164 181V187Z',M)+'</g>'+f'<circle cx="110" cy="163" r="11.500" fill="{N}"/>'+T('M106.500 157V169L117 163Z','#fff'))
    o.append(R(169,137,36,50,'#fff',3)+f'<circle cx="187" cy="155" r="12.500" fill="{L}" stroke="{N}" stroke-width="2.200"/><path d="M187 147V155L193 158.500" stroke="{N}" stroke-width="2.200" stroke-linecap="round" stroke-linejoin="round" fill="none"/>'+R(176,173,22,3,N,1.5)+R(179,179,16,3,C,1.5))
    o.append(R(210,137,34,50,C,3)+f'<circle cx="222" cy="151" r="6.500" fill="{A}"/><path d="M217 166a5.500 5.500 0 0 1 1-10.900 8 8 0 0 1 15.200 1.500A4.800 4.800 0 0 1 233 166Z" fill="#fff"/><path d="M220 171l-2 5M226 171l-2 5M232 171l-2 5" stroke="{N}" stroke-width="2" stroke-linecap="round"/>')
    o.append(R(56,192,188,12,A,3)+T('M61 196.500h4l5-3v9l-5-3h-4Z',N)+'<clipPath id="ab"><rect x="75" y="192" width="164" height="12"/></clipPath><g clip-path="url(#ab)"><g id="texte">'+''.join(R(x+k,196.500,w,3,N,1.5) for k in (0,168) for x,w in ((77,26),(107,14),(125,34),(163,20),(187,30),(221,20)))+'</g></g></g>')
    o.append(T('M54 134H120L84 208H54Z','#fff','opacity=".07"')+f'<circle cx="246" cy="212.500" r="1.800" fill="{A}"/>'+R(138,210.700,24,2.600,C,1.3))
    return ''.join(o)
def icon(x,y,s,b): return f'<g transform="translate({x} {y}) scale({s})" fill="none" stroke="{N}" stroke-width="2.300" stroke-linecap="round" stroke-linejoin="round">{b}</g>'
def contenus():  # six pictogrammes reliés à l'écran, dans le repère du logo
    w=f'<g fill="none" stroke="{C}" stroke-width="2.600" stroke-linecap="round" stroke-linejoin="round"><path d="M132 150H112V108H88M132 172H60M132 196H112V240H92M328 150H348V108H372M328 172H400M328 196H348V240H368"/></g>'
    dots=''.join(f'<circle cx="{x}" cy="{y}" r="4" fill="{A}"/>' for x,y in((112,150),(112,196),(348,150),(348,196),(96,172),(364,172)))
    ds=((66,108),(38,172),(70,240),(394,108),(422,172),(390,240)); I=[
     f'<rect x="2" y="4" width="20" height="18" rx="3"/><path d="M2 10h20M7 1.500v5M17 1.500v5"/><path d="M7 15h2M13 15h4" stroke="{O}"/>',
     f'<rect x="2" y="3" width="20" height="18" rx="3"/><path d="M3 18l6-7 4 5 3-3 6 5"/><circle cx="16" cy="8.500" r="1.800" fill="{A}" stroke="{O}"/>',
     f'<path d="M2 5h20M2 12h12M2 19h10"/><path d="M17 12.500v8l6-4z" fill="{A}" stroke="{O}"/>',
     f'<rect x="4" y="2" width="16" height="20" rx="2.500"/><path d="M8 8h8M8 12h8" /><path d="M8 16.500h5" stroke="{O}"/>',
     f'<path d="M3 9v6h4l8 5V4L7 9z"/><path d="M19 8.500a5 5 0 0 1 0 7" stroke="{O}"/>',
     f'<rect x="2" y="3" width="20" height="14" rx="2"/><path d="M8 21h8M12 17v4"/><path d="M9 10l2.300 2.300L15.500 8" stroke="{O}"/>']
    return w+dots+''.join(f'<circle cx="{x}" cy="{y}" r="22" fill="#fff" stroke="{P}" stroke-width="2.600"/>'+icon(x-12.6,y-12.6,1.05,b) for (x,y),b in zip(ds,I))

a, w = text('Sign', 60, 0); b, w2 = text('Tower', 60, w)
S = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="{}" role="img" aria-label="SignTower">{}</svg>'
def word(x, y, one, two): return f'<g transform="translate({x:.1f} {y})"><path d="{a}" fill="{one}"/><path d="{b}" fill="{two}"/></g>'
def write(name, box, body): open(name, 'w').write(S.format(box, body))

# Vertical : page de connexion et menu. Même format que les emplacements d'origine.
write('logo.svg', '0 0 460 350', f'<g transform="translate(24.500 1) scale(.893)">{contenus()}<g transform="translate(80 2)">{tower()}</g></g>' + word(230 - w2 / 2, 337, NUIT, PETROLE))
write('icone.svg', '0 0 256 256', f'<rect width="256" height="256" rx="56" fill="{PETROLE}"/><g transform="translate(38 14) scale(.9)">{simple("#fff", PETROLE)}</g>')
write('large.svg', f'0 0 {w2 + 128:.0f} 130', f'<g transform="translate(-3 2) scale(.395)">{tower()}</g>' + word(116, 88, NUIT, PETROLE))
write('large-sombre.svg', f'0 0 {w2 + 128:.0f} 130', f'<g transform="translate(4 4) scale(.5)">{simple("#fff", NUIT)}</g>' + word(116, 88, '#fff', CLAIR))
