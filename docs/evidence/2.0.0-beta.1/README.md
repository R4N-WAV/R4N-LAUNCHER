# 4 Audio Launcher 2.0.0-beta.1: evidence

Tested commit `7a239cf`, base `f06abf0`. This describes the state before publication; the beta was
then published on 22 December 2026 from `50e81a8`, after the same checks passed again (run `51059949586`). "Runner" is a GitHub-hosted Windows Server
2025 machine (4 logical CPUs, 16 GB) **without a graphics card**: Windows draws 3D there in software (WARP), although
WPF reports tier 2. Chromium results use SwiftShader, also software. A check that was not made is **pending**, not passed.

Runs: launcher `51051479726` (7a239cf), web `51051020858` (952e1e8; `web/` and `library/` are the same in 7a239cf).
Files here: `metrics.md`, `acceptance-report.md`, `compare-1.2.0.md`, `compare-1.2.1.md`, and `windows-*.png`.

## Acceptance matrix

| ID | Result | What was shown, and where | Still pending |
|---|---|---|---|
| T01 | **Partly passed** | Clean install, 1.2.0 → 2.0 and 1.2.1 → 2.0 on three separate runners, each installed twice: one Apps & Features entry, one Start menu entry that opens the new program, ProductVersion 2.0.0-beta.1, FileVersion 2.0.0.1 (`ci/upgrade.ps1`) | Windows 10 and 11; taskbar and pinned shortcuts by eye |
| T02 | **Partly passed** | 500 seeded prompts (Tamil, emoji, CRLF, blank lines, pinned, deleted), custom folder and settings identical after two upgrades; Kural's corrected receipt and recovery log (`recovery` step); prompt edit, pin, undo, export and import tests | Interrupting the setup half way on a real machine |
| T03 | **Pending** | Real indexed spheres in one Viewport3D and one WebGL2 canvas, with real screenshots inside, reviewed in `windows-library.png` and the phone captures. The Chromium test counts the draw calls | Every hardware capture: discrete GPU, integrated GPU, phone GPU, graphics trace. No comparison with E02/E03: those pictures were not in the attachment |
| T04 | **Passed** | Groups 4/3/4/4, unknown and duplicate entries, search and status, applications kept out of the engine, focus and scroll on Back (`LibraryTests`, `core.test.mjs`, `site.test.mjs`, `metrics.md`) | |
| T05 | **Partly passed** | 320, 390, 768, 1440 px, and 200 % text on the phone site; hover, focus, Escape, touch, reduced motion; keyboard order and names through UI Automation on Windows | Narrator, VoiceOver, TalkBack; Windows text scaling |
| T06 | **Partly passed** | Phone site: no WebGL, lost and restored view, repeated losses, no frames while idle or hidden | Tier 0 and a lost device on Windows |
| T07 | **Not passed: 2 of 3 links** | Audio Gallery and SAMPLE open their verified address. Arai's Open is disabled: its GitHub Pages address shows only a README. Invalid addresses are refused; public output holds no private address | Arai's address; opening each on a phone and offline |
| T08 | **Partly passed** | Real installers for all 12 products; one ticket per attempt, success only after the PC agrees (`OperationLedgerTests`) | Double-click and leaving the page during a real install, by hand |
| T09 | **Partly passed** | Real: a held-open plug-in waits, Retry succeeds, 12 of 12. Unit tests: cancel, resume with changed bytes, low disk, wrong hash, refused permission | A person refusing the Windows permission prompt |
| T10 | **Passed** | Real: check, damaged-file repair for 12 of 12, Kural's damage found by the fleet check. Unit tests: late reports of another attempt change nothing; done-but-false never succeeds | |
| T11 | **Partly passed** | Real: uninstall with a user's own file in the folder, 12 of 12. Unit tests: batches, cancel, interrupted journal | Killing the launcher at each boundary on a real machine |
| T12 | **Passed** (tests and signed live catalog) | Cached and offline starts, 304, 429, bad signature, older sequence, minimum version, beta against a stable minimum | |
| T13 | **Partly passed** | Opens maximized on the first and every later start; Restore gives 1000×680, or 758×540 on 1024×768; minimize and second start | 100/125/150/200 %, second monitor unplugged, snap, any flash at start |
| T14 | **Passed in Chromium** | Installed 1.2.1 page → 2.0 offline: draft, pins, links and neighbours' caches survive; next version with two tabs | A physical iPhone and Android phone |
| T15 | **Passed** (dry run) | Beta never "latest", exact asset, duplicate tag refused, failed upload stays a draft (`tests/test_release.py`) | |
| T16 | **Partly passed** | 50 visits on both platforms; the numbers are below | All numbers on graphics hardware; five cold reboots; Windows Performance Recorder; DAW and playback |

