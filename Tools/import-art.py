"""Import the design's raster art and layout data into the Unity project.

    python Tools/import-art.py            # from the repo root (or anywhere)

What it does (raster only, nothing is drawn):
  * reads Tools/art-sources.json: the screens2 sprite registry plus the overrides (gen12 components, jar, backgrounds,
    room wishes, coin flip/spin strips, map tiles),
  * prepares each sprite (kit sprites: baked grey shadow removed and trimmed with design/screens2/tools/prep_sprites.py's
    own functions), measures body, 9-slice border and face, downscales to a sensible size for a 3x phone, collapses
    uniform 9-slice middles, and packs everything into a few 2048 px atlas pages,
  * makes one soft shadow sprite per (sprite, elevation token) the screens use (blurred alpha, as screens2 renders it),
  * writes full-screen backgrounds as their own textures (home ceiling cropped; map tiles get their path centre line),
  * copies tokens.json and the layout files, and Nunito with its licence,
  * writes Unity/Assets/Art/Resources/CoinChainUI/ui.json (the manifest the game reads).
Re-running after a sprite is regenerated restyles the game on the next Unity build (Builder re-imports the folder).
"""
import fnmatch, glob, json, math, os, shutil, sys
import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DESIGN = os.path.join(ROOT, 'design')
OUT = os.path.join(ROOT, 'Unity', 'Assets', 'Art', 'Resources', 'CoinChainUI')
FONT_OUT = os.path.join(ROOT, 'Unity', 'Assets', 'Art', 'Fonts')
sys.path.insert(0, os.path.join(DESIGN, 'screens2', 'tools'))
import prep_sprites as prep  # noqa: E402  (strip_shadow, trim, measure)

SRC = json.load(open(os.path.join(ROOT, 'Tools', 'art-sources.json'), encoding='utf-8'))
REG = json.load(open(os.path.join(ROOT, SRC['registry']), encoding='utf-8'))
TOK = json.load(open(os.path.join(ROOT, SRC['tokens']), encoding='utf-8'))

# label face insets screens2/tools/render.py uses where the registry cannot see a face (source px, relative to the body)
FACE_OVERRIDE = {
    'btn_white': [13, 12, 13, 30], 'btn_white_pressed': [13, 12, 13, 20],
    'toast': [12, 12, 12, 12], 'bubble': [12, 10, 12, 50],
    'coach_bubble': [12, 10, 12, 60], 'tab_yellow': [8, 6, 8, 8], 'tab_coral': [8, 6, 8, 8],
    'note': [8, 8, 8, 8], 'note_big': [10, 30, 10, 10], 'price_tag': [10, 40, 10, 10],
    'tag_body': [8, 6, 8, 8], 'segmented': [12, 12, 12, 12],
}


def rel(p):
    return os.path.relpath(p, ROOT).replace('\\', '/')


def spec_for(sid):
    for k, v in SRC['sprites'].items():
        if k == sid:
            return v
    for k, v in SRC['sprites'].items():
        if '*' in k and fnmatch.fnmatch(sid, k):
            return v
    return {}


def measure_frame(a):
    """face insets of an enamel frame: from the body edge to the first near-white pixel, along the middle row/column"""
    al = a[..., 3]
    ys, xs = np.nonzero(al > 128)
    x0, y0, x1, y1 = xs.min(), ys.min(), xs.max() + 1, ys.max() + 1
    my, mx = (y0 + y1) // 2, (x0 + x1) // 2

    def scan(line):
        rgb = line[:, :3].astype(int)
        white = (rgb.min(1) > 232)
        seen_colour = False
        for i in range(len(rgb)):
            if not white[i]:
                seen_colour = True
            elif seen_colour and white[i:i + 4].all():
                return i
        return 0
    l = scan(a[my, x0:x1])
    r = scan(a[my, x0:x1][::-1])
    t = scan(a[y0:y1, mx])
    b = scan(a[y0:y1, mx][::-1])
    return [int(l), int(t), int(r), int(b)]


