// Images tirées des dessins de make.py. Usage : node images.cjs
const {chromium} = require('playwright'), fs = require('fs'), {execFileSync} = require('child_process'), os = require('os'), path = require('path');
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'marque-')), svg = f => fs.readFileSync(f, 'utf8'), img = (f, s) => `<img src="data:image/svg+xml;base64,${Buffer.from(svg(f)).toString('base64')}" style="${s}">`;
(async () => {
  const b = await chromium.launch(), p = await b.newPage();
  const shot = async (html, w, h, out, clear = true) => { await p.setViewportSize({width: w, height: h}); await p.setContent(`<body style="margin:0;width:${w}px;height:${h}px;display:grid;place-items:center;${clear ? '' : 'background:#fff'}">${html}`); await p.waitForTimeout(80); await p.screenshot({path: out, omitBackground: clear}); };
  const fit = 'width:100%;height:100%;object-fit:contain;min-width:0;min-height:0';
  await shot(img('logo.svg', fit), 600, 441, 'logo-tv.png');
  await shot(img('icone.svg', fit), 192, 192, 'icone.png');
  await shot(img('icone.svg', fit), 512, 512, 'icone-512.png');
  await shot(img('icone.svg', fit), 256, 256, 'icone-256.png');
  await shot(`<div style="width:100%;height:100%;background:#08434c;display:grid;place-items:center">${img('large-sombre.svg', 'width:280px')}</div>`, 320, 180, 'banniere.png', false);
  await shot(img('logo.svg', 'width:270px'), 300, 220, 'logo.png', false);
  await shot(`<div style="width:100%;height:100%;background:linear-gradient(160deg,#0b6b75,#071a22);display:grid;place-items:center"><div style="background:#fff;border-radius:20px;padding:18px 10px;width:240px;text-align:center">${img('logo.svg', 'width:220px')}</div></div>`, 328, 628, 'bandeau.png', false);
  await shot(img('large.svg', 'width:270px'), 300, 114, 'entete.png', false);
  // Logo animé : le feu s'allume, les ondes partent, le bandeau défile. Trois secondes, en boucle.
  const N = 60; await p.setViewportSize({width: 690, height: 525}); await p.setContent(`<style>body{margin:0}svg{display:block;width:690px;height:525px}</style>${svg('logo.svg')}`);
  for (let i = 0; i < N; i++) {
    await p.evaluate(t => {
      const wave = d => { const x = ((t * 2 - d) % 1 + 1) % 1; return x < .5 ? Math.sin(x * 2 * Math.PI) : 0; }, q = s => document.querySelector(s);
      q('.o1').style.opacity = .15 + .85 * wave(.08); q('.o2').style.opacity = .1 + .9 * wave(.22); q('#feu').setAttribute('r', 9 + 2.5 * wave(0));
      const x = t < .5 ? t * 2 : 2 - t * 2, e = x * x * (3 - 2 * x); q('#bandeau').setAttribute('width', 34 + 88 * e);
    }, i / N);
    await p.screenshot({path: `${tmp}/${String(i).padStart(3, '0')}.png`, omitBackground: true});
  }
  await b.close();
  const ff = (...a) => execFileSync('ffmpeg', ['-y', '-v', 'error', '-framerate', '20', '-i', `${tmp}/%03d.png`, ...a]);
  execFileSync('python3', ['-I', '-c', `import sys,glob
from PIL import Image
f=[Image.open(x) for x in sorted(glob.glob(sys.argv[1]+'/*.png'))]
f[0].save('logo.webp',save_all=True,append_images=f[1:],duration=50,loop=0,quality=82,method=4)
i=Image.open('icone-256.png'); i.save('favicon.ico',sizes=[(s,s) for s in (16,24,32,48,64,128,256)])
for n in ('bandeau','entete'): Image.open(n+'.png').convert('RGB').save(n+'.bmp')`, tmp]);
  ff('-filter_complex', 'color=white:s=460x350:r=20[b];[0]scale=460:350[l];[b][l]overlay=shortest=1,split[x][y];[x]palettegen=stats_mode=diff[p];[y][p]paletteuse=dither=none', 'logo.gif');
  for (const f of ['icone-256.png', 'bandeau.png', 'entete.png']) fs.unlinkSync(f);
})();
