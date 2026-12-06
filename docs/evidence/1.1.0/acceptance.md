# R4N Launcher 1.1.0: acceptance and evidence

## Build and environment

- **Build:** `1.1.0+d496ee54e812830b747d200e00e323cbb4e98f1f`, from branch `claude/lucid-heisenberg-ozhhkx`.
  - Setup: `R4N-Launcher-1.1.0-Windows-x64-Setup.exe`, from launcher run 47694904207 (artifact `launcher-windows`).
  - The setup of 7d26218 (run 47693643297; same app code, only the CI script differs) has SHA-256
    `7aa88beea1107a8ce7bf8670795e9f2093fac63d4b55f9300ad09962df75be07`.
  - Installer AppId: unchanged (`{3F6A2C1E-8B47-4D2A-9E5B-7C1D4F8A2B60}`). Nothing was published as a release.
- **Baseline:** `launcher-v1.0.1`, built from 7d891d7. Its setup has SHA-256 `65f790f1…6e7653`.
  - Baseline measurements: [`../1.0.1-baseline/`](../1.0.1-baseline/), CI run at 2466bd4.
- **Environment:** a GitHub-hosted Windows Server 2025 runner (10.0.26100), with an AMD EPYC (4 logical CPUs)
  and 16 GB RAM.
  - The packaged Release build is installed per user exactly as a producer would install it, on top of the
    shipped 1.0.1 setup.
  - The real signed catalog (sequence 2) and the plug-ins' real installers are used.
- **Raw evidence:** this folder. It holds `metrics.md`/`metrics.json` (measurements), `frames.jsonl`
  (transitions), `acceptance-report.md` (62 real-package rows), `upgrade.txt`, `launcher.log` and screenshots.
  - The same files are attached to the `ci-evidence` pre-release.
- **Not available:** Windows 10 22H2 and Windows 11 desktop editions, the owner's own PC and its 1.0.1 profile,
  FL Studio or any DAW, high-DPI displays, and a person declining UAC prompts.

## Measurements (packaged Release build, same runner type)

| Metric | Method | 1.0.1 | 1.1.0 | Target |
|---|---|---|---|---|
| First launch: first frame / catalog ready | `R4N_LAUNCHER_METRICS` hook, 1 run, network | 890 / 1200 ms | 555 / 706 ms | report |
| Warm launch: first frame median (worst) | 10 runs | 728 (742) ms | 527 (531) ms | ≤ 1500 ms |
| Warm launch: catalog ready median (worst) | 10 runs | 869 (873) ms | 659 (662) ms | — |
| Idle visible CPU | 302 s after 60 s settling, 60 samples | 0.016 % | 0.021 % | ≤ 0.2 % of one core |
| Idle private memory, median (max) | same | 67.4 MiB | 68.4 (68.7) MiB | ≤ 120 MiB |
| Minimized CPU / private | 60 s | 0 % / 65 MiB | 0.026 % / 65.5 MiB | no periodic work |
| Processes after exit | — | 0 | 0 | 0 |

Notes on these figures:
- The minimized CPU of 0.026 % is 16 ms over 60 s. The two previous 1.1.0 runs measured 0 % on the same scenario.
  No timer or animation runs while minimized (motion is event-driven), but this run is not a clean 0, so it is
  reported as measured.
- Runner hardware varies between runs, so startup differences of about 100 ms are within the noise between
  runners.

### Transitions (input to first rendered frame; frame intervals over the next 600 ms)

The `R4N_LAUNCHER_FRAMES` hook times `CompositionTarget.Rendering` (timings only, no content). The sample
counts come from `frames.jsonl`.

| Transition | Motion | Runs | First frame | Interval p95 (per run) | Worst interval |
|---|---|---|---|---|---|
| Grid → plug-in page | full | 4 | 5.9–25.3 ms | 21–32 ms | 46.9 ms |
| Plug-in page → grid (Back) | full | 4 | 0.6–1.3 ms | 16–31 ms | 31.2 ms |
| Grid → plug-in page | reduced | 5 | 5.8–36.8 ms | 31–33 ms | 53.2 ms |
| Back | reduced | 5 | 0.5–1.4 ms | 24–33 ms | 40.5 ms |
| Open Settings | reduced | 1 | 5.1 ms | 36.9 ms | 38.1 ms |
| Open screenshot viewer | reduced | 1 | 0.6 ms | 33 ms | 33.1 ms |