def measure_rim(a):
    """face inside a white outer rim (pills): rim thickness on each side along the middle row/column"""
    al = a[..., 3]
    ys, xs = np.nonzero(al > 128)
    x0, y0, x1, y1 = xs.min(), ys.min(), xs.max() + 1, ys.max() + 1
    my, mx = (y0 + y1) // 2, (x0 + x1) // 2

    def scan(line):
        rgb = line[:, :3].astype(int)
        for i in range(len(rgb)):
            if rgb[i].min() < 200 and (rgb[i].max() - rgb[i].min()) > 40:
                return i
        return 0
    return [int(scan(a[my, x0:x1])), int(scan(a[y0:y1, mx])), int(scan(a[my, x0:x1][::-1])), int(scan(a[y0:y1, mx][::-1]))]


def grade(a, g):
    """colour correction from art-sources: desat = share pulled to grey, warm = r/b tilt kept after (nickel: grey metal)"""
    if not g:
        return a
    a = a.astype(np.float32)
    rgb = a[..., :3]
    grey = rgb.mean(-1, keepdims=True)
    d = g.get('desat', 0)
    rgb = rgb * (1 - d) + grey * d
    w = g.get('warm', 0)
    rgb[..., 0] *= 1 + w
    rgb[..., 2] *= 1 - w
    rgb *= g.get('gain', 1.0)
    if g.get('mul'):                      # multiply tint [r, g, b] in 0..1 (the IOU goal icon matches the board slip's tint)
        rgb *= np.array(g['mul'], np.float32)
    a[..., :3] = np.clip(rgb, 0, 255)
    return a.astype(np.uint8)


def body_of(a):
    ys, xs = np.nonzero(a[..., 3] > 128)
    if not len(xs):
        return [0, 0, a.shape[1], a.shape[0]]
    return [int(xs.min()), int(ys.min()), int(xs.max() + 1), int(ys.max() + 1)]


def resize(a, f):
    if abs(f - 1) < 1e-6:
        return a
    im = Image.fromarray(a)
    # premultiplied resize so edges do not pick up dark fringes
    arr = a.astype(np.float32)
    arr[..., :3] *= arr[..., 3:4] / 255.0
    w, h = max(1, int(round(a.shape[1] * f))), max(1, int(round(a.shape[0] * f)))
    ch = [np.asarray(Image.fromarray(arr[..., i]).resize((w, h), Image.LANCZOS)) for i in range(4)]
    out = np.dstack(ch)
    al = np.clip(out[..., 3], 0, 255)
    rgb = np.where(al[..., None] > 0.5, out[..., :3] * 255.0 / np.maximum(al[..., None], 1e-3), 0)
    return np.dstack([np.clip(rgb, 0, 255), al]).astype(np.uint8)


