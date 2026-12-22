#!/usr/bin/env python3
"""Square, logo-led product covers for the R4N catalog (Data Pack §5, "Product art production").

One 1200 x 1200 sRGB master per product, written to catalog/presentation/assets/<productId>/cover.jpg, plus a
contact sheet (out/covers-contact.png) at 96, 192 and card size for review. Every cover is built around the
product's own mark, taken from the product's source or its approved art (sources in catalog/presentation/sources
and recorded per product below); secondary material only echoes the plug-in (its panel colour, wood, paper,
cloud). No UI screenshots, no invented marks, no monograms. The mark is never stretched: it is scaled uniformly
so that its ink covers about the same share of the square on every cover (optical scale by projected ink area),
inside a common safe area (the central 76 % of width and height), with a manual correction per mark recorded
in OPTICAL below.

Run from the repository root: python3 catalog/tools/make_covers.py
"""
from __future__ import annotations

import math
import random
import re
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "catalog" / "presentation" / "sources"
OUT = ROOT / "catalog" / "presentation" / "assets"
SIZE = 1200
SAFE = 0.76                 # the mark stays inside the central 76 % (width and height)
INK_TARGET = 0.105          # share of the square the mark's ink should cover (before the per-mark correction)
# per-mark optical corrections after review of the contact sheet (narrow wordmarks read smaller than
# compact symbols of the same ink area)
OPTICAL = {"r4n.anbu": 1.0, "r4n.atelier": 1.18, "r4n.cry": 1.0, "r4n.ih1": 0.9, "r4n.isai": 0.92,
           "r4n.kural": 1.0, "r4n.mq5": 1.0, "r4n.neethi": 1.0, "r4n.ninaivu": 1.0, "r4n.thudi": 0.92, "r4n.x": 1.0}

FONT = SRC / "fonts"


def font(name: str, size: int, wght: int | None = None) -> ImageFont.FreeTypeFont:
    f = ImageFont.truetype(str(FONT / name), size, layout_engine=ImageFont.Layout.RAQM)
    if wght is not None:
        f.set_variation_by_axes([wght])
    return f


def text_mask(text: str, f: ImageFont.FreeTypeFont, tracking: float = 0.0) -> Image.Image:
    """An 8-bit mask of the text, shaped by HarfBuzz (Tamil included), cropped to its ink. Tracking (Latin only)
    adds tracking x size after every character, on top of the font's own advances."""
    pad = f.size
    if tracking == 0:
        l, t, r, b = f.getbbox(text)
        m = Image.new("L", (r - l + 2 * pad, b - t + 2 * pad), 0)
        ImageDraw.Draw(m).text((pad - l, pad - t), text, font=f, fill=255)
        return m.crop(m.getbbox())
    width = int(sum(f.getlength(ch) for ch in text) + f.size * tracking * len(text)) + 2 * pad
    ascent, descent = f.getmetrics()
    m = Image.new("L", (width, ascent + descent + 2 * pad), 0)
    d = ImageDraw.Draw(m)
    x = pad
    for ch in text:
        d.text((x, pad), ch, font=f, fill=255)
        x += f.getlength(ch) + f.size * tracking
    return m.crop(m.getbbox())


def stack(masks: list[tuple[Image.Image, int]], align: str = "center") -> Image.Image:
    """Masks stacked vertically with the given gaps (gap is the space above each mask)."""
    w = max(m.width for m, _ in masks)
    h = sum(m.height + g for m, g in masks)
    out = Image.new("L", (w, h), 0)
    y = 0
    for m, g in masks:
        y += g
        x = (w - m.width) // 2 if align == "center" else 0
        out.paste(m, (x, y))
        y += m.height
    return out


