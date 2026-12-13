#!/usr/bin/env python3
"""(1.2.0: the covers part is superseded by make_covers.py and make_pages.py; catalog/covers is gone.) Builds the launcher's product covers (catalog/covers/<id>.jpg, 16:10) and detail screenshots
(catalog/media/<id>/*.jpg) from GENUINE, CURRENT product imagery: every input is either a render of the
product's real editor built from the exact source commit of the release the catalog offers (the product's own
snapshot / UI-test tool), a capture committed in the product's repository whose UI source is unchanged since,
or the catalog's existing artwork for products whose source is private. Nothing is painted or generated.

Each cover shows the product's own logo: cropped together with the UI where the editor carries it, otherwise
the logo region of the product's own imagery is placed on the cover (a feathered paste, documented per cover).
Cry keeps its existing cover byte for byte (owner's reference cover; it already carries the Cry logo).

    python catalog/tools/make_media.py --sources <folder with the inputs named as in SOURCES>

The input folder is not committed; SOURCES says where each file comes from so the output can be rebuilt.
"""
import argparse, hashlib, json, shutil
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[2]
COVER = (960, 600)          # 16:10; shown at ~350 logical px wide, so sharp up to ~270 % display scaling
SHOT_MAX = 1600

# cover: input, crop box (l, t, r, b) in input pixels at 16:10, and optional logo placements:
#   (input, logo box in that input, (x, y) on the cover, height on the cover)
COVERS = {
    "r4n.anbu":    ("anbu_panel.png", (0, 60, 1430, 954), [],                    # Tamil logo, PEAK REDUCTION and the GR meter
                    "logo in crop"),
    "r4n.atelier": ("atelier_main.png", (320, 572, 1000, 997),                   # the Bridge chain, below its hint line
                    [("atelier_main.png", (20, 12, 210, 62), (34, 26), 64)], "wordmark from the same capture's header"),
    "r4n.ih1":     ("ih1_grain_engine.png", (0, 0, 1177, 736), [],               # IH1 wordmark, staged GRAIN ENGINE, formation
                    "logo in crop"),
    "r4n.isai":    ("catalog:r4n.isai.jpg", (472, 140, 1000, 470), [],           # envelopes, arpeggiator and the Isai plaque
                    "logo plaque in crop"),
    "r4n.kural":   ("kural_harmony.png", (0, 0, 1360, 850), [],                  # Tamil logo and the pitch screen with harmony lines
                    "logo in crop"),
    "r4n.neethi":  ("catalog:r4n.neethi.jpg", None,                              # private source: the catalog card, recomposed to 16:10
                    [("catalog:r4n.neethi.jpg", (50, 105, 445, 385), (30, 120), 290),
                     ("catalog:r4n.neethi.jpg", (40, 448, 454, 790), (470, 115), 345)], "wordmark and spectral tilt from the catalog card"),
    "r4n.thudi":   ("thudi_gui_glow.png", (0, 560, 936, 1145), [],               # Tamil logo beside the pads, lit hits
                    "logo in crop"),
    "r4n.x":       ("x_after_main.jpg", (190, 200, 1470, 1000), [],              # VANTA X badge, tube and controls
                    "logo in crop"),
}
KEEP = {"r4n.cry": "catalog:r4n.cry.jpg"}

