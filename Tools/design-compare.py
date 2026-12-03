"""Compare a screenshot of the running game with the screens2 design render of the same screen.

    python Tools/design-compare.py <screen> <profile> <shot.png> <rects.json> <outDir>

  shot.png    the game at the profile's size (390 x 844 or 360 x 640 pt, any scale; resized to the render's 3x)
  rects.json  the game's element rects in frame pt, {"<layout>/<id>": [x, y, w, h], ...} (window.__coinchain.rects)
Writes <outDir>/compare-<screen>-<profile>.png (design | game | difference) and prints one JSON line:
  {"screen", "profile", "ssim", "mad", "elements", "maxErr", "maxErrId", "over2": [[id, err], ...]}
ssim: structural similarity of the two images in grey at 1 px per pt (1 = identical).
mad: mean absolute RGB difference (0-255) at 1 px per pt.
Element error: for every non-decorative element the design places (render/resolved/<screen>@<profile>.json) and the game
reports, the largest of |dx0|, |dy0|, |dx1|, |dy1| between the two rects, in pt.
"""
import json, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
S2 = os.path.join(ROOT, 'design', 'screens2')
KEY_TYPES = {'image', 'text', 'button', 'iconbutton', 'toggle', 'progress', 'badge', 'board', 'group'}


def ssim(a, b):
    a = a.astype(np.float64); b = b.astype(np.float64)
    C1, C2 = (0.01 * 255) ** 2, (0.03 * 255) ** 2
    mu_a, mu_b = ndimage.gaussian_filter(a, 1.5), ndimage.gaussian_filter(b, 1.5)
    va = ndimage.gaussian_filter(a * a, 1.5) - mu_a ** 2
    vb = ndimage.gaussian_filter(b * b, 1.5) - mu_b ** 2
    cov = ndimage.gaussian_filter(a * b, 1.5) - mu_a * mu_b
    m = ((2 * mu_a * mu_b + C1) * (2 * cov + C2)) / ((mu_a ** 2 + mu_b ** 2 + C1) * (va + vb + C2))
    return float(m.mean())


def main():
    screen, profile, shot, rects_path, out_dir = sys.argv[1:6]
    render = Image.open(os.path.join(S2, 'render', '%s@%s.png' % (screen, profile))).convert('RGB')
    game = Image.open(shot).convert('RGB').resize(render.size, Image.LANCZOS)
    W, H = render.size
    pt = (W // 3, H // 3)
    a = np.asarray(render.resize(pt, Image.LANCZOS)).astype(np.float64)
    b = np.asarray(game.resize(pt, Image.LANCZOS)).astype(np.float64)
    s = ssim(a.mean(-1), b.mean(-1))
    mad = float(np.abs(a - b).mean())
    res = json.load(open(os.path.join(S2, 'render', 'resolved', '%s@%s.json' % (screen, profile)), encoding='utf-8'))
    rects = json.load(open(rects_path, encoding='utf-8')) if os.path.exists(rects_path) else {}
    mine = {}
    for k, v in rects.items():
        i = k.split('/', 1)[-1]
        if i not in mine:
            mine[i] = v
    errs = []
    for n in res['nodes']:
        if n.get('type') not in KEY_TYPES or n.get('decor') or n.get('bleed'):
            continue
        i = n.get('id')
        if not i or '.' in i or i not in mine:
            continue
        x, y, w, h = n['rect']
        X, Y, Wm, Hm = mine[i]
        e = max(abs(X - x), abs(Y - y), abs(X + Wm - x - w), abs(Y + Hm - y - h))
        errs.append((i, round(e, 2)))
    errs.sort(key=lambda t: -t[1])
    # side by side: design | game | difference (amplified)
    d = np.clip(np.abs(np.asarray(render).astype(int) - np.asarray(game).astype(int)).mean(-1) * 3, 0, 255).astype(np.uint8)
    diff = Image.fromarray(d).convert('RGB')
    gap = 24
    sbs = Image.new('RGB', (W * 3 + gap * 2, H + 90), (245, 247, 250))
    for k, im in enumerate([render, game, diff]):
        sbs.paste(im, (k * (W + gap), 90))
    dr = ImageDraw.Draw(sbs)
    try:
        f = ImageFont.truetype(os.path.join(S2, 'fonts', 'Nunito-ExtraBold.ttf'), 44)
    except Exception:
        f = None
    dr.text((10, 18), '%s @ %s   design | game | difference x3    SSIM %.3f   mean diff %.1f   max element error %.1f pt (%s)'
            % (screen, profile, s, mad, errs[0][1] if errs else 0, errs[0][0] if errs else '-'), fill=(17, 55, 92), font=f)
    os.makedirs(out_dir, exist_ok=True)
    sbs = sbs.resize((sbs.width // 2, sbs.height // 2), Image.LANCZOS)
    sbs.save(os.path.join(out_dir, 'compare-%s-%s.png' % (screen, profile)), optimize=True)
    print(json.dumps({'screen': screen, 'profile': profile, 'ssim': round(s, 4), 'mad': round(mad, 2), 'elements': len(errs),
                      'maxErr': errs[0][1] if errs else None, 'maxErrId': errs[0][0] if errs else None,
                      'within2': sum(1 for _, e in errs if e <= 2.0),
                      'over2': [[i, e] for i, e in errs if e > 2.0][:40]}))


if __name__ == '__main__':
    main()