The manager tab is on another branch and is not part of this build.

## Performance

Medians of 20 warm starts, 500 prompts, old and new on the same runner. Two complete runs (47fa1ba, then 7a239cf):

| Compared with | First frame | Catalog painted | Idle CPU | Idle private memory |
|---|---|---|---|---|
| 1.2.0, first run | 843 → 928 ms | 1149 → 1207 ms | 0 → 0 % | 95.3 → 98.5 MiB |
| 1.2.0, second run | 856 → 1006 ms | 1161 → 1297 ms | 0 → 0 % | 95.0 → 96.6 MiB |
| 1.2.1, first run | 740 → 823 ms | 964 → 1049 ms | 0 → 0 % | 99.9 → 98.9 MiB |
| 1.2.1, second run | 594 → 582 ms | 774 → 759 ms | 0 → 0 % | 96.7 → 98.1 MiB |

At 1920×1080 (7a239cf): first launch 903 ms to the first frame, 1363 ms to the catalog; warm 833 ms (worst 863) and
1064 ms (worst 1258); first ball 1063 ms, all balls 1319 ms; idle CPU 0 %, private 153.8 MiB; no process left after exit.
Private memory after 10, 20, 30, 40 and 50 page visits: 327, 329, 330, 333, 326 MiB (no steady growth).
Page changes, frame intervals: reduced motion p50 15.6 ms, p95 31.2 ms (median of 144); full motion, opening p95 46.9 ms,
back to the Library p95 117 ms (median of 4, worst 188). One page opening in 72 needed 1.1 s for its first frame.

The phone site, Chromium at 390 px: 50 visits, heap 1.90 → 1.96 MB, DOM nodes 695 → 695, no textures left after leaving.
150 entries: one canvas, at most 14 textures at once, no frames once still.

**Targets missed on the software-drawn runner**
- Start-up: allowed is 10 % or 100 ms, whichever is more. Three of the four comparisons are inside it; the second one with 1.2.0
  is not (+150 ms to the first frame, +136 ms to the catalog). The runners differ too much between runs to settle it.
- Back to the Library with full motion: p95 of the frame intervals is far above the 20 ms target. Reduced motion: p95 31 ms.
- Idle private memory at 1920×1080 is above the earlier 120 MiB target. At 1024×768 it is about 99 MiB, the same as
  1.2.x. The likely cause is that a software renderer keeps its drawing surfaces in the program's own memory; that has not been proven.

These have to be measured on a PC with a graphics card before a stable release.

## Defects found by these runs, and fixed

- **Uninstall reported a failure for Ninaivu and Ringo.** Their uninstallers leave files the user had added. The launcher
  waited three minutes, blamed an open DAW and then listed the folder as a plug-in of unknown version. It affects 1.2.x too.
- A page opened from Manage had no glass ball.
- Screen readers saw an old list after switching between Manage and Orbs.
- Phone: Reload could do nothing when the browser kept the old version; it now asks again and then says what to do.
- Phone: a stored picture was written again after each download, and could be lost if the browser stopped half way.

- Tests of the phone site: the helper that waits for stillness returned at once, so several "comes to rest" checks proved
  nothing until `db5dfb2`. With a helper that really waits, all 16 pass, and a deliberately broken build fails.

## Decisions that differ from the data pack

- The balls are clear, neutral, ray-traced glass instead of the pack's opaque recipe with coloured rims (the producer's feedback).
- On Windows each ball is a refracted screen plus one shared glass layer: WPF has no 3D pixel shaders.
- Isai's and Neethi's pictures were captured from their published 1.0.0 builds (`ci/faceplate.py`) and ship with the launcher.
- The phone's Updates tab is its Manage view. Its new versions wait for a Reload press.
- CI evidence of a branch stays in the run's artifacts; only the default branch may publish it.

## Known small things, left for later

- Neethi stands in the Mixing section, but its page still shows the catalog's category, "Effect".
- The pages of Isai and Neethi say that no screenshots are available: the signed catalog has none for them. Only their balls show the interface.
- After uninstalling Ringo or Ninaivu, files you had added yourself stay in the plug-in folder. The message names it.
