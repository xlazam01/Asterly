"""Draws the Asterly program icon (#337) from one set of shapes.

Writes src/Planner.App/Assets/asterly.svg (the source), src/Planner.App/Assets/asterly.ico (16, 24, 32, 48, 64, 256 px)
and, with --preview <folder>, a PNG of every size plus a sheet on a dark and a light taskbar.

    python tools/icon/make-icon.py [--preview <folder>]

Needs Pillow. The shapes live on a 256-unit square; each size is drawn 16 times larger and scaled down, so the
small sizes stay sharp without hand-drawn pixels.
"""
import argparse
import math
import sys
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT / "src" / "Planner.App" / "Assets"

NAVY = "#0D1524"      # the window colour of the dark look
RIM = "#3B4B6A"       # keeps the tile's edge visible on a dark taskbar
MOON = "#F3E7C9"      # warm pale, the Moon
STAR = "#FFFFFF"

TILE = (8, 8, 248, 248)
TILE_RADIUS = 56
RIM_WIDTH = 8
MOON_OUTER = (116, 142, 80)   # centre x, centre y, radius
MOON_CUT = (152, 112, 66)
STAR_CENTRE = (186, 70)
STAR_ARM = 34
STAR_WAIST = 8

SIZES = [16, 24, 32, 48, 64, 256]


def star_points(cx, cy, arm, waist):
    pts = []
    for i in range(8):
        angle = math.pi / 2 * (i // 2) + (math.pi / 4 if i % 2 else 0) - math.pi / 2
        r = arm if i % 2 == 0 else waist
        pts.append((cx + r * math.cos(angle), cy + r * math.sin(angle)))
    return pts


def circle_intersections(a, b):
    (x0, y0, r0), (x1, y1, r1) = a, b
    d = math.hypot(x1 - x0, y1 - y0)
    l = (r0 * r0 - r1 * r1 + d * d) / (2 * d)
    h = math.sqrt(r0 * r0 - l * l)
    mx, my = x0 + l * (x1 - x0) / d, y0 + l * (y1 - y0) / d
    return ((mx + h * (y1 - y0) / d, my - h * (x1 - x0) / d), (mx - h * (y1 - y0) / d, my + h * (x1 - x0) / d))


def write_svg(path):
    p1, p2 = circle_intersections(MOON_OUTER, MOON_CUT)
    ro, rc = MOON_OUTER[2], MOON_CUT[2]
    # From p1 the long way round the outer circle to p2, then back along the cut circle's near side.
    crescent = (f"M {p1[0]:.2f} {p1[1]:.2f} A {ro} {ro} 0 1 0 {p2[0]:.2f} {p2[1]:.2f} "
                f"A {rc} {rc} 0 0 1 {p1[0]:.2f} {p1[1]:.2f} Z")
    star = " ".join(f"{x:.2f},{y:.2f}" for x, y in star_points(*STAR_CENTRE, STAR_ARM, STAR_WAIST))
    x0, y0, x1, y1 = TILE
    inset = RIM_WIDTH / 2
    svg = f"""<?xml version="1.0" encoding="UTF-8"?>
<!-- The Asterly program icon (#337): a crescent Moon and a star on the dark look's navy. Drawn by tools/icon/make-icon.py; edit the shapes there. -->
<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256">
  <rect x="{x0 + inset}" y="{y0 + inset}" width="{x1 - x0 - RIM_WIDTH}" height="{y1 - y0 - RIM_WIDTH}" rx="{TILE_RADIUS - inset}"
        fill="{NAVY}" stroke="{RIM}" stroke-width="{RIM_WIDTH}" />
  <path d="{crescent}" fill="{MOON}" />
  <polygon points="{star}" fill="{STAR}" />
</svg>
"""
    path.write_text(svg, encoding="utf-8")


def render(size):
    s = 16
    big = size * s
    k = big / 256
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    x0, y0, x1, y1 = (v * k for v in TILE)
    d.rounded_rectangle((x0, y0, x1, y1), radius=TILE_RADIUS * k, fill=RIM)
    w = RIM_WIDTH * k
    d.rounded_rectangle((x0 + w, y0 + w, x1 - w, y1 - w), radius=(TILE_RADIUS - RIM_WIDTH) * k, fill=NAVY)

    moon = Image.new("L", (big, big), 0)
    md = ImageDraw.Draw(moon)
    cx, cy, r = (v * k for v in MOON_OUTER)
    md.ellipse((cx - r, cy - r, cx + r, cy + r), fill=255)
    cx, cy, r = (v * k for v in MOON_CUT)
    md.ellipse((cx - r, cy - r, cx + r, cy + r), fill=0)
    img.paste(Image.new("RGBA", (big, big), MOON), (0, 0), moon)

    d.polygon([(x * k, y * k) for x, y in star_points(*STAR_CENTRE, STAR_ARM, STAR_WAIST)], fill=STAR)
    return img.resize((size, size), Image.LANCZOS)


def preview_sheet(images, folder):
    pad = 16
    width = sum(i.width for i in images) + pad * (len(images) + 1)
    height = max(i.height for i in images) + pad * 2
    sheet = Image.new("RGB", (width, height * 2))
    for row, colour in enumerate(["#202020", "#F3F3F3"]):   # Windows 11 dark and light taskbars
        band = Image.new("RGB", (width, height), colour)
        x = pad
        for i in images:
            band.paste(i, (x, pad + (height - 2 * pad - i.height) // 2), i)
            x += i.width + pad
        sheet.paste(band, (0, row * height))
    sheet.save(folder / "asterly-sheet.png")
    # The small sizes blown up 8 times, pixel for pixel, as they show at 100 % scaling.
    small = [i for i in images if i.width <= 48]
    zoom = Image.new("RGB", (sum(i.width * 8 for i in small) + pad * (len(small) + 1), 48 * 8 + pad * 2), "#202020")
    x = pad
    for i in small:
        big = i.resize((i.width * 8, i.height * 8), Image.NEAREST)
        zoom.paste(big, (x, pad), big)
        x += big.width + pad
    zoom.save(folder / "asterly-zoom.png")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--preview", type=Path, help="folder for PNG previews")
    args = parser.parse_args()

    ASSETS.mkdir(parents=True, exist_ok=True)
    write_svg(ASSETS / "asterly.svg")
    images = [render(n) for n in SIZES]
    images[-1].save(ASSETS / "asterly.ico", sizes=[(n, n) for n in SIZES], append_images=images[:-1])
    print(f"wrote {ASSETS / 'asterly.svg'} and {ASSETS / 'asterly.ico'}")

    if args.preview:
        args.preview.mkdir(parents=True, exist_ok=True)
        for n, i in zip(SIZES, images):
            i.save(args.preview / f"asterly-{n}.png")
        preview_sheet(images, args.preview)
        print(f"previews in {args.preview}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
