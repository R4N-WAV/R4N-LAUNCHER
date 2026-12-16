"""4 Audio brand assets for the launcher: app icon, title-bar wordmark, web icons, setup wizard art.

Run from the repository root:  python3 brand/make_brand.py
Needs Pillow and Inter Display Bold / Inter SemiBold (fonts-inter, or set FONT_DIR).

The mark: a charcoal tile (the launcher's Canvas #161616) holding a warm-white "4" (Text #F3F2EE) beside three
centred amber waveform bars (Focus #EBD79B), i.e. "4" + audio. The wordmark is the same "4" and bars followed by
AUDIO, white on transparent, for the dark title bar and About panel.
"""
import os
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
FONT_DIR = Path(os.environ.get("FONT_DIR", "/usr/share/fonts/opentype/inter"))
BOLD = str(FONT_DIR / "InterDisplay-Bold.otf")
SEMI = str(ROOT / "catalog/presentation/sources/fonts/Inter-SemiBold.otf")

CANVAS = (0x16, 0x16, 0x16, 255)
EDGE = (0x43, 0x43, 0x3F, 255)
WHITE = (0xF3, 0xF2, 0xEE, 255)
AMBER = (0xEB, 0xD7, 0x9B, 255)
SS = 4  # supersampling


def glyph_bbox(font, text):
    return font.getbbox(text)


def draw_four_and_bars(img, box, color4, colorbars):
    """Draw "4" + three level bars filling box=(x0, y0, x1, y1) (the content height is box height)."""
    x0, y0, x1, y1 = box
    h = y1 - y0
    d = ImageDraw.Draw(img)
    # size the 4 so its cap height is h
    size = h * 2
    f = ImageFont.truetype(BOLD, size)
    l, t, r, b = f.getbbox("4")
    scale = h / (b - t)
    f = ImageFont.truetype(BOLD, int(size * scale))
    l, t, r, b = f.getbbox("4")
    w4 = r - l
    bar_w = round(h * 0.13)
    gap = round(h * 0.085)
    bars_w = 3 * bar_w + 2 * gap
    gap4 = round(h * 0.11)
    total = w4 + gap4 + bars_w
    sx = x0 + ((x1 - x0) - total) / 2
    d.text((sx - l, y0 - t), "4", font=f, fill=color4)
    bx = sx + w4 + gap4
    mid = y0 + h * 0.5
    for frac in (0.5, 1.0, 0.68):  # a waveform: centred bars of uneven height
        bh = h * frac
        d.rounded_rectangle((bx, mid - bh / 2, bx + bar_w, mid + bh / 2), radius=bar_w / 2, fill=colorbars)
        bx += bar_w + gap
    return total


def tile(size, full_bleed=False, pad=0.0):
    """The app icon. full_bleed: square background to the edge (maskable / apple-touch)."""
    S = size * SS
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    if full_bleed:
        d.rectangle((0, 0, S, S), fill=CANVAS)
    else:
        m = round(S * pad)
        rad = (S - 2 * m) * 0.225
        d.rounded_rectangle((m, m, S - m - 1, S - m - 1), radius=rad, fill=CANVAS,
                            outline=EDGE, width=max(SS, round(S * 0.012)))
    # content: tighter at small sizes so it stays legible
    ch = 0.40 if full_bleed else (0.50 if size <= 24 else 0.44)
    h = S * ch
    w = S * (0.62 if full_bleed else 0.74)
    cx, cy = S / 2, S / 2
    draw_four_and_bars(img, (cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2), WHITE, AMBER)
    return img.resize((size, size), Image.LANCZOS)


def wordmark(height=245):
    """White "4 + bars  AUDIO" on transparent (gray+alpha), like the old title-bar logo."""
    H = height * SS
    word_f = ImageFont.truetype(SEMI, 100)
    l, t, r, b = word_f.getbbox("AUDIO")
    scale = (H * 0.62) / (b - t)
    word_f = ImageFont.truetype(SEMI, int(100 * scale))
    track = H * 0.06
    letters = "AUDIO"
    widths = [word_f.getlength(c) for c in letters]
    word_w = sum(widths) + track * (len(letters) - 1)
    img = Image.new("RGBA", (int(H * 1.5 + H * 0.28 + word_w + H * 0.1), H), (0, 0, 0, 0))
    w_mark = draw_four_and_bars(img, (0, 0, H * 1.6, H), WHITE, WHITE)
    # draw_four_and_bars centres in its box; recompute the left edge of the box content
    left = (H * 1.6 - w_mark) / 2
    img = Image.new("RGBA", (int(w_mark + H * 0.28 + word_w + 2), H), (0, 0, 0, 0))
    draw_four_and_bars(img, (-left, 0, H * 1.6 - left, H), WHITE, WHITE)
    d = ImageDraw.Draw(img)
    x = w_mark + H * 0.28
    l, t, r, b = word_f.getbbox("A")
    y = H - (b - t) - t  # baseline-align AUDIO with the bottom of the 4
    for c, cw in zip(letters, widths):
        d.text((x, y), c, font=word_f, fill=WHITE)
        x += cw + track
    out = img.resize((round(img.width / SS), height), Image.LANCZOS)
    # white on transparent, stored as gray+alpha like the original
    a = out.getchannel("A")
    return Image.merge("LA", (Image.new("L", out.size, 255), a))


def bmp_on(img, bg=(255, 255, 255)):
    base = Image.new("RGB", img.size, bg)
    base.paste(img, mask=img.getchannel("A"))
    return base


def main():
    assets = ROOT / "src/R4N.Launcher/Assets"
    web = ROOT / "web/icons"
    inst = ROOT / "installer"

    ico_sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    icons = [tile(s, pad=0.0 if s <= 32 else 0.02) for s in ico_sizes]
    icons[-1].save(assets / "4audio.ico", format="ICO", sizes=[(s, s) for s in ico_sizes],
                   append_images=icons[:-1])
    tile(256, pad=0.02).save(assets / "4audio-mark.png")
    wordmark().save(assets / "4audio-logo.png")

    tile(64).save(web / "favicon.png")
    tile(32).save(web / "favicon-32.png")
    tile(256, pad=0.02).save(web / "favicon.ico", format="ICO", sizes=[(16, 16), (32, 32), (48, 48)])
    tile(180, full_bleed=True).convert("RGB").save(web / "icon-180.png")
    tile(192, full_bleed=True).convert("RGB").save(web / "icon-192.png")
    tile(512, full_bleed=True).convert("RGB").save(web / "icon-512.png")

    # Inno Setup wizard: small image in the header (Inno picks the size nearest the DPI)
    for s in (55, 64, 69, 83, 92, 110, 119, 138):
        bmp_on(tile(s, pad=0.04)).save(inst / f"wizard-small-{s}.bmp")
    print("brand assets written")


if __name__ == "__main__":
    main()
