# 4 Audio Launcher

*Formerly the R4N Launcher.* A Windows x64 desktop app where a producer can discover, install, update, repair and
remove 4 Audio plug-ins in one window. It also keeps a private, local prompt library.

- **Library:** one plug-in or application fills the window: its own hardware, close up and lit in the dark, with its
  sound happening on it, and its name, purpose, state and one button in the corner. The names along the bottom choose
  another one (a click, the arrow keys, the wheel or the first letter); a short silent film plays once and comes to
  rest on the picture. *Details* opens the page. **List** shows everything as rows in four sections (Mixing,
  Instrument, Effect, and Tools & Applications) with **Installed** and **Latest**, one action each, search, filters and
  several updates at once. Latest is the highest published version, whatever its publication channel. *Check for
  updates* always asks the catalog again and says what it found. A version label alone never makes an update: Update is
  offered only when the release changes the installed plug-in. With reduced motion the pictures simply change;
  everything else is the same.
- **Applications:** Audio Gallery, Arai and SAMPLE have a page with pictures and a button that opens them in your
  browser. They are not installed from here. An application whose address is not confirmed says so; you can enter
  your own address, which stays on this PC.
- **Product pages:** what each plug-in is for, its features named after its real controls, captioned screenshots
  checked against the release, listening examples when published, release history, other versions, Check files,
  Repair, Open folder and Uninstall. Pages come with releases, so copy and art follow the product.
- **Prompts:** a writing space beside your list of prompts: write, pin, search, duplicate, delete with undo, and
  copy exactly what is on screen. It works offline and stays on the PC unless you copy or export it.
- **Plug-in manager** (Ctrl+3): every VST2, VST3 and AAX plug-in on the PC, from any maker, in one searchable list
  (name, maker, version, 32-bit, size, folder), filtered by format. *Open folder* shows it in Explorer; *Delete* moves
  it to the Recycle Bin (Windows asks for permission for Program Files) and then removes it from FL Studio: its entry
  in the Plugin Manager's Installed list and every favorite that points to it. Only files the scanner found are ever
  deleted, a plug-in a DAW has open is not touched, and FL Studio entries are removed only once the plug-in is gone.
- **Settings** (a panel over the window, Ctrl+,): extra VST3 and VST2 folders, FL Studio's plug-in database folder, motion, About, and **Repair**, which first
  checks every installation without changing anything and then repairs only what is damaged, to the exact version
  that is installed.
- The window always opens maximized; Restore gives a smaller one that fits the screen.
- One integrated window: the 4 in the title bar goes Home from anywhere; Windows' own caption buttons,
  snap, system menu and keyboard shortcuts keep working.

On the phone: https://r4n-wav.github.io/R4N-LAUNCHER/ has the Library, your prompts and *Check for updates* on the go
([web/README.md](web/README.md)).

Download: the latest `launcher-v…` release of this repository, or a beta marked *Pre-release* (`4-Audio-Launcher-<version>-Windows-x64-Setup.exe`).
The setup installs for your Windows user, with no administrator rights. Installed over an R4N Launcher, it replaces it
(program in `Programs\4 Audio\Launcher`) and moves its prompts and settings to `%LocalAppData%\4 Audio\Launcher`.
Installed plug-ins stay.

| Folder | What |
|---|---|
| `src/R4N.Launcher` | the app (C#, .NET 10, WPF) |
| `src/R4N.Launcher.Core` | catalog and signature checks, detection, install/repair/remove operations, prompt store, plug-in manager (`Manager/`) |
| `tests/` | unit tests (any OS) and the Windows acceptance run with real plug-in installers |
| `catalog/` | the signed product catalog: sources, builder, Sigstore envelope, distribution copies |
| `publisher/kit/` | release tooling used by every plug-in repository |
| `installer/`, `ci/`, `.github/workflows/` | launcher setup, measurement script, CI |
| `brand/` | the 4 from 4 UI KIT, as supplied, and `make_brand.py`, which places it on the app icon, web icons and setup art ([brand/README.md](brand/README.md)) |
| `library/` | sections and applications, shared by the PC and the phone; the pictures and films of both (`stage/`) |
| `web/` | the phone version: Library, prompts and Check for updates in the browser ([web/README.md](web/README.md)) |

- How to build: [docs/BUILD.md](docs/BUILD.md)
- How to ship a plug-in release or add a plug-in: [docs/PUBLISHING.md](docs/PUBLISHING.md)
- How it works: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- Test results: [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md); 1.1.0: [docs/evidence/1.1.0/](docs/evidence/1.1.0/)
- Covers and screenshots: `catalog/tools/make_media.py`, sources in `catalog/media/index.json`