Reading the table:
- The runner presents at 64 Hz (15.6 ms).
- **Missed target:** during full-motion transitions the p95 is up to 32 ms (one missed frame), and the worst
  single interval is 47–53 ms on a software-rendered virtual GPU. Smoothness on a real GPU is untested.
- With reduced motion nothing animates, so WPF renders less often (about 31 ms intervals). These are not
  dropped frames.
- Back during page entry interrupts the animation and puts focus on the card the page came from, in both modes.
- No animation loops while idle: see the idle CPU above.

## Acceptance (Master Prompt §4)

Status meanings: PASS means it was run and passed. PARTIAL means it ran in part, with the rest listed as
pending. PENDING means it was not run.

| Row | Status | Environment | Evidence |
|---|---|---|---|
| **Unchanged plug-ins** | PARTIAL | Linux unit tests against the real signed catalog; Windows runner | **PASS** (`ReleaseResolverTests`): the nine screenshot rows replayed against the real signed catalog (sequences 1 and 2) resolve to **0 updates** (1.0.1: 5). IH1 and Atelier resolve to "No plug-in changes"; Kural, X and Isai to "Update unverified" (not counted and not selectable); Anbu, Neethi and Thudi to Current. A verified changed newer fixture becomes an update; an identical rewrap does not. Update multiple selects only eligible products (`BatchCoordinatorTests`). The generated feed is checked in `catalog.yml` (`GeneratedFeedTests`) before signing. On the runner (grid screenshot) "Updates 0" shows with 4 installed. **PENDING:** the owner's real records (0.4.0, 0.6.0, 0.13.0, 0.2.0, 0.1.0) in a running launcher. The runner cannot hold legacy builds that were never released. |
| **Cry version** | PASS (with notes) | runner, real installers | Trace: [traces.md](traces.md). The first wrong value was 1.0.1's "Up to date / Latest 1.0.0" for an installed 1.1.0 beta. With the real Cry 1.1.0 beta installed, the 1.1.0 page shows "Installed 1.1.0 beta · Latest stable 1.0.0 · 1.1.0 beta published · Beta build installed (newer than stable)", with no downgrade offer ([plugin-cry.png](plugin-cry.png)). Not-installed, beta-on and 1.0.0-installed variants are covered by unit tests. Real update, rollback and update to 1.1.0 pass in the acceptance run. **Not done:** the publisher change that would make 1.1.0 stable (owner decision; its report lists a failing CPU gate). Reproducing 1.0.1's old cache inside the 1.1.0 UI was not run. |
| **Covers** | PASS (with notes) | runner screenshots | All nine covers are packaged with the launcher, so they need no network, and each shows the product's logo. Cry's cover is byte-identical. Anbu, Kural and IH1 were rendered from their release commits with their own snapshot and UI-test tools. Thudi and X use committed captures whose UI source is unchanged since. Isai and Neethi (private source) use the catalog art. Sources: `catalog/media/index.json`. **PENDING:** inspection at the owner's display scaling, and an explicitly offline detail header (the covers are packaged, but no offline run was made). |
| **Plug-in pages and changelogs** | PARTIAL | runner and unit tests | **PASS:** a page opens per product ID ([plugin-cry.png](plugin-cry.png)) and a real screenshot enlarges ([viewer.png](viewer.png); focus moves to Close). Back returns focus to the card's cover (`backFocusOk`). Persistent history (`ReleaseHistoryTests`): versions are kept and marked when no longer offered; a rebuild under the same version is a separate entry; boilerplate is filtered; "Release notes unavailable for this version" shows when there are none. **PENDING in the UI:** install, then restart offline, roll back, refresh a truncated feed, then Back. Scroll restore is implemented but not asserted. |
| **Settings and Repair** | PARTIAL | runner (UI and real packages) | **PASS:** Settings opens as a modal with focus on Close, and Close returns focus to the Settings button. On a mixed fleet the scan reports "1 of 4 installations have damaged or missing files: Kural" with per-product lines, and offers "Repair 1 damaged" ([settings-repair.png](settings-repair.png)). Real packages (acceptance run): a healthy fleet means a full scan and **zero file changes** (size, time and SHA-256 compared). With one damaged product, only it was repaired, to the same build, and the others are unchanged. Settings survived the upgrade from 1.0.1, including a field unknown to 1.1.0 (`upgrade.txt`). **PENDING:** opening by keyboard (Ctrl+, is implemented; the CI invoked the button), closing and reopening the overlay during a repair, and the Repair click in the UI (it needs a confirmation dialog). |
| **Multiple operations** | PARTIAL | runner (UI and real packages); unit tests | **PASS:** Install multiple starts empty ("Nothing selected"), and Select all eligible picks the 5 not installed ([install-multiple.png](install-multiple.png)). Real packages: Install multiple of Kural, Neethi and Atelier ran one at a time, each verified, and the resolver then reports Current. Unit tests: re-entry is fresh, ineligible items can't be ticked, an item that stopped being eligible is skipped, cancel stops before the next item, and there is never more than one at a time. **PENDING:** in the UI, deselect one, filter, and cancel or retry under a lock or a network error. Update multiple on real packages is not possible because the catalog has no genuine update. |
| **Compact branding** | PARTIAL | runner screenshots | **PASS:** two columns at 980 px ([grid.png](grid.png)) and one column at 600 px ([grid-narrow.png](grid-narrow.png)); versions and actions sit under the covers; the toolbar wraps; the real R4N mark is in the header and About. **PENDING:** high DPI, and a full keyboard-only walkthrough. |
| **Saved prompt** | PARTIAL | runner (UI) and unit tests | **PASS:** after New, Save, then a real mouse click on the already-selected row, the editor stays open and reopens the same prompt (`promptReopenOk`; [prompts.png](prompts.png), with synthetic CI text). The root cause and fix are in [traces.md](traces.md). **PENDING in the UI:** reopening via Enter, a pinned prompt, after restart, and after a failed save. The draft is kept by the code path, but the UI repeat was not run. |
| **Open folder** | PENDING | — | Implemented (`SHOpenFolderAndSelectItems`, with a fallback to the folder) and shown on the plug-in page ([plugin-cry.png](plugin-cry.png)). It was not exercised: no flat, bundle, duplicate or moved-install checks were run against Explorer. |
| **Smoothness** | PARTIAL | runner | Frame intervals and latency are recorded above. Back during page entry is interruptible, with correct focus, in both motion modes. There is no idle loop. **Missed target:** one dropped frame at p95 during full motion on a software GPU. **PENDING:** a real GPU, rapidly opening and closing the modal, and expanding history during a transfer. |

## Also verified on the runner

- **Upgrade from 1.0.1** (installed from the published `launcher-v1.0.1` setup, then run): installing 1.1.0
  keeps one Apps & Features entry with the same AppId, `customVst3Folders`, an unknown settings field, and the
  prompt library. Uninstalling keeps the prompt library.
- **62 real-package rows pass, 0 fail** ([acceptance-report.md](acceptance-report.md)): install, check, repair
  with a user file kept, lock and retry, duplicate copies, uninstall, beta gating, update, rollback, a
  pre-existing install, Install multiple and fleet repair.
- **Accessibility defect found and fixed:** 1.0.1's tab template left `PART_SelectedContentHost` unnamed, so
  UI Automation (screen readers) could not see anything inside the Plugins and Prompts tabs. 1.1.0 names it,
  and a test guards it. This is also why 1.0.1's baseline has no detail screenshot.

## Not available and not run

- The owner's 1.0.1 profile and real legacy records on a desktop Windows PC.
- Historical catalog feeds before sequence 1. Catalog sequences 1 and 2 are the only signed feeds kept; both
  are tests in this repository.
- Screenshots for Isai and Neethi: their source is private, and the page says so.
- FL Studio or DAW loading, high-DPI displays, and real GPU smoothness.
