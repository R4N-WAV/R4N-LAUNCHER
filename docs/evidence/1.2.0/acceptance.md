# R4N Launcher 1.2.0: acceptance and evidence

## Build and environment

- **Build:** `1.2.0+f5b5ec7af4ee6fb067549b9f64c2289f8b9147f8`, branch `claude/elegant-albattani-cvovzb`, launcher
  run 47762146928 (artifact `launcher-windows`; evidence also on the `ci-evidence` pre-release). Installer AppId
  unchanged (`{3F6A2C1E-8B47-4D2A-9E5B-7C1D4F8A2B60}`). **Nothing was published** as a launcher, catalog or plug-in
  release.
- **Upgrade path, one job:** shipped `launcher-v1.0.1` → **1.1.0 built from `ddf946e`** (the build the owner tested)
  → 1.2.0, each run once on the same profile.
- **Machine:** GitHub-hosted Windows Server 2025 (10.0.26100), AMD EPYC, 4 logical CPUs, 16 GB, display
  1920×1080 at 100 %.
- **Catalog:** the real signed catalog (sequence 3), the real plug-in installers.
- **Not available here:** Windows 10 22H2 and Windows 11 desktop editions (Snap Layouts flyout, contrast themes),
  displays at 125/150/200 %, multiple monitors, a screen reader, a DAW, the owner's PC and real 1.1.0 profile.

## Acceptance by row

O = observed in the packaged launcher (CI), T = unit/fixture test, — = not run.

| Row | Result | Evidence |
|---|---|---|
| U1 Original versions | **O+T pass.** IH1 0.6.0, Atelier 0.4.0, Kural 0.2.0, X 0.5.2 shown (published label 1.0.0 kept); Anbu, Thudi, Neethi, Cry genuine values kept; Isai kept at 1.0.0 and marked for review. A 1.1.0-style Kural receipt recorded as 1.0.0 recovered to 0.2.0, with its unknown field and timestamps kept, and logged in the ledger (`recovery.txt`). Rerun twice changes nothing (`VersionRecoveryTests`). No plug-in files written. | `version-ledger.md`, `metrics.md` (page rows), `recovery.txt` |
| U2 Installed and Latest | **O+T pass.** Every card and page shows only Installed and Latest; no "stable/beta" text anywhere (`noChannelSummary: True`). Cry: Installed 1.1.0, Latest 1.1.0 (the 1.1.0 pre-release is no longer hidden). Pre-release precedence and an installed version ahead of Latest are tested. | `home-*.png`, `page-*.png`, `ReleaseResolverTests` |
| U3 Live check | **T pass; O for the real catalog.** One click: busy at 176 ms, result 383 ms, "Checked just now · no newer published versions". Fixture replay: warmed cache, 1.6.0 published flagged pre-release, one click 2 s later → Installed 1.5.0, Latest 1.6.0, Update enabled. Offline, 401/403/404/429, GitHub rate limit, malformed catalog, Retry-After tested. **Live Cry 1.6.0: not discoverable, because it is not published** (`root-cause.md`). | `CatalogServiceTests`, `root-cause.md` |
| U4 Content follows releases | **T pass.** Fictional fixture (formant removed, red rebrand) replaces copy, cover and gallery as one unit, no union; a carried-forward screenshot and a rebrand without a new cover are refused; partial and older pages never replace a newer one. Content-only revisions touch no installer (pages are display data). Not observed on a running page (no second catalog revision was published). | `PresentationTests` |
| U5 Home shortcut | **O pass.** From Cry's page by pointer: focus back on "Open Cry"; Home twice: still Home, no Back entry. From Prompts by keyboard (Enter on the mark): Library with focus on a card. Dirty-editor prompt uses Save / Discard / Keep editing (code; not exercised by CI). | `metrics.md` |
| U6 Rich product pages | **O pass for all nine.** Copy checked against each release's controls (sources in each page); 16 attested screenshots; no listening examples exist for any product (said on each page). Isai and Neethi: private source, no screenshots, said so. | `page-*.png`, `viewer.png`, `catalog/presentation/*.json` |
| U7 Maintenance progress | **O+T pass.** Ten quick Check files on a healthy install (Atelier): 2615, 2314, 2641, 2254, 2689, 2641, 2829, 2790, 2806, 2738 ms (all within 2000-3150). Check all installations: 2044 ms. Failure (damaged Kural) is reported at once; slow work is never padded (`MinimumDisplayTests`). | `metrics.md`, `check-files-done.png` |
| V1 Integrated shell | **O pass on this runner.** Custom 40 DIP title bar with the Home mark; Maximize fills the work area (-8,-8 1936×1048 on a 1920×1032 work area: the standard overhang, taskbar clear); the button becomes Restore; Minimize works. Snap Layouts hook implemented (HTMAXBUTTON); not observable on Server 2025. | `maximized.png` |
| V2 Palette | **O pass.** Neutral charcoal, colour only in artwork; contrast ratios computed for every token pair (in `Theme.xaml`). Contrast themes not checked. | `home-1280.png`, `settings.png`, `prompts.png` |
| V3 Proportions | **O pass.** 960 (compact rail, stacked cards), 1280, 1600, 1920 and the 720×540 minimum: two columns, left-aligned, versions and actions in the band under the art, nothing clipped. | `home-*.png`, `grid-narrow.png` |
| V4 Cover art | **Pass with open requests.** Nine 1200² logo-led covers built from the products' own marks and fonts; contact sheet at 96/192/216 px. IH1 and Isai are INTERIM (asset requests in `catalog/presentation/sources/README.md`). | `covers-contact.png` |
| V5 Prompts | **O pass.** New → Save → click the same row reopens it; Unicode body with blank lines and trailing spaces identical in the editor and on the clipboard; wide and narrow layouts. | `prompts.png`, `prompts-narrow.png` |
| Real packages | **62 of 62 rows pass** (install, verify, repair, lock, duplicates, uninstall, update / roll back, batch, fleet repair). | `acceptance-report.md` |

## Performance (same job, same machine; §9)

| Measure | 1.1.0 (`ddf946e`) | 1.2.0 | Target | Verdict |
|---|---|---|---|---|
| Warm first frame, median (worst), 20 runs | 660 (972) ms | 707 (752) ms | within 10 % | +7 %, met |
| Warm catalog ready, median (worst) | 864 (1415) ms | 930 (1071) ms | within 10 % | +8 %, met |
| Idle visible CPU, 120 s after 30 s | 0 % | 0 % | ≤ 0.5 % of a core | met |
| Idle private memory, median | 69.2 MiB | 89.9 MiB | ≤ 10 % growth | **missed (+30 %)** |
| Minimized CPU | 0 % | 0 % | no periodic work | met |
| Processes after exit | 0 | 0 | 0 | met |
| Check for updates: click → busy | — | 176 ms | ≤ 100 ms | **missed** (includes UIA polling; not separated) |

The two runs were not under identical conditions: 1.1.0 was measured before the acceptance run (no plug-ins
installed), 1.2.0 after it (four installed, nine covers decoded). The memory growth is unexplained and is left open;
the next step is a decoded-image budget check (covers decode at 480 px, about 0.9 MiB each) and a run of 1.2.0 on the
1.1.0 profile before the acceptance step. Not measured: the 200-product / 1,000-prompt browse stress at p95
(the 1,000-prompt store timing passes in the unit tests), media decode sizes, high-DPI.
