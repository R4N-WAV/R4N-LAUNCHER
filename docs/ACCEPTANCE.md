# Acceptance results

2.0.0-beta.1: see [its own evidence](evidence/2.0.0-beta.1/README.md). What follows describes 1.0 to 1.0.1.

Two kinds of evidence, never mixed:
- **REAL**: the published, signed catalog and the products' actual v1.0.0/v1.1.0 installers, run on Windows
  by `tests/R4N.Launcher.Acceptance` (the launcher's engine with the real registry, Restart Manager and file
  system), plus the installed, packaged launcher measured by `ci/measure.ps1`.
- **SYNTHETIC**: unit tests (`tests/R4N.Launcher.Tests`, 132 tests) with fake installers, fake registry,
  scripted HTTP and a throwaway Sigstore-like PKI. They prove the launcher's logic, not a product's installer.

Environment of the REAL runs:
- GitHub-hosted runner: Windows Server 2025 Datacenter 10.0.26100, AMD EPYC 7763 (4 logical CPUs), 16 GB, High
  performance power plan, elevated user, UAC prompts not shown.
- .NET 10.0.15 self-contained.
- Launcher builds `1.0.0+cb3dd95` and `1.0.1`.
- Latest run: launcher workflow, evidence attached to the `ci-evidence` pre-release of this repository.

**Not tested anywhere:**
- FL Studio 25 or any other DAW loading the plug-ins, and audio underruns during playback.
- Windows 10 22H2 and Windows 11 desktop editions. The runner is Windows Server; the targets are compatible,
  but this is not observed.
- A person declining a UAC prompt.
- A truly clean PC without developer tools.
- The 500 MiB streaming-memory scenario.

These need the owner's machine.

## Matrix (guide section 7)

| Exercise | Result | Evidence |
|---|---|---|
| Existing installer → launcher → newer version published from another branch → update in the window; correct build loads in FL Studio; project state and presets survive | **Partly REAL, partly untested** | REAL: Cry 1.0.0 installed by its official installer, outside the launcher, was detected once (record and file fingerprint, a single copy) and updated to 1.1.0 (published from another branch). Both versions are listed. Files added inside the plug-in folder were preserved for all 9 products. **Untested:** loading in FL Studio, and project state. |
| New official plug-in appears; unrelated repo with the same topic is excluded | **REAL (new product), SYNTHETIC by design (exclusion)** | REAL: IH1 v1.0.0 was published after launcher builds existed and appeared in catalog #2 without a launcher rebuild. Exclusion: the builder only reads the R4N-WAV account, and a product id belongs to one repository (`build_feed.py`). Topic discovery has not run live yet, because no repository carries the `r4n-plugin` topic. |
| Old maintenance release published later, draft, beta, duplicate version with altered digest, missing Windows asset | **REAL (beta), SYNTHETIC (rest)** | REAL: Cry 1.1.0 (pre-release) is offered only with beta on; the stable update is "none". SYNTHETIC: `ReleaseSelectorTests` (numeric order, maintenance release published later, minimum launcher version) and `CatalogValidatorTests`. The catalog builder drops drafts, releases whose assets are missing or mismatched, and duplicate versions with different files. |
| Offline, 304, 403 rate limit, 429, partial failure on one repo | **SYNTHETIC** | `CatalogServiceTests`: the cached catalog stays usable and shows its age; 304 counts as a success; Retry-After and backoff apply, also to manual checks; concurrent checks share one request; an older sequence is refused; a tampered cache is rejected. Partial failure: the builder records a problem and keeps the other repositories. |
| Missing binary, damaged factory resource, custom preset, locked file | **REAL** (damaged, user file, locked) / **SYNTHETIC** (missing binary) | REAL, all 9 products: a damaged file was restored by Repair (same build, then verified), a user file inside the bundle was saved first, a held-open plug-in gave "is using X… press Retry", and Retry succeeded without downloading again. SYNTHETIC: a missing binary is repaired (`Repair_restores_damaged_and_missing_files…`). |
| Machine/user duplicate, unknown legacy version, unavailable old asset | **REAL** (duplicates) / **SYNTHETIC** | REAL, all 9: a second copy in the per-user VST3 folder is reported with both paths, and the managed copy is unchanged. SYNTHETIC: an unknown build shows "version unknown" with the reason, and Repair refuses to guess and offers Reinstall. |
| Cancel UAC, disk full, network drop, crash between steps | **SYNTHETIC** | Declined UAC means nothing changes. A full disk is refused before any change. A dropped download resumes only with a matching Range, else restarts. An interrupted run is reconciled from the journal on the next start. Cancelling before the installer changes nothing. A zero exit code with wrong files is not reported as success. |
| Wrong signer, damaged archive, unsafe archive path | **REAL** (signer, tampered catalog) / **SYNTHETIC** | REAL: the published catalog verifies with the public-good Sigstore root; the same catalog with one changed byte is rejected (CI acceptance run and `RealCatalogTests`). SYNTHETIC: other identities, issuers and CAs, an untrusted log key, a log entry for another artifact, a signature outside the certificate's lifetime, a tampered download, traversal/device/ADS paths, and redirects to foreign hosts. |
| Update → rollback → uninstall → reinstall | **REAL** | Cry: 1.0.0 → 1.1.0 → 1.0.0 → 1.1.0 → removed, with versions verified at each step. Every product was installed, repaired, uninstalled, and its record, bundle and receipt were gone afterwards. |
| Prompts: Unicode, tabs, multi-line code, pin, duplicate, delete/undo, import conflict, relaunch | **SYNTHETIC** (on Windows too) | `PromptStoreTests` run on Linux and on the Windows runner. Bodies round-trip exactly (CRLF, tabs, code fences, emoji, Tamil, trailing spaces). Covered: order, pin, duplicate with a new id, soft delete and undo with the same id and pin, wildcard-safe search, versioned export (UTF-8 without BOM), import conflicts kept as copies, invalid import changes nothing, newer schema refused. |
| Fresh Windows machine without dev tools: launcher setup and plug-in install with normal rights; uninstalling the launcher keeps plug-ins and prompts | **REAL on the runner** (it has dev tools) | The per-user launcher setup installed silently without admin rights. Each plug-in's setup ran with the machine-wide rights it requires. Uninstalling the launcher removed the program and kept `prompts.db`. Plug-ins are never touched by the launcher's uninstaller. |