def collapse_middle(a, border, keep, n=6, mid_at=0.5):
    """the stretched middle of a 9-slice sprite is drawn stretched anyway: keep n px of it (from its centre), so frames
    and buttons cost their corners only. keep=True for sprites with detail in the middle (the nav bar's dividers)."""
    h, w = a.shape[:2]
    l, t, r, b = border
    if keep:
        return a
    out = a
    if w - l - r > n + 2 and l > 0 and r > 0:
        c = int(l + (w - l - r) * mid_at)
        c = min(max(c, l + n // 2), w - r - n + n // 2)
        out = np.concatenate([a[:, :l], a[:, c - n // 2:c - n // 2 + n], a[:, w - r:]], axis=1)
    if h - t - b > n + 2 and t > 0 and b > 0:
        c = (t + h - b) // 2
        out = np.concatenate([out[:t], out[c - n // 2:c - n // 2 + n], out[h - b:]], axis=0)
    return out


class Sprite:
    def __init__(self, sid, a, kind, body, border=None, face=None, k=None, extra=None):
        self.sid, self.a, self.kind, self.body, self.border, self.face, self.k = sid, a, kind, body, border, face, k
        self.extra = extra or {}


def load_rgba(path):
    return np.asarray(Image.open(path).convert('RGBA')).copy()


def make_sprite(sid):
    """registry sprite, optionally replaced or tuned by art-sources.json"""
    sp = spec_for(sid)
    if sp is None:
        return None
    reg = REG.get(sid)
    if sp.get('file'):
        a = grade(load_rgba(os.path.join(ROOT, sp['file'])), sp.get('grade'))
        prep_mode = sp.get('prep', 'kit')
        if prep_mode in ('kit', 'paper'):
            a = prep.strip_shadow(a, prep_mode == 'paper', 0.12)
            a = prep.trim(a)
        kind = sp.get('kind', 'plain')
        border = None
        face = [0, 0, 0, 0]
        if isinstance(sp.get('face'), list):
            face = sp['face']
        elif sp.get('face') == 'frame':
            face = measure_frame(a)
        elif sp.get('face') == 'rim':
            face = measure_rim(a)
        body = body_of(a)
        if kind == 'nine':
            if sp.get('border'):
                border = list(sp['border'])
            else:
                m = prep.measure(a)
                bw, bh = body[2] - body[0], body[3] - body[1]
                bd = int(min(max(m['radius'], max(face)) + m['rim'] + 8, bh // 2 - 2, bw // 2 - 2))
                h, w = a.shape[:2]
                border = [bd + body[0], bd + body[1], bd + (w - body[2]), bd + (h - body[3])]
                if face and max(face) > 0:
                    border = [max(border[0], face[0] + body[0] + 6), max(border[1], face[1] + body[1] + 6),
                              max(border[2], face[2] + (w - body[2]) + 6), max(border[3], face[3] + (h - body[3]) + 6)]
                    border = [min(border[0], w // 2 - 2), min(border[1], h // 2 - 2), min(border[2], w // 2 - 2), min(border[3], h // 2 - 2)]
            if sp.get('border_left_frac'):
                border[0] = int(a.shape[1] * sp['border_left_frac'])
        src = sp['file']
    else:
        if reg is None:
            print('  ! unknown sprite id', sid)
            return None
        a = grade(load_rgba(os.path.join(DESIGN, reg['file'])), sp.get('grade'))
        kind = reg['kind']
        body = list(reg['body'])
        border = list(reg['border']) if reg.get('border') else None
        face = list(FACE_OVERRIDE.get(sid, reg.get('face', [0, 0, 0, 0])))
        src = 'design/' + reg['file']
    # downscale to the largest size the game shows (3x)
    mx = sp.get('max')
    f = 1.0
    if mx and max(a.shape[:2]) > mx:
        f = mx / max(a.shape[:2])
        a = resize(a, f)
        body = [int(round(v * f)) for v in body]
        if border:
            border = [max(1, int(round(v * f))) for v in border]
        face = [int(round(v * f)) for v in face]
    if kind == 'nine' and border:
        h0, w0 = a.shape[:2]
        a2 = collapse_middle(a, border, sp.get('keep_middle', False), 6, sp.get('mid_at', 0.5))
        if a2.shape != a.shape:
            dw, dh = w0 - a2.shape[1], h0 - a2.shape[0]
            body = [body[0], body[1], body[2] - dw, body[3] - dh]
            a = a2
    k = sp.get('k')
    if sp.get('face_pt') and max(face) > 0:
        k = sp['face_pt'] * TOK['scale'] / max(1, min(face[0], face[2]))
    s = Sprite(sid, a, kind, body, border, face, k)
    s.extra['src'] = src
    if sp.get('file') and reg is not None and kind == 'plain':
        # the layouts were measured with the registry's sprite: keep its aspect for geometry (the new art is fitted inside)
        rb = reg['body']
        s.extra['dasp'] = round((rb[2] - rb[0]) / max(1, rb[3] - rb[1]), 4)
    s.extra['scale'] = f
    if sp.get('layout_face_pt'):
        s.extra['lface'] = sp['layout_face_pt']
    if sp.get('handle'):
        s.extra['handle'] = True
    return s


# ---------------------------------------------------------------- shadows (elevation tokens)

def shadow_sprite(s, elev, pt):
    e = TOK['elevation'][elev]
    bh = s.body[3] - s.body[1]
    pt_per_px = pt / max(1, bh)
    sigma = (e['blur'] / 2.0) / pt_per_px            # render.py: GaussianBlur(blur * S / 2) at S px per pt
    pad = int(math.ceil(sigma * 3)) + 2
    al = s.a[..., 3].astype(np.float32)
    big = np.pad(al, pad)
    bl = ndimage.gaussian_filter(big, sigma) * e['opacity']
    out = np.zeros(big.shape + (4,), np.uint8)
    out[..., :3] = 255
    out[..., 3] = np.clip(bl, 0, 255).astype(np.uint8)
    border = None
    if s.kind == 'nine' and s.border:
        border = [b + pad for b in s.border]
        out = collapse_middle(out, border, False, 8)
    # a blur needs no detail: store it at a quarter of the size (the engine scales it back by 'ds')
    ds = 0.25
    H0, W0 = out.shape[:2]
    small = np.asarray(Image.fromarray(out).resize((max(4, int(round(W0 * ds))), max(4, int(round(H0 * ds)))), Image.BILINEAR)).copy()
    small[..., :3] = 255
    dsx, dsy = small.shape[1] / W0, small.shape[0] / H0
    sh = Sprite(s.sid + '__' + elev, small, s.kind, [0, 0, small.shape[1], small.shape[0]],
                [max(1, int(round(border[0] * dsx))), max(1, int(round(border[1] * dsy))), max(1, int(round(border[2] * dsx))),
                 max(1, int(round(border[3] * dsy)))] if border else None, [0, 0, 0, 0], s.k)
    sh.extra = {'pad': pad, 'of': s.sid, 'elev': elev, 'ds': round(dsy, 5)}
    return sh


# ---------------------------------------------------------------- atlas packing

def pack(sprites, page, pad):
    items = sorted(sprites, key=lambda s: (-s.a.shape[0], -s.a.shape[1]))
    pages = []

    def new_page():
        pages.append({'img': np.zeros((page, page, 4), np.uint8), 'x': 0, 'y': 0, 'row': 0, 'used': 0})
        return pages[-1]
    cur = new_page()
    placed = {}
    for s in items:
        h, w = s.a.shape[:2]
        W, H = w + 2 * pad, h + 2 * pad
        if W > page or H > page:
            raise SystemExit('sprite too big for an atlas page: %s %s' % (s.sid, s.a.shape))
        done = False
        for pi, p in enumerate(pages):
            if p['x'] + W > page:
                p['x'] = 0
                p['y'] += p['row']
                p['row'] = 0
            if p['y'] + H <= page:
                x, y = p['x'] + pad, p['y'] + pad
                p['img'][y:y + h, x:x + w] = s.a
                # extrude edges into the padding (no bleed with bilinear filtering)
                p['img'][y - pad:y, x:x + w] = s.a[:1]
                p['img'][y + h:y + h + pad, x:x + w] = s.a[-1:]
                p['img'][y - pad:y + h + pad, x - pad:x] = p['img'][y - pad:y + h + pad, x:x + 1]
                p['img'][y - pad:y + h + pad, x + w:x + w + pad] = p['img'][y - pad:y + h + pad, x + w - 1:x + w]
                p['x'] += W
                p['row'] = max(p['row'], H)
                p['used'] += W * H
                placed[s.sid] = (pi, x, y, w, h)
                done = True
                break
        if not done:
            p = new_page()
            x, y = pad, pad
            p['img'][y:y + h, x:x + w] = s.a
            p['x'], p['row'], p['used'] = W, H, W * H
            placed[s.sid] = (len(pages) - 1, x, y, w, h)
    # trim each page to its used height, rounded up to 48 px (ASTC 6x6 / 8x8 blocks; no power of two needed on WebGL 2)
    out = []
    for p in pages:
        used_h = p['y'] + p['row']
        hh = int(math.ceil(max(48, used_h) / 48.0) * 48)
        out.append(p['img'][:min(page, hh)])
    return out, placed


# ---------------------------------------------------------------- backgrounds, places, map

def background(bid, spec):
    im = Image.open(os.path.join(ROOT, spec['file'])).convert('RGB')
    W, H = im.size
    crop = int(round(H * spec.get('crop_top', 0)))
    cropb = int(round(H * spec.get('crop_bottom', 0)))
    if crop or cropb:
        im = im.crop((0, crop, W, H - cropb))
    bt = spec.get('blur_top')
    if bt and bt[1] > 0:
        band = int(im.height * bt[0])
        top = im.crop((0, 0, im.width, band + 40)).filter(ImageFilter.GaussianBlur(bt[1]))
        mask = Image.new('L', top.size, 255)
        ramp = np.ones((top.height, top.width), np.float32)
        ramp[band:] = np.linspace(1, 0, top.height - band)[:, None]
        mask = Image.fromarray((ramp * 255).astype(np.uint8))
        im.paste(top, (0, 0), mask)
    mw, mh = SRC.get('background_max', [1179, 2556])
    f = min(1.0, mw / im.width, mh / im.height)
    if f < 1:
        im = im.resize((int(im.width * f), int(im.height * f)), Image.LANCZOS)
    for old in (os.path.join(OUT, bid + '.png'), os.path.join(OUT, bid + '.bytes')):
        if os.path.exists(old):
            os.remove(old)
    # JPEG bytes, decoded on first use (Texture2D.LoadImage): a fraction of the download of a GPU-compressed texture
    im.save(os.path.join(OUT, bid + '.bytes'), 'JPEG', quality=SRC.get('background_quality', 86), optimize=True, progressive=False)
    info = {'w': im.width, 'h': im.height, 'crop_top': crop / H, 'src': spec['file']}
    if spec.get('path_json'):
        # the art's own road centre line (points top to bottom, tile px): x / width at 64 evenly spaced rows
        pj = json.load(open(os.path.join(ROOT, spec['path_json'])))
        pts = np.array(pj['points'], dtype=np.float64)
        Wp, Hp = pj['size']
        ys = [(i + 0.5) * Hp / 64 for i in range(64)]
        info['path'] = [round(float(np.interp(y, pts[:, 1], pts[:, 0])) / Wp, 4) for y in ys]
    elif spec.get('path'):
        info['path'] = path_centre(np.asarray(im).astype(int))
    if not bid.startswith('bg_map') and bid != 'bg_play':
        info['busy'] = busy_map(im)
    return info


def busy_map(im, cols=24, rows=52):
    """how busy the art is (furniture, frames, plants) per cell, 0 = plain wall or floor .. 9 = busy: the wish tag is
    placed where it covers the least (round 3). Local luminance spread plus edge energy, rows of digits top to bottom."""
    g = np.asarray(im.convert('L').resize((cols * 8, rows * 8), Image.BILINEAR)).astype(np.float32)
    gx = np.abs(ndimage.sobel(g, 1)); gy = np.abs(ndimage.sobel(g, 0))
    e = (gx + gy).reshape(rows, 8, cols, 8).mean((1, 3))
    sd = g.reshape(rows, 8, cols, 8).std((1, 3))
    v = e / 40.0 + sd / 18.0
    v = np.clip(v / max(1e-6, np.percentile(v, 95)) * 9, 0, 9)
    return [''.join(str(int(round(x))) for x in row) for row in v]


def path_centre(a):
    """centre line of the pale stone path, as x / width at 64 evenly spaced rows (top to bottom)"""
    H, W, _ = a.shape
    ref = np.array([246, 210, 185])
    m = np.abs(a - ref).sum(-1) < 75
    m = ndimage.binary_opening(m, iterations=3)
    lab, n = ndimage.label(m)
    c = lab[H // 2, W // 2]
    if c == 0:
        sizes = ndimage.sum(m, lab, range(1, n + 1))
        c = 1 + int(np.argmax(sizes))
    P = ndimage.binary_closing(lab == c, iterations=8)
    cx = np.full(H, np.nan)
    for y in range(H):
        xs = np.nonzero(P[y])[0]
        if len(xs):
            cx[y] = (xs.min() + xs.max()) / 2
    idx = np.arange(H)
    ok = ~np.isnan(cx)
    cx = np.interp(idx, idx[ok], cx[ok])
    cx = ndimage.gaussian_filter1d(cx, H / 40)
    return [round(float(cx[int((i + 0.5) * H / 64)]) / W, 4) for i in range(64)]


def wish_sprites(places, bg_info, sprites):
    out = []
    for pl in places:
        bgi = bg_info[pl['bg']]
        src_w, src_h = pl.get('src_size', [None, None])
        orig = Image.open(os.path.join(ROOT, SRC['backgrounds'][pl['bg']]['file'])).size
        OW, OH = orig
        crop_px = bgi['crop_top'] * OH
        crop_b = SRC['backgrounds'][pl['bg']].get('crop_bottom', 0) * OH
        if src_w:
            sc = OH / src_h
            offx = (src_w * sc - OW) / 2
        else:
            sc, offx = 1.0, 0.0
        items = {}
        for iid, parts in pl['items'].items():
            if parts is None:
                items[iid] = None
                continue
            plist = []
            for pi, p in enumerate(parts):
                sid = 'wish_%s' % iid + ('' if pi == 0 else '_%d' % pi)
                a = load_rgba(os.path.join(ROOT, p['file']))
                a = prep.trim(a, 1)
                body = body_of(a)
                bw, bh = body[2] - body[0], body[3] - body[1]
                mx = SRC.get('wish_max', 420)
                if max(a.shape[:2]) > mx:
                    f = mx / max(a.shape[:2])
                    a = resize(a, f)
                    body = body_of(a)
                    bw, bh = body[2] - body[0], body[3] - body[1]
                sprites.append(Sprite(sid, a, 'plain', body, None, [0, 0, 0, 0]))
                x = p['x'] * sc - offx
                y = p['y'] * sc - crop_px
                h = p['h'] * sc
                plist.append({'sprite': sid, 'nx': round(x / OW, 4), 'ny': round(y / (OH - crop_px - crop_b), 4),
                              'nh': round(h / (OH - crop_px - crop_b), 4), 'nw': round(h * bw / bh / OW, 4)})
                if pi == 0 and p.get('thumb'):
                    # the Wish List / tag thumbnail when the room piece is a scene layer (gen14 canoe)
                    t = prep.trim(load_rgba(os.path.join(ROOT, p['thumb'])), 1)
                    if max(t.shape[:2]) > mx:
                        t = resize(t, mx / max(t.shape[:2]))
                    sprites.append(Sprite('wish_%s__thumb' % iid, t, 'plain', body_of(t), None, [0, 0, 0, 0]))
            items[iid] = plist
        entry = {'room': pl['room'], 'bg': pl['bg'], 'items': items}
        if pl.get('zoom'):
            entry['zoom'] = pl['zoom']
        out.append(entry)
    return out


def coin_frames(sprites):
    cfg = SRC['coins']
    cell = cfg['cell_px']
    anims = {}
    for v, key in cfg['values'].items():
        for kind in ('flip', 'spin'):
            p = os.path.join(ROOT, cfg[kind].format(k=key))
            meta = json.load(open(p.replace('_strip.png', '.json')))
            strip = grade(load_rgba(p), spec_for('coin_' + key).get('grade'))
            f = cell / meta['pixels_per_cell']
            ids, ms = [], []
            for fr in meta['frames']:
                a = strip[fr['y']:fr['y'] + fr['h'], fr['x']:fr['x'] + fr['w']]
                a = resize(a, f)
                sid = 'coin_%s_%s_%02d' % (key, kind, fr['frame'])
                sprites.append(Sprite(sid, a, 'plain', [0, 0, a.shape[1], a.shape[0]], None, [0, 0, 0, 0]))
                ids.append(sid)
                ms.append(fr['ms'])
            anims['coin_%s_%s' % (key, kind)] = {'frames': ids, 'ms': ms, 'canvas_cells': meta['frame_size'][0] / meta['pixels_per_cell'],
                                                 'loop': bool(meta.get('loop', kind == 'spin'))}
    return anims


# ---------------------------------------------------------------- main

def main():
    os.makedirs(OUT, exist_ok=True)
    # sprite ids: every id the layouts reference, the include list, and every override that names a file
    ids = set()
    for f in glob.glob(os.path.join(ROOT, SRC['layouts'], '*.json')):
        txt = open(f, encoding='utf-8').read()
        import re
        ids.update(re.findall(r'"sprite":\s*"([a-z_0-9]+)"', txt))
    for inc in SRC['include']:
        if '*' in inc:
            ids.update(k for k in REG if fnmatch.fnmatch(k, inc))
        else:
            ids.add(inc)
    for k, v in SRC['sprites'].items():
        if '*' not in k and v is not None and (v.get('file') or k in REG):
            ids.add(k)
    for b in SRC['backgrounds']:
        ids.discard(b)
    ids.discard('bg_play'); ids.discard('bg_home'); ids.discard('bg_map')
    ids = {i for i in ids if not i.startswith('wish_')}       # room wishes come from 'places'
    sprites, meta = [], {}
    for sid in sorted(ids):
        s = make_sprite(sid)
        if s is None:
            continue
        sprites.append(s)
    # shadows
    shadows = []
    for s in list(sprites):
        sp = spec_for(s.sid)
        for key in ('shadow', 'shadow2'):
            if sp.get(key):
                shadows.append(shadow_sprite(s, sp[key]['elev'], sp[key]['pt']))
    sprites += shadows
    # backgrounds
    bg_info = {}
    for bid, spec in SRC['backgrounds'].items():
        if bid.startswith('_'):
            continue
        bg_info[bid] = background(bid, spec)
        print('  background', bid, bg_info[bid]['w'], 'x', bg_info[bid]['h'])
    places = wish_sprites(SRC['places'], bg_info, sprites)
    anims = coin_frames(sprites)
    # pack
    pages, placed = pack(sprites, SRC['atlas']['page'], SRC['atlas']['pad'])
    for old in glob.glob(os.path.join(OUT, 'atlas_*.png')):
        os.remove(old)
        if os.path.exists(old + '.meta'):
            os.remove(old + '.meta')
    for i, p in enumerate(pages):
        Image.fromarray(p).save(os.path.join(OUT, 'atlas_%d.png' % i), optimize=True)
    for s in sprites:
        pi, x, y, w, h = placed[s.sid]
        m = {'page': pi, 'rect': [x, y, w, h], 'kind': s.kind, 'body': s.body}
        if s.border:
            m['border'] = s.border
        if s.face and any(s.face):
            m['face'] = s.face
        if s.k:
            m['k'] = round(s.k, 5)
        for key in ('pad', 'of', 'elev', 'handle', 'ds', 'dasp', 'lface'):
            if key in s.extra:
                m[key] = s.extra[key]
        meta[s.sid] = m
    manifest = {
        'generated_by': 'Tools/import-art.py',
        'pages': ['atlas_%d' % i for i in range(len(pages))],
        'page_sizes': [[p.shape[1], p.shape[0]] for p in pages],
        'sprites': meta,
        'backgrounds': bg_info,
        'places': places,
        'map': {k: v for k, v in SRC['map'].items() if not k.startswith('_')},
        'coins': {'diameter': SRC['coins']['diameter'], 'anims': anims},
        'sources': {s.sid: s.extra.get('src') for s in sprites if s.extra.get('src')},
    }
    with open(os.path.join(OUT, 'ui.json'), 'w', encoding='utf-8') as f:
        json.dump(manifest, f, indent=1, ensure_ascii=False)
    # tokens + layouts
    shutil.copyfile(os.path.join(ROOT, SRC['tokens']), os.path.join(OUT, 'tokens.json'))
    lo = os.path.join(OUT, 'layout')
    os.makedirs(lo, exist_ok=True)
    for f in glob.glob(os.path.join(lo, '*.json')):
        os.remove(f)
    for f in glob.glob(os.path.join(ROOT, SRC['layouts'], '*.json')):
        shutil.copyfile(f, os.path.join(lo, os.path.basename(f)))
    # fonts (Nunito only)
    fd = SRC['fonts']
    os.makedirs(FONT_OUT, exist_ok=True)
    for f in fd['files'] + [fd['licence']]:
        shutil.copyfile(os.path.join(ROOT, fd['dir'], f), os.path.join(FONT_OUT, f))
    total = sum(p.shape[0] * p.shape[1] for p in pages)
    print('sprites %d (shadows %d), atlas pages %s, %.1f Mpx; backgrounds %d; places %d; coin anims %d'
          % (len(sprites), len(shadows), [list(p.shape[:2]) for p in pages], total / 1e6, len(bg_info), len(places), len(anims)))
    print('wrote', rel(OUT))


if __name__ == '__main__':
    main()
