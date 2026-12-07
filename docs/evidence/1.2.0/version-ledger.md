# Version recovery ledger (launcher 1.2.0)

Every product of the signed catalog (live sequence 3, generated 2026-12-06 21:23 UTC; the same releases as
sequence 2). "Published label" is the version the GitHub release and its `r4n-manifest.json` carry; it is never
changed. "Shown" is what launcher 1.2.0 reads after the publisher corrections in `catalog/reviewed.json`.

## Where the 1.0.0 came from

The first numbered releases were made on 2026-12-06 by the publisher-kit rollout (R4N-LAUNCHER `a8a6917`,
"Catalog, publisher kit and launcher core"; branch `claude/clever-knuth-7syfzn` of every plug-in repository). In
four repositories that rollout **changed the source version to 1.0.0 in the same commit that added the release
tooling**, so builds that already had a version were published as "1.0.0":

| Product | Renumbering commit (parent → commit) | What changed | Version before |
|---|---|---|---|
| IH1 | ih1 `97decae` → `3880f57` | `CMakeLists.txt` 0.6.0 → 1.0.0, installer title, release tooling | 0.6.0 (`29c14ce`) |
| Atelier | Sonic-Lab `ec77714` → `10bf691` | `CMakeLists.txt` 0.4.0 → 1.0.0, release tooling | 0.4.0 (`ec77714`) |
| Kural | Kural `7a93c42` → `69d56be` (+ `06f2703`, `e7e20c2` tooling) | `CMakeLists.txt` 0.2.0 → 1.0.0, installer welcome text, release tooling | 0.2.0 (`7a93c42`) |
| X | xbass `43fa23f` → `a252856` (+ `e7ded83` tooling) | `CMakeLists.txt` 0.5.2 → 1.0.0, About page VERSION line, quiet install modes in X Setup, release tooling | 0.5.2 (`a454f9e`…`43fa23f`) |

Launcher 1.1.0's fix only declared IH1 and Atelier *equivalent* to 0.6.0 / 0.4.0 and kept showing "Latest 1.0.0",
and it did nothing for Kural and X. That is why the 1.0.0 was "still visible after the previous fix request".

## Per product

| Product | Release (buildId) | Published label | Evidence | Disposition | Shown |
|---|---|---|---|---|---|
| Anbu | `r4n.anbu@1.0.0+497f1d2aaf20.fc87427e1c60` | 1.0.0 | `CMakeLists.txt` was already 1.0.0 before the rollout; v1.0.0 = tag `latest` = `497f1d2`, same bytes as the 2026-10-26 build | genuine 1.0.0, kept | 1.0.0 |
| Atelier | `r4n.atelier@1.0.0+7fd3cbb8ae45.66a292be51d9` | 1.0.0 | label-only commit above | **corrected** (catalog correction, label kept as `publishedVersion`) | 0.4.0 |
| Cry | `r4n.cry@1.0.0+86d4217a630c.7cc2f2abb18c` | 1.0.0 | `VERSION` file 1.0.0 at `86d4217` (first release) | genuine, kept | 1.0.0 |
| Cry | `r4n.cry@1.1.0+28f59474a041.6f18f2efdaef` | 1.1.0 | `VERSION` 1.1.0 at `28f5947`, published as a GitHub pre-release | genuine, kept; no longer hidden as "beta" | 1.1.0 |
| IH1 | `r4n.ih1@1.0.0+bad885debfbb.900f423861e3` | 1.0.0 | label-only commit above | **corrected** | 0.6.0 |
| Isai | `r4n.isai@1.0.0+2043922e0379.aae817647267` | 1.0.0 | distribution copy of private release v1.0.0; an earlier installed reading was 0.13.0 | **unresolved**: kept as published, marked for review; never an automatic update from 0.13.0. Missing evidence: the source version at Isai commit `2043922e0379` (private repository) | 1.0.0 (under review) |
| Kural | `r4n.kural@1.0.0+e7e20c2baf4e.0c78bfd9fc4b` | 1.0.0 | label-only commit above | **corrected** | 0.2.0 |
| Neethi | `r4n.neethi@1.0.0+40adbedda9f4.3bb7e6fa31aa` | 1.0.0 | earlier installed reading 1.0.0; private source; no conflicting evidence | kept as published | 1.0.0 |
| Thudi | `r4n.thudi@1.0.0+b80ff41da30e.9578f76be535` | 1.0.0 | `CMakeLists.txt` already 1.0.0; v1.0.0 = tag `latest` = `b80ff41` | genuine 1.0.0, kept | 1.0.0 |
| X | `r4n.x@1.0.0+e7ded83067e2.7a417583ec9b` | 1.0.0 | label commit above (plus installer quiet modes and the About text) | **corrected** | 0.5.2 |

The nine-row fixture from the older screenshot (Anbu 1.0.0, Atelier 0.4.0, Cry 1.1.0, IH1 0.6.0, Isai 0.13.0,
Kural 0.2.0, Neethi 1.0.0, Thudi 1.0.0, X 0.1.0) is a regression test (`ReleaseResolverTests`), not data: an
installed X 0.1.0 still reads "Installed 0.1.0, Latest 0.5.2", and the owner's Cry 1.5.0 is never replaced by
an older reading.

## Local records (migration)

- **Receipts** (`%ProgramData%\R4N\Launcher\receipts` or the user folder): a receipt for one of the four corrected
  buildIds that still says 1.0.0 gets the corrected version, keeps `publishedVersion: "1.0.0"`, and an entry is
  appended to `%LocalAppData%\R4N\Launcher\version-recovery.jsonl` (product, buildId, from, to, basis, time).
  Conditional per receipt, atomic write (stage + rename), unknown fields and timestamps kept, idempotent
  (`VersionRecoveryTests`). Genuine 1.0.0 receipts and receipts of later installs are not touched.
- **Release history** (`release-history.json`): entries are keyed by buildId and take the corrected version on the
  next merge; a legacy entry with the same version (IH1 "0.6.0, before numbered releases") is shown once, not
  rewritten.
- **Catalog cache:** the signed feed is never rewritten; corrections apply when it is read.
- **Installer records** (Apps & Features) still say 1.0.0 for these builds: the detector recognises the published
  label of the exact product and reads the corrected version, with a note on the plug-in page.
- **Plug-in files:** never written. No re-signing, retagging or republishing.
