"""Stack the tall and compact side-by-sides of one screen into compare-<screen>.png (used by webgl-check's design phase)."""
import sys
from PIL import Image

a, b = Image.open(sys.argv[1]), Image.open(sys.argv[2])
o = Image.new('RGB', (max(a.width, b.width), a.height + b.height + 12), (245, 247, 250))
o.paste(a, (0, 0))
o.paste(b, (0, a.height + 12))
o.save(sys.argv[3], optimize=True)
