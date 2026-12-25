#!/usr/bin/env python3
"""Product pages for every catalog product (Data Pack §5): catalog/presentation/<productId>.json plus the media
they reference in catalog/presentation/assets/<productId>/.

The copy below is reviewed publisher text. Every feature names a control as the shipping build labels it, checked
in the product's source at the release commit (named in "source"); nothing describes a control the build does not
have, and no DSP figures are invented. Screenshots are captures of the shipping UI made from the release commit
(provenance recorded per asset, carried over from catalog/media/index.json); each is attested for the release the
page describes. Products with private source say what is missing instead of padding.

Run from the repository root after make_covers.py:  python3 catalog/tools/make_pages.py
The same files are packaged into the launcher (offline baseline) and published in the signed catalog by
build_feed.py; a page change gets a new revision.
"""
from __future__ import annotations

import hashlib
import json
import shutil
import sys
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
PRES = ROOT / "catalog" / "presentation"
ASSETS = PRES / "assets"
MEDIA = ROOT / "catalog" / "media"
sys.path.insert(0, str(Path(__file__).parent))
import make_covers  # noqa: E402

FACTS_WIN = "VST3 plug-in for Windows 10 (version 1809 or later) and Windows 11, 64-bit"

# release each page describes: the catalog buildId and the (corrected) version
RELEASES = {
    "r4n.anbu": ("r4n.anbu@2.0.0-beta.1+4c90b3b5a3c1.bc098d768ac6", "2.0.0-beta.1"),
    "r4n.atelier": ("r4n.atelier@1.0.0+7fd3cbb8ae45.66a292be51d9", "0.4.0"),
    "r4n.cry": ("r4n.cry@1.1.0+28f59474a041.6f18f2efdaef", "1.1.0"),
    "r4n.ih1": ("r4n.ih1@1.0.0+bad885debfbb.900f423861e3", "0.6.0"),
    "r4n.isai": ("r4n.isai@1.0.0+2043922e0379.aae817647267", "1.0.0"),
    "r4n.kural": ("r4n.kural@2.0.0-beta.1+3af0ce67cbd9.2b00be496842", "2.0.0-beta.1"),
    "r4n.mq5": ("r4n.mq5@0.2.0-beta.2+7017d268cddf.0050858c9019", "0.2.0-beta.2"),
    "r4n.neethi": ("r4n.neethi@1.0.0+40adbedda9f4.3bb7e6fa31aa", "1.0.0"),
    "r4n.ninaivu": ("r4n.ninaivu@0.4.0+0a0b50744f37.c301b527f039", "0.4.0"),
    "r4n.thudi": ("r4n.thudi@1.0.0+b80ff41da30e.9578f76be535", "1.0.0"),
    "r4n.x": ("r4n.x@1.0.0+e7ded83067e2.7a417583ec9b", "0.5.2"),
}

