# Building the 4 Audio Launcher (formerly R4N Launcher)

## What you need

- Windows 10 1809+ or Windows 11, x64 (for running and packaging). The core library and its tests also build
  and run on Linux and macOS.
- .NET SDK 10.0 (LTS) — https://dotnet.microsoft.com/download/dotnet/10.0
- Inno Setup 6.7 or newer, for the installer — https://jrsoftware.org/isdl.php

## Build, test, run

```bash
dotnet test tests/R4N.Launcher.Tests -c Release
```

```bash
dotnet run --project src/R4N.Launcher -c Release
```

## Package exactly as CI does

```powershell
dotnet publish src/R4N.Launcher/R4N.Launcher.csproj -c Release -o publish -p:Version=2.0.0-beta.2
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" /DAppVersion=2.0.0-beta.2 /DFileVersion=2.0.0.2 "/DPublishDir=$PWD\publish" installer\4Audio-Launcher.iss
```

The setup is written to `dist\4-Audio-Launcher-2.0.0-beta.2-Windows-x64-Setup.exe`. The publish is self-contained (the
.NET runtime is inside), so a clean PC needs nothing else. **Runtime patching:** the bundled .NET runtime only
gets security fixes when a new launcher is built. Rebuild and release when .NET 10 servicing updates come out
(monthly, usually on Patch Tuesday). A push to any branch rebuilds with the latest SDK and runtime.

## Release the launcher

Set the new version in `release.json` (`version`, and `fileVersion` with four numbers: Windows resources cannot hold
`-beta.1`) and the same two in `Directory.Build.props`, and push (`ci/release.py` refuses when they disagree): every push builds, tests and measures,
but **a push never publishes**. To publish, run the `launcher` workflow by hand (Actions › launcher › Run workflow)
on the branch with **publish** ticked. It then creates release `launcher-v<version>` with the setup, once, and only after
the unit tests (Linux and Windows), the real-package acceptance run and the measurements have passed. The installer
keeps the same AppId, so a new version installs over every earlier one and keeps settings, prompts, pins, receipts and installed
plug-ins. A version with a pre-release part (`-beta.1`) is published as a GitHub pre-release and never as *latest*: the
stable download stays where it is. Screenshots and measurements of a branch are workflow artifacts; only the default
branch refreshes the public `ci-evidence` release.

## The Library's pictures

`library/library.json` says which section each product belongs to and describes the applications; both the desktop and
the phone are built from it. A new product needs an entry there and a picture for the desktop.

- **Desktop:** `library/stage/` (a still and a film each). `python library/stage.py build --renders DIR` makes them from
  rendered frames ([library/stage/source/README.md](../library/stage/source/README.md)); `python library/stage.py --check`
  (CI) fails when a product or application has none or a file differs from `index.json`.
- **Phone:** `python library/orbs.py` makes the pictures inside the balls from the reviewed screenshots, `node
  library/glass/bake.js` the glass, and `python library/orbs.py --check` (CI) fails when something is stale.

## Useful switches

- `R4N_LAUNCHER_DATA`: use another data folder instead of `%LocalAppData%\4 Audio\Launcher` (testing).
- `R4N_CATALOG_URL`: read the catalog from another `catalog.json` URL. It must be an allowed GitHub address, and
  the signature rules are unchanged.
- `R4N_LAUNCHER_METRICS`: write start-up timings to the given file (used by `ci/measure.ps1`).

## Where things are on a producer's PC

| What | Where |
|---|---|
| Program | `%LocalAppData%\Programs\4 Audio\Launcher` (an R4N Launcher install is replaced on upgrade) |
| Prompt library | `%LocalAppData%\4 Audio\Launcher\prompts.db` (SQLite; an R4N Launcher's `R4N\Launcher` folder is moved here at the first start) |
| Catalog cache, downloads (≤ 512 MiB, oldest removed first), logs, settings | `%LocalAppData%\4 Audio\Launcher\…` |
| What the launcher installed and last verified | `%ProgramData%\4 Audio\Launcher\receipts` (user folder if not writable) |
| Files the producer had put inside a plug-in's folder, saved before an update or removal | `Documents\4 Audio\Launcher\Preserved files` (earlier: `Documents\R4N Launcher`) |
| Plug-ins | where each product's installer puts them (normally `C:\Program Files\Common Files\VST3`) |
