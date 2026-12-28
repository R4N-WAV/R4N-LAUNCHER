# How the Library's pictures were rendered

The Blender scripts behind `library/stage/*.jpg` and `*.film`, kept so that a picture can be changed or a new product
added. They are not part of the build and nothing in the launcher runs them.

- **Tools:** Blender's Python module (`bpy` 5.2), numpy and Pillow. Rendered with Cycles on the CPU.
- **What they read:** each plug-in's own repository (its panel art or its Blender scene, at its latest release) and the
  screenshots under `catalog/presentation/` and `library/media/`. The paths at the top of each file are those of the
  machine they were made on; change `R4`, `T`, `ROOT` and `BL` first. `b_*.py` prepare a panel as a `.blend` file.
- **Scenes:** `hw*.py <key> <scale> <samples>` builds the hardware, its materials, light and camera, then runs the effect.

| Pictures | Scene | Effect |
|---|---|---|
| anbu, neethi, isai, thudi, x, cry, kural, ninaivu, ringo | `hw4.py` | `vfx.py` |
| atelier | `hw4a.py` | `vfxa.py` |
| mq5, ih1 | `hw5.py` | `vfx5.py`, `fx5.py` |
| sample, gallery, arai | `hw6.py` | `vfx6.py`, `fx6.py` |

- **Still:** `python hw4.py kural 1.2 30` writes `s-kural.png` (1920 x 1200). **Frames:** `ANIM=0-54 python hw4.py kural .6 9`
  writes 24 frames a second.
- **Into the launcher:** put the stills in `DIR/ship/<key>.png` and the frames in `DIR/frames/<key>/000.png`, then
  `python library/stage.py build --renders DIR`.

Two rules from the owner: an effect comes from something that product really has or does, never the same one twice and no
grain or dust; and nothing has a perfectly cut edge.
