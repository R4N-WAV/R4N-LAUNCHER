# Sources of the product covers

`catalog/tools/make_covers.py` builds every cover from these files; `catalog/tools/make_pages.py` then writes the
pages. Each cover's provenance is recorded in its page (`assets.cover.provenance`).

| File | From | Licence |
|---|---|---|
| `fonts/catamaran800.ttf`, `fonts/barlow600.ttf`, `fonts/barlow700.ttf` | R4N-WAV/anbu@497f1d2 `Resources/ui` (the fonts Anbu and Kural draw their marks with) | SIL Open Font License 1.1 |
| `fonts/ArchivoExpanded-600.ttf` | Archivo (Omnibus-Type, Google Fonts, wdth 125 wght 600): the panel print of Anbu 2 (4 UI KIT panel typography), used on its cover | SIL Open Font License 1.1 |
| `fonts/BarlowCondensed-SemiBold.ttf` | R4N-WAV/thudi@b80ff41 `assets/fonts` | SIL Open Font License 1.1 |
| `fonts/CormorantGaramond-Italic-wght.ttf` | google/fonts `ofl/cormorantgaramond` (the font Atelier's build fetches for its header) | SIL Open Font License 1.1 |
| `fonts/Inter-Bold.otf`, `fonts/Inter-SemiBold.otf` | Inter 4 (rsms/inter, Debian `fonts-inter`): the interim MQ-5 lockup, after the label on MQ-5's panel renders | SIL Open Font License 1.1 |
| `fonts/XPantograph-Bold.ttf` | R4N-WAV/xbass@e7ded83 `Resources/Fonts` | SIL Open Font License 1.1 (`Resources/Fonts/OFL.txt` there) |
| `marks/cry-logo.png` | R4N-WAV/cry-vst@28f5947 `ui/out/logo_cry.png` (Cry 1.1.0) | R4N product mark |
| `marks/ninaivu_dot_echo.png` | R4N-WAV/Ninaivu 0.2.0 `ui/studio/logo.py` (`prints("halftone")`), letterforms from Anek Tamil Expanded (SIL OFL 1.1) | R4N product mark |
| `marks/thudi-tamil.svg` | R4N-WAV/thudi@b80ff41 `assets/logo/thudi_tamil.svg` | R4N product mark |
| `marks/ih1-installer-art.png` | R4N-WAV/ih1@bad885d `installer/branding/wizard_246x471.bmp` | R4N product art |

Open asset requests (interim treatments are marked INTERIM in the cover provenance):
- **IH1:** the approved IH1 mark as a vector or a 1200 px master (the cover sets the name to the spec in its editor code).
- **Isai:** the approved name plate / mark master (Isai's source is private; the plate is re-set from the approved art).
- **Neethi:** the approved mark master (re-set from the approved art in the same typefaces).
- **MQ-5:** the approved MQ-5 mark, and the panel finish (MQ-5 `docs/OWNER_QUESTIONS.md` Q2). The interim cover sets
  the panel's "R4N  MQ-5" label in Inter on the midnight finish; change `mq5()` in `make_covers.py` when they are chosen.