## Performance (guide section 6), packaged Release build

| Scenario | Target | `1.0.0+cb3dd95` | `1.0.1+7d891d7` (released) |
|---|---|---|---|
| Warm launch to the cached catalog, 10 runs | median ≤ 1.5 s | first frame median **758 ms** (worst 777); catalog painted median **902 ms** (worst 908) | first frame median **743 ms** (worst 793); catalog painted median **873 ms** (worst 923) |
| First launch (catalog downloaded and verified) | reported separately | first frame 939 ms; catalog ready 1293 ms | first frame 1047 ms; catalog ready 1461 ms |
| Idle, visible, 5 min after 60 s settling | ≤ 0.2 % of one core; private ≤ 120 MiB | **0 %** CPU; private **66.8 MiB** median (max 67.7); working set 56.9 MiB | **0.01 %** CPU; private **67.6 MiB** (max 67.8); working set 54.8 MiB |
| Minimized, 60 s | no periodic work | 0 % CPU; private 64.3 MiB | 0 % CPU; private 61.5 MiB |
| After normal exit | 0 launcher processes | **0** | **0** |
| Prompt library, 1,000 prompts | median save/copy ≤ 100 ms; search ≤ 250 ms | Windows runner: save median **3.0 ms**, copy **0.01 ms**, search median **3.8 ms** (max 16.3 ms) | (same store code) |
| Download memory with a 500 MiB package | ≤ +50 MiB private | **Not measured** (no product is that big). By construction: fixed 64 KiB buffer, streamed to disk, hashed while writing. | not measured |
| Installed size | measure | 139 MiB on disk (self-contained runtime); setup 46.7 MB | same |

The reference hardware (i5-11600K, 16 GB) was not available; numbers are from the runner above.

## What was seen on screen

Every CI run attaches screenshots of the installed launcher to the `ci-evidence` pre-release. Reviewed: the
Plugins list (9 products with artwork, status and actions) and the Prompts tab, both in the dark theme with a
dark title bar. They led to the 1.0.1 fixes (header label colour, refresh button state, accessible row names).

**Not seen:**
- The details panel. The measurement script could not select a list row: UI Automation in the CI session
  returned no list items, though it found the tabs. Whether list rows reach screen readers correctly has
  therefore not been verified either.
- The UI at 150% and 200% scaling.

Please check these by hand on a Windows PC: open a plug-in's details, use Tab and arrow keys, and try Narrator.