# screenshots: (input, output name, title, caption, version shown)
SHOTS = {
    "r4n.anbu":    [("anbu2_panel.png", "panel.jpg", "The strip", "The whole panel under the top bar.", "2.0.0-beta.1"),
                    ("anbu2_limit.png", "limit.jpg", "Limit and Auto Gain", "LIMIT and AUTO GAIN on, the needle at 8 dB.", "2.0.0-beta.1"),
                    ("anbu2_menu.png", "presets.jpg", "Presets", "The preset browser that opens from the top bar.", "2.0.0-beta.1")],
    "r4n.atelier": [("atelier_main.png", "main.jpg", "Spectrum and Bridge", "A tube, EQ, compressor and delay chain on the Bridge, with the live spectrum and readout.", "1.0.0"),
                    ("atelier_eq.png", "eq.jpg", "Parametric EQ block", "The EQ block editor with five bands.", "1.0.0")],
    "r4n.cry":     [("cry_v110_follow_ledon.png", "v110.jpg", "Cry 1.1.0 panel", "PITCH, FORMANT (follow) and IN/OUT.", "1.1.0"),
                    ("cry_v100_hold_ledon.png", "v100.jpg", "Cry 1.0.0 panel", "PITCH, FORMANT (hold) and IN/OUT.", "1.0.0")],
    "r4n.ih1":     [("ih1_grain_engine.png", "editor.jpg", "Shaping an effect", "Grain Engine staged on the left while it plays, the formation in the centre and the committed chain below.", "1.0.0"),
                    ("ih1_presets.png", "presets.jpg", "Preset browser", "Preset categories with search, notes and save, rename and delete.", "1.0.0"),
                    ("ih1_fx_menu.png", "fx-menu.jpg", "Choosing an effect", "The effect menu, grouped by family, with a description of the highlighted effect.", "1.0.0")],
    "r4n.kural":   [("kural_harmony.png", "harmony.jpg", "Harmony", "Your vocal and two harmony voices on the pitch screen, with the tuning and voice controls.", "1.0.0"),
                    ("kural_effects.png", "effects.jpg", "Effects", "The effects page: tone, dynamics, mutate, delay, reverb and stereo.", "1.0.0")],
    "r4n.thudi":   [("thudi_gui_default_size.png", "main.jpg", "Pads and voice screen", "Sixteen synth pads and the voice screen at the default size.", "1.0.0"),
                    ("thudi_gui_kits.png", "kits.jpg", "Factory kits", "Browsing the factory kits.", "1.0.0")],
    "r4n.x":       [("x_after_main.jpg", "main.jpg", "Main page", "The VANTA unit with the preset list, tube and main controls.", "1.0.0"),
                    ("x_after_adv.jpg", "advanced.jpg", "Advanced page", "Advanced controls with the waveform display.", "1.0.0")],
}

SOURCES = {
    "anbu2_panel.png": "R4N-WAV/anbu@4c90b3b (Anbu 2.0.0-beta.1 source): AnbuSnapshot (Tests/AnbuSnapshot.cpp, ANBU_BUILD_SNAPSHOT=ON) 'out.png 2 panel', Linux/xvfb",
    "anbu2_limit.png": "same build: AnbuSnapshot 'out.png 2 limit' (Limit and Auto Gain on, meter fed 8 dB)",
    "anbu2_menu.png": "same build: AnbuSnapshot 'out.png 2 menu' (preset browser open)",
    "atelier_main.png": "R4N-WAV/Sonic-Lab@7fd3cbb8ae45 (Atelier 1.0.0 source): tests/Snapshot.cpp target atelier_snapshot, main.png, with the CI fonts",
    "atelier_eq.png": "same run, eq.png",
    "cry_v110_follow_ledon.png": "R4N-WAV/cry-vst@28f5947 (Cry 1.1.0 source): docs/v1.1.0/editor/v110_follow_ledon.png",
    "cry_v100_hold_ledon.png": "R4N-WAV/cry-vst@28f5947: docs/v1.1.0/editor/v100_hold_ledon.png",
    "ih1_grain_engine.png": "R4N-WAV/ih1@bad885d (IH1 1.0.0 source): ih1_uitest with IH1_SNAPSHOT_DIR and IH1_NO_OPENGL=1 (software formation), v21_editor_grain_engine.png; all UI checks passed",
    "ih1_presets.png": "same run: v6_presets_1600x1000.png",
    "ih1_fx_menu.png": "same run: v6_fx_menu_1600x1000.png",
    "kural_harmony.png": "R4N-WAV/Kural@e7e20c2 (Kural 1.0.0 source): KuralSnapshot (Tests/KuralSnapshot.cpp) 'out.png 2'",
    "kural_effects.png": "same build: KuralSnapshot 'out.png 2 4.9 \"\" 1' (effects page)",
    "thudi_gui_glow.png": "R4N-WAV/thudi branch ci-results@0f9fc6f, CI results for f05e26f, whose plug-in source is identical to Thudi 1.0.0 (b80ff41): thudi_gui_glow.png",
    "thudi_gui_default_size.png": "same: thudi_gui_default_size.png",
    "thudi_gui_kits.png": "same: thudi_gui_kits.png",
    "x_after_main.jpg": "R4N-WAV/xbass@e7ded83 (X 1.0.0 source): Documentation/ui_0.5.2/after_main.jpg (UI of the 0.5.2 source that 1.0.0 numbers)",
    "x_after_adv.jpg": "R4N-WAV/xbass@e7ded83: Documentation/ui_0.5.2/after_adv.jpg",
}


