# R4N Launcher 1.1.0: traces

Baseline: release `launcher-v1.0.1`, built from 7d891d7. Its setup's SHA-256 is
`65f790f1df1e5f5a085c56b21881e3ed354b35aa11c9480a6d9bc0bcab6e7653`. Baseline CI evidence is in
[`../1.0.1-baseline/`](../1.0.1-baseline/); its run was at 2466bd4, with release.json at 1.0.1.

## Cry, end to end (no hard-coded exception)

| # | Where | Value | Verdict |
|---|-------|-------|---------|
| 1 | R4N-WAV/cry-vst 28f5947, `.github/workflows/build.yml:93` | v1.1.0 is created with `--prerelease` ("Pre-release: FL Studio checks and listening are pending") | publisher's intent: correct |
| 2 | cry-vst `.github/r4n/backfill.json` (377d5ac^) | the v1.1.0 manifest is annotated `"channel": "beta"` | consistent with 1 |
| 3 | R4N-LAUNCHER `catalog/build_feed.py` `collect()` | `"channel": "beta" if rel.get("prerelease") else m["channel"]` gives **1.1.0 beta** in catalog sequences 1 and 2 | faithful |
| 4 | Launcher 1.0.1 `ReleaseSelector.Select` | `if (r.IsBeta && !includeBeta) continue;` gives Latest = **1.0.0** | correct for "offered" |
| 5 | Launcher 1.0.1 `ProductViewModel.AvailableText` / `Status` | "Latest 1.0.0" and, because `update == null`, **"Up to date"** | **first wrong value**: an installed version ahead of what is offered is shown as equal |

The fix is generic: `ReleaseResolver` keeps installed, offered and published versions separate. Cry 1.1.0
installed with beta off resolves to `InstalledNewer`, shown as "Beta build installed (newer than stable)" and
"Latest stable 1.0.0 · 1.1.0 beta published", with no downgrade offer. With beta on, it resolves to Current.
The same path covers any product whose installed build is a published beta or a local build. The tests are in
`tests/R4N.Launcher.Tests/ReleaseResolverTests.cs` and run against the real signed catalog.

Owner decision on the publisher side, not done here: `gh release edit v1.1.0 --prerelease=false` in
cry-vst, plus re-annotating the manifest as stable. Cry's own report says 1.1.0 is a release candidate: the
p99 CPU gate is failing and the FL host checks have not run. The launcher therefore keeps calling it a beta
until the publisher changes it.

## The five false "1.0.0" offers

| Product | Installed | Evidence | 1.1.0 resolution |
|---------|-----------|----------|------------------|
| IH1 | 0.6.0 | Every 0.6.0-labelled commit (29c14ce..97decae) changes docs or the UI test only. 1.0.0 (bad885d) changes only the version, installer title and release tooling. | NoPluginChanges (reviewed equivalence, with its basis) |
| Atelier | 0.4.0 | v0.4 has one source state (ec77714). 1.0.0 (7fd3cbb) changes only the version and tooling. | NoPluginChanges |
| Kural | 0.2.0 | 0.2.0 spans plug-in code commits f843577→7a93c42, so equivalence cannot be verified. | UpdateUnverified (not counted as an update; installable from its page) |
| X | 0.1.0 | Installed before the 0.3–0.5.2 work (3D UI, 114 parameters, presets). **The evidence contradicts "no changes"**: 1.0.0 is a real change from 0.1.0, but no published release is 0.1.0, so the launcher cannot prove which build is installed. | UpdateUnverified; flagged to the owner |
| Isai | 0.13.0 | The source is private, so nothing can be verified. | UpdateUnverified |

Anbu, Neethi and Thudi are fingerprint-matched to the 1.0.0 builds and resolve to Current. The screenshot
fleet resolves to **0 updates**; 1.0.1 showed 5.

## Prompt editor: Save, then the same prompt cannot be reopened

1. In `PromptsViewModel.Save()`, `_store.Save` runs first, then `Reload()`.
2. `Reload()` calls `Items.Clear()` **without** `_suppressSelection`.
3. The ListBox's two-way `SelectedItem` pushes `Selected = null`. The setter is not suppressed, so it runs
   `Open(null)`: `_editing = null`, and **the editor closes**. This is the first wrong value: a list-reset
   side effect is treated as the user's choice.
4. `Reload()` then re-selects the saved item **with** suppression, so the row looks selected while the
   editor stays closed.
5. A click on that row changes nothing for the ListBox (it is already selected), so `Selected` is not set
   and nothing opens. Only New, or choosing another row first, recovers. The search debounce reaches the
   same `Reload()` path.

Fix (1.1.0):
- `Reload()` reconciles in place (`ListReconciler`, using `ObservableCollection.Move`), all under
  suppression.
- A null from the list never closes the open prompt.
- `Activate()` (click, Enter) opens a prompt even when its row is already selected.
- A failed save keeps the draft.
- A saved prompt hidden by the search says "Saved; hidden by the search filter".

The tests are `ListReconcilerTests` (Linux). The UI check runs in the Windows CI run (`ci/measure.ps1`):
save, then reopen the same prompt.
