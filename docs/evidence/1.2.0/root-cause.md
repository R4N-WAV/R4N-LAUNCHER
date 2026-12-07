# Why Cry 1.6.0 never appeared, and what 1.2.0 changes

Reported on launcher 1.1.0 (built from `ddf946e`, branch `claude/lucid-heisenberg-ozhhkx`; never published as a
`launcher-v1.1.0` release): Cry *Installed 1.5.0*, *Latest stable 1.0.0 · 1.1.0 beta published*; repeated
*Check for updates* over 10-15 minutes did not show 1.6.0 or enable Update.

## Trace, publish → index → check → button → install

| # | Boundary | Observed (with pointer) | Verdict |
|---|---|---|---|
| 1 | **Producer: Cry release** | `R4N-WAV/cry-vst` has tags `v1.0.0` (`86d4217`) and `v1.1.0` (`28f5947`) only (`git ls-remote`, 2026-12-07). 1.5.0 is source on `claude/confident-ritchie-ducnc6` (`5016c0b`, `VERSION` 1.5.0); **1.6.0 is source on `claude/hopeful-planck-5msaoa`** (`dbeced8`, `VERSION` 1.6.0, last commit 2026-12-06 20:21 UTC). That branch's `.github/workflows/build.yml` publishes only `if: github.event_name == 'push' && github.ref == 'refs/heads/claude/beautiful-cannon-lugmeg'` (the 1.1.0-era step) and lacks the R4N publisher kit (`.github/r4n/publish.sh`, `r4n_manifest.py`) and the `publish` job that `claude/clever-knuth-7syfzn` has. No `v1.6.0` release and no `r4n-manifest.json` exist. | **First incorrect step.** A launcher cannot discover a build that was never published. The owner's installed 1.5.0 came from a CI build, not a release. |
| 2 | Catalog builder (`catalog/build_feed.py collect`) | Lists only non-draft releases with a valid `r4n-manifest.json` whose assets match. Live signed catalog: sequence 2 (2026-12-06 12:57) and sequence 3 (21:23): Cry **1.1.0 (GitHub pre-release → channel beta)** and **1.0.0 (stable)**. | Correct for its input. |
| 3 | Catalog schedule (`.github/workflows/catalog.yml`, `cron: 23 * * * *`, default branch `claude/clever-knuth-7syfzn`) | Runs on 2026-12-06/07: push 12:42, push 12:56, schedule 21:23, schedule 03:38. GitHub ran the hourly schedule only twice in 15 hours. | Independent delay: a new release can wait hours. Documented; `repository_dispatch` added; Run workflow by hand after publishing. |
| 4 | Launcher resolver (1.1.0 `ReleaseSelector.Select`, `ReleaseResolver.AvailableText`) | `if (r.IsBeta && !includeBeta) continue;` with *Offer beta versions* off by default: Latest offered = 1.0.0, text "Latest stable 1.0.0 · 1.1.0 beta published"; installed 1.5.0 > 1.0.0 → `InstalledNewer`, no target. | Independent fault (owner feedback U2): a published release was hidden behind a channel preference. |
| 5 | Check for updates (1.1.0 `PluginsViewModel.RefreshAsync` → `CatalogService.RefreshAsync`) | No request within 15 s of the last success (`MinInterval`) or during the failure backoff (up to 60 min), with no word of it; the status said "Catalog checked just now." whether or not anything changed. Detection re-ran only when the sequence changed. | Independent fault: a click could do nothing and still look like a check. |
| 6 | Button and install | Update is enabled from the shared resolver; installs verify by receipt and file digests (unchanged, passing). | Correct. |

## What 1.2.0 changes

- **Resolver** (`ReleaseSelector`, `ReleaseResolver`): Latest is the highest published version, any channel; only
  Installed and Latest are shown; a Latest this PC cannot install is shown with its reason
  (`LatestNotInstallable`); a local build between two published versions (Cry 1.5.0 between 1.1.0 and 1.6.0) is
  updated by the later one. The beta preference is kept in `settings.json` and no longer read.
- **Manual check** (`CatalogService.RefreshAsync(manual: true)`): always reads the source (no-cache, ETag-conditional),
  joins a running manual check or queues one after a background read, honours only server-imposed waits, 10 s /
  30 s deadlines; outcomes Updated / Unchanged / Failed / Deferred with the error kind; the Library says
  "Checked just now · 1 update", "no newer published versions" or why it could not check.
- **Version truth:** publisher corrections for the four renumbered 1.0.0 releases (see `version-ledger.md`),
  applied by `build_feed.py` and, for catalogs signed before, by the launcher; receipts migrated with a ledger.
- **Producer:** `publisher/patches/cry-vst-hopeful-planck-r4n-publish.patch` brings the publisher kit and the
  `publish` job to the 1.6.0 branch. It publishes nothing by itself.

## Incident replay (fixture; software behaviour, not the live source)

`CatalogServiceTests.Incident_replay_one_click_discovers_cry_160` and
`ReleaseResolverTests.Incident_replay_cry_150_installed_160_published_as_prerelease`: catalog warmed with Cry 1.0.0
and 1.1.0 (pre-release), installed 1.5.0 (record only) → *Installed 1.5.0, Latest 1.1.0, Installed is ahead of
Latest*, no update; the source publishes sequence 2 with 1.6.0 flagged pre-release; one manual check 2 s later,
inside every interval → *Installed 1.5.0, Latest 1.6.0*, Update enabled. Also covered: pre-release precedence
(1.7.0-beta.1 > 1.6.0 > 1.6.0-beta.10 > 1.6.0-beta.2), Latest needing a newer launcher, offline, 401/403/404/429,
GitHub's 403 rate limit, malformed catalog, a click during a background read, repeated clicks, server Retry-After.

## Live outcome for the owner's Cry 1.6.0

Not discoverable today, by any launcher: there is no published Cry 1.6.0. Launcher 1.2.0 shows the owner's machine
truthfully: **Installed 1.5.0, Latest 1.1.0, "Installed is ahead of Latest"**, and the page says that later Cry
builds exist in development but are not published. The moment a v1.6.0 release with its manifest exists and the
catalog is rebuilt, one Check for updates shows **Latest 1.6.0** and enables **Update**, whether or not the release
is marked pre-release.
