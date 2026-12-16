# Brand assets for the launcher

The launcher follows **4 UI KIT** (`R4N-WAV/4-UI-KIT`, `rules/BRAND.md`, `tokens/brand.json`):

- The logo is R4N's blackletter **4**, used exactly as supplied: never redrawn, never replaced by a font glyph,
  and nothing (not "Audio") is appended to the artwork. White on dark surfaces, black on light ones.
- The vendor name is **4 Audio** (text only); the app is the **4 Audio Launcher**.

`kit/4_white.png` and `kit/4_black.png` are byte-for-byte copies of the kit's `assets/brand/` files
(kit commit `9bc5cc37`, 4 UI KIT 1.5.1; SHA-256 of `4_white.png` `16c3f960…4e45f22`). Do not edit them: take
new copies from the kit.

`make_brand.py` only **places** that artwork: scaled (never reshaped) and centred on the launcher's dark surface
(#161616) for the app icon, the phone web app icons and the setup wizard image. Run it from the repository root:

```bash
python3 brand/make_brand.py
```

The title bar and About panel use `src/R4N.Launcher/Assets/4_white.png` (the kit file itself) beside the name set
in the kit's bar typeface, Archivo Narrow SemiBold (`src/R4N.Launcher/Assets/Fonts`, SIL Open Font License).

Per the kit, the 4 starts to close up at 16 px and reads from 24 px; the small icon sizes are plain downscales
(no optical correction: a corrected variant needs the owner's approval, rule B7).