PAGES = {
    "r4n.ninaivu": {
        "revision": 4,
        "purpose": "A tape delay with a slot in its echo path: five cartridges (Ripple, Resonance, Fold, Grain and Pitch) change what every repeat becomes.",
        "features": [
            ("time", "Set the echo", "TIME · FREE / SYNC · Space",
             "In SYNC the big TIME knob clicks between note values from 1/64 to 1/1, with T, straight and D beside it; in FREE it runs from 5 ms to 4 s. SINGLE, DUAL (separate TIME L and TIME R) and PING PONG place the repeats; NUDGE shifts a synced echo by up to 25 ms. Space, in the ⋯ menu, opens a SINGLE echo around the voice: a little early on the left, a little late on the right."),
            ("tape", "Shape the repeats", "FEEDBACK · SATURATION · LOW CUT · HIGH CUT",
             "FEEDBACK sets how long the echoes last. SATURATION leaves soft words clean and thickens the loud ones, more as you turn it up. LOW CUT and HIGH CUT darken or thin each pass, WIDTH spreads them and DUCK pulls the echoes down while you play. MIX sets the balance with the dry signal."),
            ("cartridges", "Insert a cartridge", "RIPPLE · RESONANCE · FOLD · GRAIN · PITCH",
             "A key above the slot slides its cartridge in and switches it on; ON takes it out again. Ripple spreads a repeat into a cluster, Resonance rings at the note on its glass meter, Fold turns time back on itself, Grain scatters and keeps held notes whole, Pitch shifts. AMOUNT blends it in at a steady level."),
            ("route", "Change the repeats once, or again and again", "OUTPUT ONLY · IN FEEDBACK",
             "OUTPUT ONLY gives every repeat the same effect. IN FEEDBACK sends each repeat through the cartridge again, so a pitch throw keeps falling and a grain cloud keeps spreading."),
        ],
        "gallery": [("panel", "panel.jpg", "The panel", "DUAL and SYNC with the Resonance cartridge seated: its glass meter stands at A3.",
                     "Ninaivu's pistachio panel: four cream pointer knobs, a row of dark green round knobs, the Tamil logo with a trail of dots, and an orange Resonance cartridge with a lit note meter in the slot on the right."),
                    ("pitch", "pitch.jpg", "Pitch cartridge", "The Pitch cartridge in the slot, with TIME in milliseconds (FREE).",
                     "The same panel with a magenta Pitch cartridge showing a rising stepped line and the SHIFT, FINE and FORMANT knobs."),
                    ("presets", "presets.jpg", "Presets", "The preset browser that opens from the top bar: 29 factory presets in five banks, your own presets, search.",
                     "A light browser over the panel listing the categories Slap, Throws, Cartridges, Cartridge Tour, Vocal Space and User.")],
        "facts": [FACTS_WIN, "Projects saved with an earlier version keep their sound; the ⋯ menu switches them to the new one and back", "0.3.0 does not open projects saved with the new sound", "Right-click a knob to type its value", "34 automatable parameters; stereo or mono; no added latency"],
        "source": "R4N-WAV/Ninaivu@0a0b507 (v0.4.0): engine/include/ninaivu/params.hpp (parameters), presets/src/presets.cpp (factory presets), plugin/source/faceplate.cpp and editor.cpp (panel, top bar, Space), docs/reports/V0.4.0_REPORT.md",
        "missing": "Ninaivu 0.4.0 has not yet been checked in FL Studio or other hosts, and no listening examples have been published.",
    },
    "r4n.anbu": {
        "revision": 2,
        "purpose": "Levels a vocal the way an optical compressor does and thickens it with colour, in a slim 500-series strip.",
        "features": [
            ("peak-reduction", "Even out a performance", "PEAK REDUCTION",
             "Turn PEAK REDUCTION up until the loud phrases sit with the quiet ones. The needle meter shows the gain reduction; the release follows the material like an opto cell. At high settings the bass of a kick or an 808 stays in proportion."),
            ("color", "Add body without EQ", "COLOR",
             "COLOR adds harmonics under the voice: at 0 it is clean, around the middle a thin vocal gets fuller and closer, and at the top it saturates audibly."),
            ("compress-limit", "Choose how it catches peaks", "COMPRESS / LIMIT",
             "COMPRESS keeps the gentle, program-dependent levelling. LIMIT is steeper and holds every peak at or below -1 dBFS, even with OUTPUT turned up."),
            ("auto-gain", "Compare at the same loudness", "AUTO GAIN",
             "With AUTO GAIN on, Anbu matches its output loudness to its input, so you hear the levelling and colour rather than a level change; it does not jump up when you turn PEAK REDUCTION down. MIX blends in the untouched voice, exactly in time."),
        ],
        "featuresRemoved": ["noise", "oversampling", "phase", "analyser"],   # 1.0 controls that 2.0 no longer has
        "gallery": [("panel", "panel.jpg", "The strip", "The whole panel: the GR meter, PEAK REDUCTION with COMPRESS / LIMIT, then INPUT, COLOR, OUTPUT, MIX and AUTO GAIN, under the top bar.",
                     "Anbu's ivory 500-series strip: a needle meter, a large PEAK REDUCTION knob beside the COMPRESS and LIMIT buttons, and an oxblood panel with INPUT, COLOR, OUTPUT, MIX and AUTO GAIN."),
                    ("limit", "limit.jpg", "Limit and Auto Gain", "LIMIT and AUTO GAIN switched on, the needle reading 8 dB of gain reduction.",
                     "Anbu's panel with the LIMIT and AUTO GAIN lamps lit and the meter needle at 8 dB."),
                    ("presets", "presets.jpg", "Presets", "The preset browser that opens from the top bar: search, factory and user presets by category.",
                     "Anbu's preset browser over the panel, listing the categories Vocals, Instruments, Mix & Master, Color and Creative.")],
        "facts": [FACTS_WIN, "Fixed linear-phase oversampling; 109 samples of latency at 48 kHz, compensated by the host", "Also built for macOS (VST3 and Audio Unit) by its own repository"],
        "source": "R4N-WAV/anbu@4c90b3b: Source/PluginProcessor.cpp (parameters Peak Reduction, Color, Input, Output, Mix, Mode Compress/Limit, Bypass, Auto Gain), Source/PluginEditor.cpp",
        "missing": "No listening examples have been published for Anbu yet.",
    },
    "r4n.atelier": {
        "purpose": "A workbench for building a sound from blocks, watching what each block does, and keeping the recipe.",
        "features": [
            ("bridge", "Build the chain on the Bridge", "Bridge",
             "Drop blocks such as Tube Stage, Parametric EQ, Compressor, Delay or Pitch onto the Bridge and wire them in the order you want to hear. Every block draws a picture of what it is doing to the signal."),
            ("spectrum", "See what changed", "Spectrum",
             "The spectrum overlays input and output while it plays, so a boost, a cut or added harmonics show up the moment you hear them. Exact values can be typed in with a double-click."),
            ("ab", "Judge it fairly", "A/B (B = dry) · Gain match",
             "A/B flips between the processed chain and the dry signal; Gain match levels the two so louder does not sound better by accident."),
            ("blueprint", "Keep the recipe", "Export Blueprint",
             "Export Blueprint writes the chain, its settings and measurements to a documented sheet you can rebuild the sound from later. A sidechain key input lets blocks react to another track."),
        ],
        "gallery": [("main", "main.jpg", "Spectrum and Bridge", "A tube, EQ, compressor and delay chain on the Bridge, with the live spectrum and readout.",
                     "Atelier on cream paper: a spectrum graph at the top and a node chain of Generator, Tube Stage, Parametric EQ, Compressor and Delay below."),
                    ("eq", "eq.jpg", "Parametric EQ block", "The EQ block editor with five bands.",
                     "Atelier's EQ block editor showing five bands on a response curve.")],
        "facts": [FACTS_WIN, "Sidechain key input"],
        "source": "R4N-WAV/Sonic-Lab@7fd3cbb: plugin/Source (Bridge, block views, Blueprint.cpp, A/B (B = dry), Gain match); release notes of 0.4",
        "missing": "No listening examples have been published for Atelier yet.",
    },
    "r4n.cry": {
        "purpose": "Bends a voice or instrument up or down by up to an octave, keeping or moving its character as you choose.",
        "features": [
            ("pitch", "Move the pitch", "PITCH",
             "Turn PITCH to shift by up to 12 semitones either way. Small moves thicken or detune a part; big ones make a new harmony or a creature voice."),
            ("formant", "Keep the voice, or let it change", "FORMANT · HOLD / FOLLOW",
             "On HOLD the vowel colour stays where it was while the pitch moves, so a shifted vocal still sounds like the same singer. On FOLLOW the character moves with the pitch, like speeding up or slowing down a tape."),
            ("inout", "Hear it against the dry signal", "IN/OUT",
             "IN/OUT switches the effect in and out; the light shows when Cry is processing."),
        ],
        "gallery": [("follow", "v110_follow_ledon.png", "FORMANT on FOLLOW", "Cry 1.1.0 with FORMANT on FOLLOW and the effect in.",
                     "Cry's blue hardware panel: the PITCH dial in the centre, the FORMANT lever set to FOLLOW, and the IN/OUT light on."),
                    ("hold", "v110_hold_ledon.png", "FORMANT on HOLD", "The same panel with FORMANT on HOLD.",
                     "Cry's panel with the FORMANT lever set to HOLD and the IN/OUT light on."),
                    ("bypassed", "v110_follow_ledoff.png", "Effect out", "IN/OUT switched off: the light is dark and the signal passes untouched.",
                     "Cry's panel with the IN/OUT light off.")],
        "facts": [FACTS_WIN, "1.1.0 renders about 4 inverse FFTs per hop instead of about 270 in 1.0.0"],
        "source": "R4N-WAV/cry-vst@28f5947 (1.1.0): editor captures docs/v1.1.0/editor, controls PITCH, FORMANT (hold/follow), IN/OUT; docs/v1.1.0/REPORT.md",
        "missing": "No listening examples have been published for Cry yet. Cry 1.6.0 is published as a pre-release; its own page (features and screenshots of 1.6.0) has not been written yet, so this page describes 1.1.0.",
        "revision": 2,
    },
    "r4n.ih1": {
        "purpose": "A multi-effect you play like an instrument: shape an effect while it runs, then commit it to a chain that stays as you made it.",
        "features": [
            ("stage", "Shape an effect while it plays", "Staged effect",
             "Choose an effect, such as the Grain Engine, and move its controls while the audio runs through it. The formation in the centre draws what the effect is doing to the sound."),
            ("commit", "Commit, don't fiddle", "COMMIT",
             "COMMIT freezes the staged effect into the chain below. Committed effects can be reordered or deleted but not edited, so decisions stay made and the chain keeps its character."),
            ("safety", "Keep the output safe", "Output Safety · Safety Ceiling",
             "Output Safety with Guard or True Peak and a Safety Ceiling stops runaway feedback or grain bursts from reaching your monitors. Input Gain, Output Gain and Global Mix set the overall level and blend."),
            ("presets", "Start from 245 presets", "Preset browser",
             "The preset browser groups presets by category, with search and notes, and saves, renames or deletes your own."),
        ],
        "gallery": [("editor", "editor.jpg", "Shaping an effect", "Grain Engine staged on the left while it plays, the formation in the centre and the committed chain below.",
                     "IH1's dark editor: Grain Engine controls on the left, a purple cloud-like formation in the middle, COMMIT and RESET below."),
                    ("presets", "presets.jpg", "Preset browser", "Preset categories with search, notes and save, rename and delete.",
                     "IH1's preset browser with categories and a search field."),
                    ("fx-menu", "fx-menu.jpg", "Choosing an effect", "The effect menu, grouped by family, with a description of the highlighted effect.",
                     "IH1's effect menu grouped by family.")],
        "facts": [FACTS_WIN, "Also installs a standalone app for trying IH1 without a DAW"],
        "source": "R4N-WAV/ih1@bad885d (the 0.6.0 build): plugin/Source (PluginEditor.cpp, parameters Input Gain, Output Gain, Global Mix, Output Safety Off/Guard/True Peak, Safety Ceiling, Solo FX, Mute FX), installer/IH1.iss",
        "missing": "No listening examples have been published for IH1 yet.",
    },
    "r4n.isai": {
        "purpose": "An analogue-style polysynth for pads, leads and basses, with an arpeggiator and 224 factory sounds to start from.",
        "features": [
            ("voices", "Play chords and wide pads", "Up to 16 voices",
             "Isai plays up to 16 voices, so held chords and long pad releases do not cut each other off."),
            ("modulation", "Make sounds move", "Modulation matrix",
             "The modulation matrix connects sources such as envelopes to destinations across the synth, so a sound can open up, wobble or swell as you play."),
            ("arp", "Turn a chord into a pattern", "Arpeggiator",
             "The arpeggiator plays held notes as a pattern with its own rate and octave range; latch it to keep the pattern going hands-free."),
        ],
        "gallery": [],
        "facts": [FACTS_WIN, "224 factory sounds"],
        "source": "R4N-WAV/R4N-LAUNCHER catalog description and the Isai distribution release notes (the source repository is private)",
        "missing": "Isai's source is private: the controls named here come from its published description and could not be checked against the build, and no screenshots or listening examples have been published yet.",
    },
    "r4n.kural": {
        "revision": 2,
        "purpose": "Puts one voice in tune in the key you choose, and sings harmonies with it when you want them.",
        "features": [
            ("source-key", "Tell it what is singing", "INPUT · KEY · SCALE",
             "Pick the song's KEY and SCALE, and in INPUT what is singing or playing, from Soprano to Bass Instrument. INPUT helps the pitch detection choose the right octave; it never transposes. Auto suits most voices."),
            ("tune", "Natural or hard tuning", "Natural · Hard · RETUNE SPEED · VIBRATO KEPT",
             "A new instance tunes at once. Natural puts each note in tune and keeps vibrato and scoops; Hard is the instant, stepped sound. RETUNE SPEED sets how quickly notes are pulled in, and VIBRATO KEPT how much of the singer's motion stays."),
            ("voices", "Add harmony parts", "Interval · Octave · FINE · FORMANT · PAN",
             "Switch the harmonies on and up to four voices sing along the scale. Each has its own interval, octave, level, pan, fine tuning and formant; DUET adds a second singer on the lead's own line."),
            ("effects", "Finish the vocal", "EFFECTS page",
             "The effects page adds tone, dynamics, Mutate, delay, reverb and stereo width without leaving the plug-in."),
        ],
        "gallery": [("tune", "tune.jpg", "Tuning a lead", "A new instance: Input Type, Key and Scale in the top bar, the tuned lead on the pitch screen.",
                     "Kural's window: a top bar with preset, INPUT, KEY and SCALE menus, a dark blue pitch screen with one bright lead line, the TUNE panel with a large retune knob, and dimmed harmony voices below."),
                    ("harmony", "harmony.jpg", "Harmony", "The preset Two-Part Tide: a tuned lead with a harmony voice above and one below.",
                     "The same window with the lead line and two thinner harmony lines on the pitch screen, and two of four voice strips switched on."),
                    ("effects", "effects.jpg", "Effects", "The effects page: tone, dynamics, mutate, delay, reverb and stereo.",
                     "Kural's effects page with tone, dynamics, mutate, delay, reverb and stereo sections.")],
        "facts": [FACTS_WIN, "About 31 ms of latency, reported to the host", "Projects and presets from Kural 1.0 keep their sound until you upgrade them"],
        "source": "R4N-WAV/Kural@3af0ce6 (v2.0.0-beta.1): Source/Params.cpp (parameters), Source/PluginEditor.cpp (labels), CHANGELOG.md, docs/2.0.0-beta.1.md",
        "missing": "This beta has not yet been checked in FL Studio or other hosts, or by ear, and no listening examples have been published.",
    },
    "r4n.mq5": {
        "purpose": "Five bands of EQ that can each become a pump, a compressor or expander, or a clipper or declipper, so tone and dynamics are shaped in one place.",
        "features": [
            ("spectrum", "See what you are shaping", "Display",
             "The white display shows your audio's spectrum as it plays: the input as a faint field and the output brighter on top, under the EQ curve. Click the range at its top left to step through ±3, 6, 12, 18 and 24 dB."),
            ("module-curves", "Watch each module work", "PUMP · COMP · CLIP curves",
             "Every band in PUMP, COMP or CLIP mode draws its own curve in its colour: amber for PUMP, blue for COMP, green for EXPAND, red for CLIP, violet for DECLIP. A pump curve sits flat and dips on the beat; a compressor's curve moves with the gain it takes away."),
            ("modes", "Give every band its own job", "EQ · PUMP · COMP · CLIP",
             "Each of the five bands has a mode selector. AMOUNT is the band's main knob in every mode, with FREQUENCY and Q below it; its numbered scale changes with the mode, in dB for EQ and PUMP and in percent for COMP and CLIP. B1 has a SHELF/HP lever and B5 a SHELF/LP lever."),
            ("dial", "Dial in by the numbers", "Knobs",
             "There are no readouts: read each knob against the numbers printed around it. Knobs turn slowly for accuracy, Shift for finer steps; double-click resets, right-click lets you type a value."),
            ("settings", "Fine-tune a band", "SETTINGS",
             "The button under each band names its mode, such as PUMP SETTINGS, and opens the band bar over the display: Channel, and for PUMP its Rate, Timing, Attack, Release and Offset, for COMP the Makeup, for CLIP the Softness and Containment."),
        ],
        "gallery": [("live", "live.jpg", "Playing", "Audio playing: the input and output spectrum on the display, band 2's PUMP curve dipping in amber and band 4's COMP curve in blue.",
                     "MQ-5's black panel with a white display showing a grey spectrum, a white EQ curve, an amber pump curve dipping at the low end and a blue compressor curve; below, five columns of black knobs with numbered white scales."),
                    ("settings", "settings.jpg", "Band settings", "PUMP SETTINGS on band 2: the band bar over the display, in black and white.",
                     "The black panel with the band bar open on the display: Band 2 in PUMP mode with Channel, Rate, Timing, Attack, Release and Offset.")],
        "facts": [FACTS_WIN, "93 automatable parameters; Input, Output, Auto Gain and Bypass for the whole unit",
                  "Fixed latency, reported to the host (353 samples at 48 kHz)"],
        "source": "R4N-WAV/MQ-5@7017d26 (v0.2.0-beta.2): src/vst3/mq5_editor_win.cpp (panel, numbered scales, display, band bar), src/vst3/mq5_live.h, src/engine/params.h, docs/RELEASE_v0.2.0-beta.2.md; screenshots captured from the released MQ-5.vst3",
        "missing": "MQ-5 0.2.0-beta.2 is a beta: it has not yet been checked in every host, and no listening examples have been published.",
        "revision": 3,
    },
    "r4n.neethi": {
        "purpose": "Nudges the overall tone of a mix toward the balance of white, pink or brown noise, by as much or as little as you like.",
        "features": [
            ("target", "Choose the balance to aim for", "WHITE · PINK · BROWN",
             "White keeps the top end bright, pink is the familiar balanced slope, brown leans darker and heavier. Neethi compares the mix with that tilt."),
            ("amount", "Decide how far to go", None,
             "A small amount gently corrects a mix that leans too bright or too dull; more pulls it firmly toward the chosen tilt."),
        ],
        "gallery": [],
        "facts": [FACTS_WIN],
        "source": "R4N-WAV/R4N-LAUNCHER catalog description and the Neethi distribution release notes (the source repository is private)",
        "missing": "Neethi's source is private: the control names here follow its published description and could not be checked against the build, and no screenshots or listening examples have been published yet.",
    },
    "r4n.thudi": {
        "purpose": "Synthesises a full drum kit with no samples: every one of 16 pads is its own small synthesizer.",
        "features": [
            ("pads", "Sixteen synth voices", "16 pads",
             "Each pad layers tone, noise, metal and body, so a kick, a clap or a hat is built from scratch and can be bent into something new rather than picked from a library."),
            ("character", "Give each pad its own grit", "Drive · Crush · Tape",
             "Every pad has its own character chain: oversampled drive, crush above a crossover so the low end stays solid, chorus and width that keep the bass mono, tape and cuts."),
            ("kits", "Start from a kit", "Factory kits",
             "Three factory kits, RHYNO, 808 CLASSIC and GRIT LAB, plus 48 pad presets give you a working kit in one click."),
            ("outs", "Mix pads separately", "16 stereo outputs",
             "Send pads to their own outputs to process the kick, snare and hats on separate mixer tracks in your DAW."),
        ],
        "gallery": [("main", "main.jpg", "Pads and voice screen", "Sixteen synth pads and the voice screen at the default size.",
                     "Thudi's dark hardware panel: a blue voice screen at the top and four rows of grey pads below."),
                    ("kits", "kits.jpg", "Factory kits", "Browsing the factory kits.",
                     "Thudi's voice screen listing the factory kits.")],
        "facts": [FACTS_WIN, "1,088 automatable parameters"],
        "source": "R4N-WAV/thudi@b80ff41: README.md (layers, character chain, 1 088 parameters, 16 stereo outs), presets/factory (RHYNO, 808 CLASSIC, GRIT LAB, 48 pad presets)",
        "missing": "No listening examples have been published for Thudi yet.",
    },
    "r4n.x": {
        "purpose": "A bass instrument for 808s, held subs, analogue and digital basses and plucked strings, built to sit under a mix.",
        "features": [
            ("main", "Shape the bass with three knobs", "WEIGHT · BITE · MOTION",
             "WEIGHT, BITE and MOTION are the three big knobs on the unit: weight for the body of the note, bite for the edge that carries on small speakers, and motion for tape wow on the upper partials, so held notes move."),
            ("release", "Set how notes end", "RELEASE",
             "RELEASE sets the tail of each engine, from a tight stop for busy patterns to a long 808 decay."),
            ("sub-lock", "Keep the sub where it belongs", "Sub Lock",
             "The filter, low-pass, band-pass or a four-pole ladder, holds its bass through resonance, and Sub Lock keeps the fundamental steady up to 150 Hz while you shape the top."),
            ("presets", "132 presets to start from", "Preset list",
             "The preset list covers foundations, plucked and fretless basses, string models and 32 new 808s, sorted by engine."),
        ],
        "gallery": [("main", "main.jpg", "Main page", "The VANTA unit with the preset list, tube and main controls.",
                     "X's cream VANTA unit: the preset list on the left, a glass tube in the middle and the WEIGHT, BITE and MOTION knobs on the right."),
                    ("advanced", "advanced.jpg", "Advanced page", "Advanced controls with the waveform display.",
                     "X's advanced page with detailed controls and a waveform display.")],
        "facts": [FACTS_WIN, "Constant latency of 16 samples", "Opens projects saved with 0.5.x"],
        "source": "R4N-WAV/xbass@e7ded83 (the 0.5.2 build): Source/Plugin/Parameters.cpp (Weight, Bite, Motion, Release, Sub Lock, Filter), Source/UI/VantaAbout.h",
        "missing": "No listening examples have been published for X yet.",
    },
}