def svg_path_mask(svg: Path, height: int) -> Image.Image:
    """The Thudi mark is one even-odd path of straight segments (M/L/Z): rasterised here, no SVG library."""
    text = svg.read_text(encoding="utf-8")
    vb = [float(x) for x in re.search(r'viewBox="([^"]+)"', text).group(1).split()]
    d = re.search(r'\sd="([^"]+)"', text).group(1)
    scale = height * 4 / vb[3]
    w, h = int(vb[2] * scale), int(vb[3] * scale)
    mask = Image.new("1", (w, h), 0)
    for sub in re.findall(r"M[^M]+", d):
        pts = [(float(a) * scale, float(b) * scale) for a, b in re.findall(r"(-?[\d.]+)[ ,](-?[\d.]+)", sub)]
        if len(pts) < 3:
            continue
        layer = Image.new("1", (w, h), 0)
        ImageDraw.Draw(layer).polygon(pts, fill=1)
        mask = ImageChops.logical_xor(mask, layer)
    m = mask.convert("L").resize((w // 4, h // 4), Image.LANCZOS)
    return m.crop(m.getbbox())


def image_mask(path: Path) -> tuple[Image.Image, Image.Image]:
    """An RGBA mark: (colour image, alpha mask), cropped to its ink."""
    im = Image.open(path).convert("RGBA")
    im = im.crop(im.getbbox())
    return im, im.split()[3]


def fit(mask: Image.Image, pid: str) -> float:
    """Uniform scale for a mark: equal projected ink area across covers, inside the safe area, never stretched."""
    ink = sum(mask.histogram()[i] * i for i in range(256)) / 255.0
    s = math.sqrt(INK_TARGET * SIZE * SIZE / max(ink, 1.0)) * OPTICAL.get(pid, 1.0)
    s = min(s, SAFE * SIZE / mask.width, SAFE * SIZE / mask.height)
    return s


def scaled(img: Image.Image, s: float) -> Image.Image:
    return img.resize((max(1, round(img.width * s)), max(1, round(img.height * s))), Image.LANCZOS)


def radial(c0, c1, center=(0.5, 0.42), radius=0.85) -> Image.Image:
    """A soft radial light from c0 (centre) to c1 (edge)."""
    small = 300
    g = Image.new("RGB", (small, small))
    px = g.load()
    for y in range(small):
        for x in range(small):
            d = min(1.0, math.hypot(x / small - center[0], y / small - center[1]) / radius)
            t = d * d * (3 - 2 * d)
            px[x, y] = tuple(round(c0[i] + (c1[i] - c0[i]) * t) for i in range(3))
    return g.resize((SIZE, SIZE), Image.BICUBIC)


def grain(img: Image.Image, amount: int = 6, seed: int = 1) -> Image.Image:
    rnd = random.Random(seed)
    n = Image.new("L", (SIZE // 2, SIZE // 2))
    n.putdata([128 + rnd.randint(-amount, amount) for _ in range(n.width * n.height)])
    n = n.resize((SIZE, SIZE), Image.BICUBIC).convert("RGB")
    return Image.blend(img, ImageChops.overlay(img, n), 0.5)


def place(base: Image.Image, mark_rgb: Image.Image, mask: Image.Image, cy: float = 0.5, shadow=None, glow=None) -> tuple[int, int]:
    x = (SIZE - mask.width) // 2
    y = round(SIZE * cy - mask.height / 2)
    if glow is not None:
        colour, radius, strength = glow
        g = Image.new("L", base.size, 0)
        g.paste(mask, (x, y))
        g = g.filter(ImageFilter.GaussianBlur(radius)).point(lambda v: min(255, int(v * strength)))
        base.paste(Image.new("RGB", base.size, colour), (0, 0), g)
    if shadow is not None:
        colour, (dx, dy), blur, alpha = shadow
        s = Image.new("L", base.size, 0)
        s.paste(mask, (x + dx, y + dy))
        s = s.filter(ImageFilter.GaussianBlur(blur)).point(lambda v: int(v * alpha))
        base.paste(Image.new("RGB", base.size, colour), (0, 0), s)
    base.paste(mark_rgb, (x, y), mask)
    return x, y


def solid(mask: Image.Image, colour) -> Image.Image:
    return Image.new("RGB", mask.size, colour)


def gradient_fill(mask: Image.Image, top, bottom) -> Image.Image:
    g = Image.new("RGB", (1, 256))
    for i in range(256):
        g.putpixel((0, i), tuple(round(top[c] + (bottom[c] - top[c]) * i / 255) for c in range(3)))
    return g.resize(mask.size, Image.BICUBIC)


# ---------------------------------------------------------------------------------------------------------------
# products: each returns (cover image, provenance string)

def anbu():
    # Anbu 2 (the "Two-tone" face): the cream wordmark அன்பு reversed out of the oxblood enamel header band of the
    # panel, on its ivory plate, with the band's "OPTICAL LEVELLER" line
    word = text_mask("அன்பு", font("catamaran800.ttf", 300))
    sub = text_mask("OPTICAL  LEVELLER", font("ArchivoExpanded-600.ttf", 56), tracking=0.12)
    mark = stack([(word, 0), (sub, 40)])
    s = fit(mark, "r4n.anbu")
    m = scaled(mark, s)
    base = radial((236, 228, 208), (212, 201, 177), center=(0.5, 0.40), radius=0.95)
    base = grain(base, 6, 3)
    d = ImageDraw.Draw(base)
    pad_x, pad_y = 120, 120
    bx0, by0 = (SIZE - m.width) // 2 - pad_x, (SIZE - m.height) // 2 - pad_y
    bx1, by1 = SIZE - bx0, SIZE - by0
    shadow = Image.new("L", base.size, 0)
    ImageDraw.Draw(shadow).rounded_rectangle((bx0 + 10, by0 + 14, bx1 + 10, by1 + 14), radius=34, fill=150)
    base.paste(Image.new("RGB", base.size, (70, 50, 36)), (0, 0), shadow.filter(ImageFilter.GaussianBlur(22)))
    band = Image.new("L", base.size, 0)
    ImageDraw.Draw(band).rounded_rectangle((bx0, by0, bx1, by1), radius=34, fill=255)
    base.paste(gradient_fill(Image.new("L", base.size), (130, 36, 34), (104, 26, 27)), (0, 0), band)
    d.rounded_rectangle((bx0, by0, bx1, by1), radius=34, outline=(176, 150, 110), width=3)
    place(base, gradient_fill(m, (242, 233, 212), (228, 214, 186)), m, 0.5, shadow=((40, 8, 6), (0, 4), 4, 0.55))
    return base, "Anbu 2 (R4N-WAV/anbu@4c90b3b, 2.0.0-beta.1): the header band of the rendered face (tools/face/studies3.py, variant 'twotone': oxblood #7A2021, wordmark அன்பு in Catamaran 800, 'OPTICAL LEVELLER' in Archivo Expanded 600, cream #EFE6CF), set at cover size from the same fonts."


def atelier():
    # "Atelier" in Cormorant Garamond SemiBold Italic with "BY R4N", on the paper of Atelier's Bridge canvas
    word = text_mask("Atelier", font("CormorantGaramond-Italic-wght.ttf", 300, 600))
    by = text_mask("BY R4N", font("barlow600.ttf", 46), tracking=0.18)
    mark = stack([(word, 0), (by, 34)])
    s = fit(mark, "r4n.atelier")
    m = scaled(mark, s)
    base = radial((242, 236, 223), (222, 212, 192), center=(0.5, 0.4), radius=1.0)
    d = ImageDraw.Draw(base)
    for gx in range(60, SIZE, 40):
        for gy in range(60, SIZE, 40):
            d.point((gx, gy), fill=(196, 184, 160))
    d.line((120, SIZE - 190, SIZE - 120, SIZE - 190), fill=(176, 160, 128), width=2)
    base = grain(base, 4, 5)
    place(base, gradient_fill(m, (171, 137, 84), (140, 108, 62)), m, 0.47)
    return base, "Wordmark as Atelier's header sets it (R4N-WAV/Sonic-Lab@7fd3cbb: Cormorant Garamond SemiBold Italic, fetched by its build.yml; 'by R4N' small caps), on the dotted paper of its Bridge canvas. Font: Cormorant Garamond Italic (OFL) from google/fonts."


def cry():
    # Cry's own logo (ui/out/logo_cry.png at v1.1.0) on its blue hardware panel
    rgb, mask = image_mask(SRC / "marks" / "cry-logo.png")
    s = fit(mask, "r4n.cry")
    m, a = scaled(rgb, s), scaled(mask, s)
    base = radial((64, 104, 214), (22, 44, 120), center=(0.5, 0.35), radius=0.95)
    # brushed metal: fine horizontal streaks
    rnd = random.Random(7)
    d = ImageDraw.Draw(base)
    for y in range(0, SIZE, 2):
        v = rnd.randint(-7, 7)
        if v:
            d.line((0, y, SIZE, y), fill=tuple(max(0, min(255, c + v)) for c in base.getpixel((SIZE // 2, y))))
    for cx, cy in ((90, 90), (SIZE - 90, 90), (90, SIZE - 90), (SIZE - 90, SIZE - 90)):
        d.ellipse((cx - 16, cy - 16, cx + 16, cy + 16), fill=(30, 40, 70), outline=(150, 170, 220), width=3)
        d.line((cx - 9, cy, cx + 9, cy), fill=(150, 170, 220), width=3)
    place(base, m.convert("RGB"), a, 0.5, shadow=((10, 20, 60), (0, 8), 10, 0.6))
    return base, "Cry's logo file (R4N-WAV/cry-vst@28f5947 ui/out/logo_cry.png, Cry 1.1.0) on the cobalt panel colour of its faceplate."


def ih1():
    # IH1's name as its editor draws it (bold sans, +0.18 tracking) over its own nebula artwork from the installer
    cloud = Image.open(SRC / "marks" / "ih1-installer-art.png").convert("RGB")
    w = SIZE
    cloud = cloud.resize((w, round(cloud.height * w / cloud.width)), Image.LANCZOS)
    top = max(0, (cloud.height - SIZE) // 2 - 120)
    base = cloud.crop((0, top, SIZE, top + SIZE)).filter(ImageFilter.GaussianBlur(3))
    base = Image.blend(base, Image.new("RGB", base.size, (10, 10, 16)), 0.38)
    word = text_mask("IH1", ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", 300), tracking=0.18)
    s = fit(word, "r4n.ih1")
    m = scaled(word, s)
    place(base, solid(m, (238, 236, 246)), m, 0.5, shadow=((0, 0, 0), (0, 4), 14, 0.8), glow=((150, 130, 230), 40, 0.35))
    return base, "INTERIM: IH1's editor draws its name in the default bold sans with +0.18 tracking (R4N-WAV/ih1@bad885d plugin/Source/PluginEditor.cpp); set here in DejaVu Sans Bold to that spec, over IH1's own nebula art (installer/branding/wizard_246x471.bmp). Asset request: the approved IH1 mark as vector or 1200 px master."


def isai():
    # INTERIM: the brass name plate of Isai's panel (இசை by R4N) on walnut, from the approved art; private source
    base = radial((116, 64, 36), (58, 30, 16), center=(0.5, 0.45), radius=1.0)
    rnd = random.Random(11)
    d = ImageDraw.Draw(base)
    for y in range(0, SIZE, 3):          # walnut grain
        a = 0.5 + 0.5 * math.sin(y / 23.0 + math.sin(y / 71.0) * 2.4)
        c = tuple(round(v) for v in (70 + 44 * a, 38 + 22 * a, 20 + 10 * a))
        d.line((0, y, SIZE, y + rnd.randint(-2, 2)), fill=c, width=2)
    base = Image.blend(base, radial((120, 68, 38), (40, 20, 10), radius=1.05), 0.45)
    word = text_mask("இசை", font("catamaran800.ttf", 300))
    by = text_mask("by R4N", font("barlow600.ttf", 64))
    mark = stack([(word, 0), (by, 22)])
    s = fit(mark, "r4n.isai")
    m = scaled(mark, s)
    pw, ph = m.width + 150, m.height + 130
    plate = Image.new("RGB", (pw, ph))
    pg = gradient_fill(Image.new("L", (pw, ph)), (226, 190, 110), (170, 128, 58))
    plate.paste(pg)
    pd = ImageDraw.Draw(plate)
    pd.rectangle((10, 10, pw - 11, ph - 11), outline=(122, 88, 34), width=3)
    for sx, sy in ((26, 26), (pw - 26, 26), (26, ph - 26), (pw - 26, ph - 26)):
        pd.ellipse((sx - 8, sy - 8, sx + 8, sy + 8), fill=(150, 112, 50), outline=(110, 78, 30))
    px0, py0 = (SIZE - pw) // 2, (SIZE - ph) // 2
    sh = Image.new("L", base.size, 0)
    sh.paste(Image.new("L", (pw, ph), 255), (px0, py0 + 14))
    base.paste(Image.new("RGB", base.size, (20, 10, 4)), (0, 0), sh.filter(ImageFilter.GaussianBlur(18)).point(lambda v: int(v * 0.7)))
    base.paste(plate, (px0, py0))
    # engraved: a dark recess with a light lower edge
    x, y = (SIZE - m.width) // 2, (SIZE - m.height) // 2
    hi = Image.new("L", base.size, 0); hi.paste(m, (x, y + 3))
    base.paste(Image.new("RGB", base.size, (246, 222, 160)), (0, 0), hi.point(lambda v: int(v * 0.8)))
    base.paste(gradient_fill(m, (120, 86, 34), (92, 62, 22)), (x, y), m)
    return base, "INTERIM: Isai's brass name plate (இசை by R4N) as on its panel in the approved art (catalog/art/r4n.isai.jpg), re-set in Catamaran 800 and Barlow 600 like the other R4N Tamil marks; Isai's source is private, so the plate's font is not confirmed. Asset request: the approved Isai plate/mark master."


def kural():
    # Kural's lockup from its editor: குரல் in Catamaran 800, by R4N in Barlow; KURAL as on its approved art
    word = text_mask("குரல்", font("catamaran800.ttf", 300))
    latin = text_mask("KURAL", font("barlow600.ttf", 74), tracking=0.32)
    by = text_mask("by R4N", font("barlow600.ttf", 64))
    mark = stack([(word, 0), (latin, 46), (by, 22)])
    s = fit(mark, "r4n.kural")
    m = scaled(mark, s)
    base = radial((18, 64, 84), (6, 22, 32), center=(0.5, 0.3), radius=1.0)
    d = ImageDraw.Draw(base)
    rnd = random.Random(4)
    for k in range(14):                   # caustic water lines, as on Kural's art and editor background
        y0 = rnd.randint(0, SIZE)
        pts = [(x, y0 + 26 * math.sin(x / rnd.uniform(70, 140) + k) + 14 * math.sin(x / 37.0 + k * 2)) for x in range(0, SIZE + 20, 20)]
        d.line(pts, fill=(36, 92, 112), width=3)
    base = base.filter(ImageFilter.GaussianBlur(1.2))
    place(base, solid(m, (232, 236, 228)), m, 0.5, shadow=((2, 10, 16), (0, 6), 10, 0.6))
    return base, "Lockup as Kural's editor draws it (R4N-WAV/Kural@e7e20c2 Source/PluginEditor.cpp: குரல் in Catamaran 800, 'by R4N' in Barlow) with KURAL as on the approved art (catalog/art/r4n.kural.jpg); fonts from the plug-in (Resources/fonts)."


def ninaivu():
    # Ninaivu's wordmark as printed on its rendered face: நினைவு in Catamaran 800, cream ink on the warm graphite
    # plate (R4N-WAV/Ninaivu ui/layout.py: plate (57, 56, 54), ink (244, 231, 200); ui/face_scene.py prints it)
    word = text_mask("நினைவு", font("catamaran800.ttf", 300))
    s = fit(word, "r4n.ninaivu")
    m = scaled(word, s)
    base = radial((74, 72, 69), (36, 35, 34), center=(0.36, 0.30), radius=1.05)   # key light from the upper left
    base = grain(base, 4, 21)
    d = ImageDraw.Draw(base)
    for sx, sy in ((70, 70), (SIZE - 70, 70), (70, SIZE - 70), (SIZE - 70, SIZE - 70)):   # the face's screws
        d.ellipse((sx - 13, sy - 13, sx + 13, sy + 13), fill=(30, 29, 28), outline=(88, 85, 80), width=2)
        d.line((sx - 8, sy - 3, sx + 8, sy + 3), fill=(96, 93, 88), width=3)
    place(base, solid(m, (244, 231, 200)), m, 0.5, shadow=((10, 9, 8), (3, 5), 4, 0.55))
    return base, "Ninaivu's wordmark as printed on its rendered face (R4N-WAV/Ninaivu ui/layout.py, ui/face_scene.py: நினைவு in Catamaran 800, cream ink (244, 231, 200) on the graphite plate (57, 56, 54)); the screws echo the face's corner screws."


def mq5():
    # INTERIM: MQ-5 has no approved mark yet. Its panel prints "R4N  MQ-5" (the brand label in ui/blender/mq5_scene.py);
    # set here as a lockup in Inter on the black edition of 0.2.0-beta.2: matte black panel and print, the white-phosphor
    # display with its EQ curve, and the module curves (PUMP amber, COMP blue), the only colour the unit shows.
    PANEL_C, PANEL_E = (30, 30, 32), (7, 7, 8)          # matte black anodised, faintly lit by the display
    PRINT = (226, 226, 228)                             # white screen print
    word = text_mask("MQ-5", font("Inter-Bold.otf", 300), tracking=0.02)
    by = text_mask("R4N", font("Inter-SemiBold.otf", 64), tracking=0.42)
    mark = stack([(word, 0), (by, 40)])
    s = fit(mark, "r4n.mq5")
    m = scaled(mark, s)
    base = radial(PANEL_C, PANEL_E, center=(0.5, 0.30), radius=1.0)
    win = (110, 110, SIZE - 110, 400)
    glass = Image.new("L", base.size, 0)
    ImageDraw.Draw(glass).rounded_rectangle(win, radius=34, fill=255)
    base.paste(Image.new("RGB", base.size, (4, 4, 5)), (0, 0), glass.filter(ImageFilter.GaussianBlur(1.5)))
    scr = Image.new("RGBA", base.size, (0, 0, 0, 0)); d = ImageDraw.Draw(scr)
    for gx in range(win[0] + 70, win[2], 92):
        d.line((gx, win[1] + 10, gx, win[3] - 10), fill=(226, 232, 240, 26), width=1)
    for gy in range(win[1] + 48, win[3], 48):
        d.line((win[0] + 10, gy, win[2] - 10, gy), fill=(226, 232, 240, 26), width=1)
    zero = (win[1] + win[3]) // 2 + 10
    xs = range(win[0] + 10, win[2] - 9, 3)
    pump = lambda x: -62 * math.exp(-((x - 400) / 85.0) ** 2)
    comp = lambda x: -34 * math.exp(-((x - 800) / 95.0) ** 2)
    eq = lambda x: 28 * math.exp(-((x - 1010) / 70.0) ** 2) + 10 * math.exp(-((x - 230) / 60.0) ** 2)
    for fn, col, c0 in ((pump, (255, 170, 60), 400), (comp, (96, 182, 255), 800)):
        pts = [(x, zero - fn(x)) for x in xs if abs(x - c0) < 230]   # each module over its own band
        d.polygon(pts + [(pts[-1][0], zero), (pts[0][0], zero)], fill=col + (92,))
        d.line(pts, fill=col + (235,), width=3)
    main = [(x, zero - (eq(x) + pump(x) + comp(x))) for x in xs]
    bloom = Image.new("RGBA", base.size, (0, 0, 0, 0)); ImageDraw.Draw(bloom).line(main, fill=(240, 244, 250, 150), width=9)
    scr = Image.alpha_composite(scr, bloom.filter(ImageFilter.GaussianBlur(5)))
    ImageDraw.Draw(scr).line(main, fill=(246, 248, 252, 255), width=3)
    mask = Image.new("L", base.size, 0); ImageDraw.Draw(mask).rounded_rectangle(win, radius=34, fill=255)
    scr.putalpha(ImageChops.multiply(scr.getchannel("A"), mask))
    base = Image.alpha_composite(base.convert("RGBA"), scr).convert("RGB")
    d = ImageDraw.Draw(base)
    d.rounded_rectangle((win[0] - 14, win[1] - 14, win[2] + 14, win[3] + 14), radius=44, outline=(18, 18, 19), width=14)
    d.rounded_rectangle((win[0] - 21, win[1] - 21, win[2] + 21, win[3] + 21), radius=50, outline=(40, 40, 42), width=2)
    # the separator rule above the global row and the panel's stainless pan-head screws
    d.line((110, SIZE - 175, SIZE - 110, SIZE - 175), fill=(120, 120, 124), width=2)
    for cx, cy in ((64, 64), (SIZE - 64, 64), (64, SIZE - 64), (SIZE - 64, SIZE - 64)):
        d.ellipse((cx - 13, cy - 13, cx + 13, cy + 13), fill=(92, 92, 96), outline=(150, 150, 154), width=2)
        d.line((cx - 7, cy, cx + 7, cy), fill=(30, 30, 33), width=3); d.line((cx, cy - 7, cx, cy + 7), fill=(30, 30, 33), width=3)
    base = grain(base, 5, 13)
    place(base, solid(m, PRINT), m, 0.64, shadow=((0, 0, 0), (0, 6), 12, 0.85))
    return base, "INTERIM: MQ-5's panel label ('R4N  MQ-5', ui/blender/mq5_scene.py) set in Inter Bold/SemiBold on the black edition of 0.2.0-beta.2 (R4N-WAV/MQ-5 ui/blender/export_assets.py --look mono): black panel, white-phosphor display, PUMP and COMP module curves. Asset request: the MQ-5 mark."


def neethi():
    # Neethi's glowing mark as on its approved art: நீதி (Catamaran 800, pink glow) and NEETHI by R4N
    word = text_mask("நீதி", font("catamaran800.ttf", 300))
    latin = text_mask("NEETHI   by R4N", font("barlow600.ttf", 66))
    mark = stack([(word, 0), (latin, 30)])
    s = fit(mark, "r4n.neethi")
    m = scaled(mark, s)
    base = radial((40, 22, 34), (14, 12, 16), center=(0.5, 0.45), radius=0.9)
    d = ImageDraw.Draw(base)
    # the tilt it pulls toward: a faint descending line across the lower third
    pts = [(x, 1010 + (x - 600) * 0.10 + 10 * math.sin(x / 40.0)) for x in range(100, 1101, 10)]
    d.line(pts, fill=(140, 52, 92), width=4)
    word_h = round(word.height * s)
    wm = m.crop((0, 0, m.width, word_h + 4))
    lm = m.crop((0, word_h + 4, m.width, m.height))
    x, y = place(base, gradient_fill(wm, (255, 246, 250), (238, 200, 220)), wm, 0.46, glow=((226, 70, 140), 46, 0.9))
    base.paste(solid(lm, (168, 160, 176)), (x, y + wm.height), lm)
    return base, "Neethi's mark as on its approved art (catalog/art/r4n.neethi.jpg): நீதி with its pink glow and NEETHI by R4N, set in the same Catamaran 800 and Barlow. Neethi's source is private; asset request: the approved mark master."


def thudi():
    # Thudi's Tamil logo (assets/logo/thudi_tamil.svg, Kavivanar shaped with HarfBuzz) over a dark pad-grid hint
    mark = svg_path_mask(SRC / "marks" / "thudi-tamil.svg", 900)
    s = fit(mark, "r4n.thudi")
    m = scaled(mark, s)
    base = radial((44, 44, 46), (16, 16, 18), center=(0.5, 0.4), radius=0.95)
    d = ImageDraw.Draw(base)
    pad, gap, x0, y0 = 220, 36, 600 - 2 * 220 - 54, 600 - 2 * 220 - 54
    for i in range(4):
        for j in range(4):
            x, y = x0 + i * (pad + gap), y0 + j * (pad + gap)
            fill = (186, 84, 66) if (i, j) == (3, 3) else (34, 34, 36)
            d.rounded_rectangle((x, y, x + pad, y + pad), radius=18, fill=fill, outline=(52, 52, 56), width=2)
    base = Image.blend(base, Image.new("RGB", base.size, (18, 18, 20)), 0.35)
    place(base, gradient_fill(m, (240, 238, 234), (200, 198, 194)), m, 0.5, shadow=((0, 0, 0), (0, 8), 16, 0.85))
    return base, "Thudi's Tamil logo (R4N-WAV/thudi@b80ff41 assets/logo/thudi_tamil.svg: துடி set in Kavivanar, shaped with HarfBuzz), rasterised from its path, over a quiet hint of its 16 pads."


def x():
    # X's maker's badge as its own design script draws it (design/concepts_031/logos.py option_badge: a heavy X
    # struck through a ring, R4N on the rim, X Pantograph Bold), the badge on the VANTA unit, on its warm metal
    ss = 4
    R, w = 150 * ss, 22 * ss
    canvas = Image.new("L", (int(2 * R + 4 * w), int(2 * R + 6 * w)), 0)
    d = ImageDraw.Draw(canvas)
    cx, cy = canvas.width / 2, R + 2 * w
    d.ellipse((cx - R, cy - R, cx + R, cy + R), outline=255, width=int(w))
    a = (R - w) / math.sqrt(2)
    def stroke(pts, width):
        r = width / 2
        for (x0, y0), (x1, y1) in zip(pts[:-1], pts[1:]):
            n = max(1, int(math.hypot(x1 - x0, y1 - y0) / 1.5))
            for k in range(n + 1):
                px, py = x0 + (x1 - x0) * k / n, y0 + (y1 - y0) * k / n
                d.ellipse((px - r, py - r, px + r, py + r), fill=255)
    stroke([(cx - a, cy - a), (cx + a, cy + a)], w * 1.6)
    stroke([(cx - a, cy + a), (cx + a, cy - a)], w * 1.6)
    f = ImageFont.truetype(str(FONT / "XPantograph-Bold.ttf"), int(30 * ss))
    tw = d.textlength("R4N", font=f) + 18 * ss
    d.rectangle((cx - tw / 2, cy + R - w * 1.4, cx + tw / 2, cy + R + w * 1.4), fill=0)
    d.text((cx, cy + R + 2 * ss), "R4N", font=f, fill=255, anchor="mm")
    mask = canvas.resize((canvas.width // ss, canvas.height // ss), Image.LANCZOS)
    mask = mask.crop(mask.getbbox())
    s = fit(mask, "r4n.x")
    m = scaled(mask, s)
    base = radial((226, 220, 206), (150, 140, 122), center=(0.5, 0.36), radius=1.0)
    dd = ImageDraw.Draw(base)
    for y in range(0, SIZE, 9):
        dd.line((0, y, SIZE, y), fill=tuple(c - 6 for c in base.getpixel((600, y))))
    dd.rounded_rectangle((80, 80, SIZE - 80, SIZE - 80), radius=40, outline=(120, 110, 96), width=3)
    base = grain(base, 6, 9)
    place(base, solid(m, (52, 50, 47)), m, 0.5, shadow=((255, 250, 236), (0, 3), 2, 0.55))
    return base, "X's maker's badge as drawn by its design script (R4N-WAV/xbass@e7ded83 design/concepts_031/logos.py option_badge; X Pantograph Bold from Resources/Fonts) and shown on the VANTA unit, in its dark ink on the unit's warm metal."


PRODUCTS = {"r4n.anbu": anbu, "r4n.atelier": atelier, "r4n.cry": cry, "r4n.ih1": ih1, "r4n.isai": isai,
            "r4n.kural": kural, "r4n.mq5": mq5, "r4n.neethi": neethi, "r4n.ninaivu": ninaivu, "r4n.thudi": thudi, "r4n.x": x}


def main():
    provenance = {}
    covers = {}
    for pid, make in PRODUCTS.items():
        img, prov = make()
        assert img.size == (SIZE, SIZE)
        d = OUT / pid
        d.mkdir(parents=True, exist_ok=True)
        img.convert("RGB").save(d / "cover.jpg", "JPEG", quality=90, optimize=True, progressive=True)
        provenance[pid] = prov
        covers[pid] = img
        print(f"{pid}: {d / 'cover.jpg'}")
    # contact sheet: 96 and 192 physical px (100 % and 200 % thumbnails) and card size (216)
    names = list(covers)
    row_h = [96, 192, 216]
    sheet = Image.new("RGB", (len(names) * 232 + 24, sum(row_h) + 4 * 24), (22, 22, 22))
    y = 24
    for h in row_h:
        for i, pid in enumerate(names):
            sheet.paste(covers[pid].resize((h, h), Image.LANCZOS), (24 + i * 232, y))
        y += h + 24
    (ROOT / "out").mkdir(exist_ok=True)
    sheet.save(ROOT / "out" / "covers-contact.png")
    return provenance


if __name__ == "__main__":
    main()
