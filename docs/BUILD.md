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
dotnet publish src/R4N.Launcher/R4N.Launcher.csproj -c Release -o publish -p:Version=1.3.0
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" /DAppVersion=1.3.0 "/DPublishDir=$PWD\publish" installer\4Audio-Launcher.iss
```

The setup is written to `dist\4-Audio-Launcher-1.3.0-Windows-x64-Setup.exe`. The publish is self-contained (the
.NET runtime is inside), so a clean PC needs nothing else. **Runtime patching:** the bundled .NET runtime only
gets security fixes when a new launcher is built. Rebuild and release when .NET 10 servicing updates come out
(monthly, usually on Patch Tuesday). A push to any branch rebuilds with the latest SDK and runtime.

## Release the launcher

Set the new version in `release.json` (`{"version": "1.3.0"}`) and push: every push builds, tests and measures,
but **a push never publishes**. To publish, run the `launcher` workflow by hand (Actions › launcher › Run workflow)
on the branch with **publish** ticked. It then creates release `launcher-v1.3.0` with the setup, once, and only after
the unit tests (Linux and Windows), the real-package acceptance run and the measurements have passed. The installer
keeps the same AppId, so 1.3.0 installs over 1.2.x, 1.1.x and 1.0.x and keeps settings, prompts, pins, receipts and installed plug-ins.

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
