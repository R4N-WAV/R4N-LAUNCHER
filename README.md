# R4N Launcher

A Windows x64 desktop app where a producer can discover, install, update, repair and remove R4N plug-ins in one
window. It also keeps a private, local prompt library.

- **Plugins:** every R4N plug-in, with its installed version, the newest compatible version and one main
  action. Details hold release notes, Repair, Check files, Uninstall, older versions for rollback, previews,
  and where the plug-in sits on this PC. *Check all installations* verifies everything without changing
  anything.
- **Prompts:** write, pin, search, duplicate, delete with undo, and copy a whole prompt with one click. It works
  offline and stays on the PC unless you copy or export it.

Download: the newest `launcher-v…` release of this repository. The setup installs for your Windows user, with no
administrator rights.

| Folder | What |
|---|---|
| `src/R4N.Launcher` | the app (C#, .NET 10, WPF) |
| `src/R4N.Launcher.Core` | catalog and signature checks, detection, install/repair/remove operations, prompt store |
| `tests/` | unit tests (any OS) and the Windows acceptance run with real plug-in installers |
| `catalog/` | the signed product catalog: sources, builder, Sigstore envelope, distribution copies |
| `publisher/kit/` | release tooling used by every plug-in repository |
| `installer/`, `ci/`, `.github/workflows/` | launcher setup, measurement script, CI |

- How to build: [docs/BUILD.md](docs/BUILD.md)
- How to ship a plug-in release or add a plug-in: [docs/PUBLISHING.md](docs/PUBLISHING.md)
- How it works: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- Test results: [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)
