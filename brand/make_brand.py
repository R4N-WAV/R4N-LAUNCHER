"""Place the 4 (4 UI KIT artwork, as supplied) on the launcher's icons. Run from the repository root:
    python3 brand/make_brand.py
The artwork is only scaled and centred, never redrawn or recoloured (4 UI KIT rules/BRAND.md B2, B5, B6).
See brand/README.md.
"""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
WHITE4 = Image.open(ROOT / "brand/kit/4_white.png").convert("RGBA")
SURFACE = (0x16, 0x16, 0x16, 255)   # the launcher's canvas colour (Theme.xaml CanvasColor)
SS = 4


def place(size, full_bleed=False, mark_height=0.70, radius=0.22):
    """The white 4 centred on the dark surface: a rounded tile, or a full square (maskable / touch icons)."""
    S = size * SS
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    if full_bleed:
        d.rectangle((0, 0, S, S), fill=SURFACE)
    else:
        d.rounded_rectangle((0, 0, S - 1, S - 1), radius=S * radius, fill=SURFACE)
    h = round(S * mark_height)
    w = round(WHITE4.width * h / WHITE4.height)
    mark = WHITE4.resize((w, h), Image.LANCZOS)
    img.alpha_composite(mark, ((S - w) // 2, (S - h) // 2))
    return img.resize((size, size), Image.LANCZOS)


def main():
    assets, web, inst = ROOT / "src/R4N.Launcher/Assets", ROOT / "web/icons", ROOT / "installer"
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    icons = [place(s, mark_height=0.80 if s <= 32 else 0.70) for s in sizes]
    icons[-1].save(assets / "4audio.ico", format="ICO", sizes=[(s, s) for s in sizes], append_images=icons[:-1])

    place(64).save(web / "favicon.png")
    place(256).save(web / "favicon.ico", format="ICO", sizes=[(16, 16), (32, 32), (48, 48)])
    # touch / maskable icons: full bleed, the 4 inside the maskable safe zone (centre 80 %)
    for s, name in ((180, "icon-180.png"), (192, "icon-192.png"), (512, "icon-512.png")):
        place(s, full_bleed=True, mark_height=0.56).convert("RGB").save(web / name)

    # Inno Setup wizard header image (Inno picks the size nearest the display scale)
    for s in (55, 64, 69, 83, 92, 110, 119, 138):
        place(s, mark_height=0.72).convert("RGB").save(inst / f"wizard-small-{s}.bmp")
    print("placed the 4 on the launcher icons")


if __name__ == "__main__":
    main()
