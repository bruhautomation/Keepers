"""Draws a folder of made-up "camera" photos for the tests: python make_photos.py <folder> [count]

Each has a date, exposure and an embedded thumbnail like a real camera file. Some are blurred by different amounts,
one is nearly black and one is stored sideways, so every check has something to find."""
import io, math, os, random, sys
from datetime import datetime, timedelta
from PIL import Image, ImageDraw, ImageFilter
from PIL.TiffImagePlugin import IFDRational

out, count = sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 38
os.makedirs(out, exist_ok=True)
W, H = 3000, 2000
start = datetime(2026, 5, 2, 9, 30)

def scene(n):
    r = random.Random(n // 3)          # three frames of each scene, like a short burst
    j = random.Random(1000 + n)
    im = Image.new("RGB", (W, H)); d = ImageDraw.Draw(im)
    top, low = [tuple(r.randint(60, 220) for _ in range(3)) for _ in range(2)]
    for y in range(H):
        k = y / H; d.line([(0, y), (W, y)], fill=tuple(int(a + (b - a) * k) for a, b in zip(top, low)))
    dx = j.randint(-60, 60)
    for layer in range(4):
        base, amp, f = H * (.45 + layer * .13), r.randint(60, 220), r.uniform(1, 4); c = tuple(int(v * (.7 - layer * .13)) for v in low)
        d.polygon([(0, H)] + [(x, base + amp * math.sin(f * (x + dx) / 500 + layer) + 25 * math.sin(x / 37 + layer)) for x in range(0, W + 1, 6)] + [(W, H)], fill=c)
    for _ in range(260):
        x, y, s = r.randint(0, W) + dx, r.randint(H // 3, H), r.randint(6, 60); c = tuple(r.randint(0, 255) for _ in range(3))
        d.ellipse([x, y, x + s, y + s * 1.4], fill=c, outline=(10, 10, 10), width=2)
    return im

for n in range(count):
    im = scene(n)
    if n % 6 == 5: im = im.filter(ImageFilter.GaussianBlur([1, 1.3, 1.6, 2, 3, 5, 8][n // 6 % 7]))
    if n == count - 3: im = im.point(lambda v: v // 14)
    ex = Image.Exif(); turn = n == 7
    if turn: im = im.crop((800, 0, 2133, 2000)).rotate(90, expand=True); ex[0x112] = 6
    ex[0x10F] = "Test"; ex[0x110] = "Drawn"
    e = ex.get_ifd(0x8769); e[0x9003] = (start + timedelta(seconds=47 * n + (n % 3))).strftime("%Y:%m:%d %H:%M:%S"); e[0x829A] = IFDRational(1, 250 + 50 * (n % 5)); e[0x829D] = IFDRational(56, 10); e[0x8827] = 100 * (1 + n % 8)
    im.save(os.path.join(out, "DSC%05d.JPG" % (4001 + n)), quality=90, exif=ex)
print(count, "photos in", out)
