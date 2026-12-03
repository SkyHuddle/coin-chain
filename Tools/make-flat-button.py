"""Round 2: the secondary (white) button without a lip: white face, 2 pt sky-blue rim all round; the engine adds one soft
shadow from the 'control' elevation. Same size and corner radius as the screens2 btn_white (412 x 177 px, radius 58 px;
shown 52 pt tall at 3x, so the 7 px rim is 2 pt). Writes Tools/art-generated/btn_flat.png and btn_flat_pressed.png.

    python Tools/make-flat-button.py
"""
import os

from PIL import Image, ImageDraw

W, H, R, RIM, SS = 412, 177, 58, 7, 4
SKY = (42, 158, 219, 255)
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'art-generated')


def button(face):
    big = Image.new('RGBA', (W * SS, H * SS), (0, 0, 0, 0))
    d = ImageDraw.Draw(big)
    d.rounded_rectangle([0, 0, W * SS - 1, H * SS - 1], R * SS, fill=SKY)
    d.rounded_rectangle([RIM * SS, RIM * SS, (W - RIM) * SS - 1, (H - RIM) * SS - 1], (R - RIM) * SS, fill=face)
    return big.resize((W, H), Image.LANCZOS)


if __name__ == '__main__':
    os.makedirs(OUT, exist_ok=True)
    button((255, 255, 255, 255)).save(os.path.join(OUT, 'btn_flat.png'))
    button((226, 241, 251, 255)).save(os.path.join(OUT, 'btn_flat_pressed.png'))
    print('wrote', OUT)