def load(src: str, folder: Path) -> Image.Image:
    p = ROOT / "catalog" / "art" / src[8:] if src.startswith("catalog:") else folder / src
    return Image.open(p).convert("RGB")


def feather_mask(size, radius):
    m = Image.new("L", size, 0)
    ImageDraw.Draw(m).rectangle((radius, radius, size[0] - radius - 1, size[1] - radius - 1), fill=255)
    return m.filter(ImageFilter.GaussianBlur(radius / 2))


def neethi_canvas(card: Image.Image) -> Image.Image:
    """The card's own background: its left-edge colour column (dark top to deep rose bottom), stretched to 16:10."""
    col = card.crop((4, 0, 5, card.height)).resize((1, COVER[1]), Image.LANCZOS)
    return col.resize(COVER, Image.NEAREST)


def make_cover(pid, spec, folder):
    src, box, logos, _ = spec
    base = load(src, folder)
    if box is None:
        im = neethi_canvas(base)
    else:
        crop = base.crop(box)
        assert abs(crop.width / crop.height - 1.6) < 0.01, f"{pid}: crop is {crop.width / crop.height:.3f}, not 16:10"
        im = crop.resize(COVER, Image.LANCZOS)
    for lsrc, lbox, (x, y), h in logos:
        part = load(lsrc, folder).crop(lbox)
        part = part.resize((round(part.width * h / part.height), h), Image.LANCZOS)
        im.paste(part, (x, y), feather_mask(part.size, max(4, h // 12)))
    return im


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--sources", required=True)
    a = ap.parse_args()
    folder = Path(a.sources)
    covers = ROOT / "catalog" / "covers"
    covers.mkdir(parents=True, exist_ok=True)
    index = {"covers": {}, "screenshots": {}}
    for pid, spec in COVERS.items():
        out = covers / f"{pid}.jpg"
        make_cover(pid, spec, folder).save(out, quality=88, optimize=True, progressive=False)
        index["covers"][pid] = {"source": SOURCES.get(spec[0], spec[0]), "crop": spec[1], "logo": spec[3],
                                "sha256": hashlib.sha256(out.read_bytes()).hexdigest()}
    for pid, src in KEEP.items():
        out = covers / f"{pid}.jpg"
        shutil.copyfile(ROOT / "catalog" / "art" / src[8:], out)
        index["covers"][pid] = {"source": src + " (unchanged)", "crop": None, "logo": "in the original cover",
                                "sha256": hashlib.sha256(out.read_bytes()).hexdigest()}
    media = ROOT / "catalog" / "media"
    for d in media.iterdir() if media.is_dir() else []:
        if d.is_dir() and d.name not in SHOTS:
            shutil.rmtree(d)
    for pid, shots in SHOTS.items():
        d = media / pid
        if d.is_dir():
            shutil.rmtree(d)
        d.mkdir(parents=True)
        lst = []
        for src, name, title, caption, version in shots:
            im = load(src, folder)
            if im.width > SHOT_MAX:
                im = im.resize((SHOT_MAX, round(im.height * SHOT_MAX / im.width)), Image.LANCZOS)
            im.save(d / name, quality=88, optimize=True)
            data = (d / name).read_bytes()
            lst.append({"name": name, "title": title, "caption": caption, "version": version, "width": im.width, "height": im.height,
                        "sha256": hashlib.sha256(data).hexdigest(), "size": len(data), "source": SOURCES.get(src, src)})
        index["screenshots"][pid] = lst
    index["covers"] = dict(sorted(index["covers"].items()))
    (media / "index.json").write_text(json.dumps(index, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print("covers:", sorted(index["covers"]), "screenshots:", {k: len(v) for k, v in index["screenshots"].items()})


if __name__ == "__main__":
    main()