GALLERY_SOURCES: dict[str, Path] = {}   # every capture lives in catalog/media/<productId>
TINTS = {"r4n.anbu": "#7A2021", "r4n.atelier": "#AB8954", "r4n.cry": "#3E66D6", "r4n.ih1": "#7A62C8", "r4n.isai": "#B8893E",
         "r4n.kural": "#1F6F86", "r4n.mq5": "#2A2A2C", "r4n.neethi": "#D8488A", "r4n.ninaivu": "#ACC5A2", "r4n.thudi": "#BA5442", "r4n.x": "#A89E88"}


# a product whose colour scheme changed after the first covers gets a new brand revision (and a new cover)
BRANDS = {"r4n.mq5": "mq5-2026-12c", "r4n.anbu": "anbu-2026-12b", "r4n.ninaivu": "ninaivu-2026-12b"}   # anbu-2026-12b: the ivory / oxblood 2.0 face


def media_provenance(pid: str, name: str) -> str:
    idx = json.loads((MEDIA / "index.json").read_text(encoding="utf-8"))
    for x in idx.get("screenshots", {}).get(pid, []):
        if x["name"] == name:
            return x.get("source", "")
    return ""


def asset(pid: str, file: Path, kind: str, provenance: str, brand: str | None = None) -> dict:
    data = file.read_bytes()
    w, h = Image.open(file).size
    return {"path": f"{pid}/{file.name}", "sha256": hashlib.sha256(data).hexdigest(), "size": len(data), "type": kind,
            "width": w, "height": h, "provenance": provenance[:300], **({"brandRevision": brand} if brand else {})}


def main():
    cover_provenance = make_covers.main()
    for pid, page in PAGES.items():
        build, version = RELEASES[pid]
        out = ASSETS / pid
        out.mkdir(parents=True, exist_ok=True)
        brand = BRANDS.get(pid, f"{pid.split('.')[1]}-2026-12")
        assets = {"cover": asset(pid, out / "cover.jpg", "image/jpeg", cover_provenance[pid], brand)}
        gallery = []
        for gid, name, title, caption, alt in page["gallery"]:
            src = (GALLERY_SOURCES.get(pid) or (MEDIA / pid)) / name
            dst = out / name
            shutil.copyfile(src, dst)
            kind = "image/png" if name.endswith(".png") else "image/jpeg"
            prov = media_provenance(pid, name) or (f"R4N-WAV/cry-vst@28f5947 (Cry 1.1.0 source): docs/v1.1.0/editor/{name}" if pid == "r4n.cry" else "")
            assets[gid] = asset(pid, dst, kind, prov)
            gallery.append({"id": gid, "title": title, "caption": caption, "alt": alt, "assetId": gid, "verifiedRelease": version})
        doc = {
            "schema": 1, "productId": pid, "releaseId": build, "version": version, "revision": page.get("revision", 1), "complete": True,
            "purpose": page["purpose"],
            "features": [{"id": i, "title": t, "body": b, **({"control": c} if c else {})} for i, t, c, b in page["features"]],
            "featuresRemoved": page.get("featuresRemoved", []),
            "brand": {"revision": brand, "coverId": "cover", "tint": TINTS[pid]},
            "gallery": gallery, "audio": [], "facts": page["facts"], "missing": page.get("missing"), "source": page["source"],
            "assets": assets,
        }
        (PRES / f"{pid}.json").write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"{pid}: {len(doc['features'])} features, {len(gallery)} screenshots")


if __name__ == "__main__":
    main()
