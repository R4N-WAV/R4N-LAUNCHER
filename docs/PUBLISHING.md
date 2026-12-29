# Publishing R4N plug-ins to the launcher

The launcher shows whatever the **signed catalog** lists. The catalog is rebuilt every hour by
`.github/workflows/catalog.yml` in this repository from the products' GitHub releases. The launcher never needs
rebuilding to show a new version or a new product.

## Ship a release from any branch

In the plug-in's repository (the first nine are set up this way; MQ-5 publishes its setup without a manifest, see below), on the branch you want to ship:

1. Set the version in the source (`project(<Name> VERSION x.y.z)` in `CMakeLists.txt`; Cry: the `VERSION` file).
   Use a new number for every release: a version that is already published is never replaced.
2. Ask for the release, any one of:
   - push a tag: `git tag v1.0.1 && git push origin v1.0.1`
   - GitHub website: **Actions → (the build workflow) → Run workflow**, choose the branch, enter `1.0.1` as *release*
   - commit `.github/r4n/release.json` with `{"version": "1.0.1"}` on that branch (works from the phone).
     Isai only builds commits marked `[release]` or `[test build]`, so put `[release]` in that commit message.
3. The workflow builds, runs the product's tests and its installer test, then publishes release `v1.0.1`.
   Assets get version-stamped names and an `r4n-manifest.json` (every file with its SHA-256). The release is a
   draft until each upload has been downloaded again and compared.
4. The catalog workflow picks it up at its next run, checks the manifest against the uploaded files and signs it.
   GitHub runs the hourly schedule irregularly (on 6-7 December 2026 it ran at 12:57, 21:23 and 03:38 UTC), so
   after publishing: **R4N-LAUNCHER → Actions → catalog → Run workflow**. Then **Check for updates** in the
   launcher shows it at once.

Every published release counts (launcher 1.2.0): a GitHub release marked *pre-release* is shown and offered like
any other, and **Latest** is simply the highest version. Give a release a pre-release suffix (`1.7.0-beta.1`) when it
should rank below the final `1.7.0`. Drafts are never read.

## The product page that comes with a release

Every release should come with its page (`catalog/presentation/<productId>.json`): purpose, two to four features
that name the real controls of that build, screenshots captured from that build, listening examples if you have
them, and the cover. `catalog/tools/make_pages.py` holds the reviewed copy and writes the files;
`catalog/tools/make_covers.py` builds the covers from the sources in `catalog/presentation/sources`.

- Point `releaseId`/`version` at the new release and raise `revision`. A changed page with the same revision is left
  out of the catalog.
- Compare with the previous release: remove features the build no longer has (list them in `featuresRemoved`),
  recapture screenshots whose UI changed, and set `verifiedRelease` of every screenshot you keep to the new version
  only after checking it against the new build.
- A new logo or colour scheme is a new `brand.revision`, and needs a cover made for it (`brandRevision`).
- After changing a screenshot, run `python library/orbs.py` (the website and the launcher tests refuse stale art).
  A fact may have 120 characters at most.
- Copy or art can be corrected without a plug-in release: raise `revision`, nothing is reinstalled.

## Version corrections

When a release was published under a label that is not the product's own version (the publisher kit's first
numbered releases renumbered IH1 0.6.0, Atelier 0.4.0, Kural 0.2.0 and X 0.5.2 to 1.0.0), add a `correction` for
its exact buildId in `catalog/reviewed.json` with the evidence. Published releases are never changed or deleted
for this. Next releases of those products continue from their own versions (for example IH1 0.6.1 or 0.7.0) or
from 1.0.1 and later; both rank above the corrected version.

## Private source repositories (Isai, Neethi)

Their binaries must be public for the launcher, and their code stays private. The catalog serves them from
distribution copies in this repository (`r4n.isai-v1.0.0` and so on: identical bytes, same manifest). For a new
private release, use one of these:
- **Automatic:** add a repository secret `R4N_SOURCE_TOKEN` here, holding a fine-grained GitHub token with
  *Contents: read* on the private product repositories. The catalog workflow then copies each new release by
  itself.
- **By hand:** see `mirror/README.md`.

## Add a new plug-in

1. Give the repository a release workflow like the others. Copy `publisher/kit/` into `.github/r4n/` and a
   `publish` job like the one in `anbu/.github/workflows/build.yml`. Set `PRODUCT_ID`, which is
   `r4n.<name>`, permanent, and never reused. Also set the installer family (`inno`, `nsis` or `xsetup`), the
   uninstall key (`{AppId}_is1` for Inno) and the bundle name.
2. Either add the product to `catalog/sources.json` (name, repository, optional artwork in `catalog/art/`), or
   just add the topic **`r4n-plugin`** to the public repository. Topic-discovered products from the R4N-WAV
   account appear automatically. The topic is only a hint: a product shows up only with a valid manifest whose
   files match the release.
3. The installer must support a silent install that returns exit code 0 on success, and write an Apps &
   Features entry (`DisplayVersion`, `InstallLocation`, `UninstallString`). Inno Setup and NSIS do this already.
   Families other than the three above need a new adapter in the launcher (`InstallerAdapters.cs`).

## MQ-5 (r4n.mq5)

MQ-5 (`R4N-WAV/MQ-5`) is approved in `catalog/sources.json` as `r4n.mq5`, with its cover
(`catalog/presentation/assets/r4n.mq5/cover.jpg`, made by `make_covers.py`; interim until its mark and finish are
chosen) and its page (`make_pages.py`). Its v0.1.0 release carries only `MQ-5-0.1.0-win-x64-setup.exe` (NSIS) and
test zips, no `r4n-manifest.json`, so the catalog verifies it from the setup like Cry 1.6.0 (`withoutManifest`:
family `nsis`, uninstall key `R4N MQ-5`, bundle `MQ-5.vst3`). The setup must stay the only `.exe` on a release.
Next releases should come from a `publish` job with the publisher kit (`PRODUCT_ID=r4n.mq5`, same family, key and
bundle). Mark test builds as GitHub pre-releases; v0.1.0 is not marked, so it is listed as stable.

## Ninaivu (r4n.ninaivu)

Ninaivu (`R4N-WAV/Ninaivu`, 4 Audio tape delay with five cartridges) is approved in `catalog/sources.json` as
`r4n.ninaivu`, with its cover (`catalog/presentation/assets/r4n.ninaivu/cover.jpg`, made by `make_covers.py` from the
wordmark printed on its rendered face). Its repository carries the publisher kit (`.github/r4n/`) and a `publish`
job in `.github/workflows/build.yml`: family `inno`, uninstall key `{6DD3E2D4-267A-4BC6-B04C-F56A2DDA196B}_is1`,
bundle `NINAIVU.vst3`. Every push builds and tests on Windows (ctest, validator, installer test); nothing is
published until a release is requested (a `v*` tag, or Run workflow with *release*). **v0.1.0** was published on
2026-12-21 from commit 9f75949 (buildId `r4n.ninaivu@0.1.0+9f7594963e56.8f5cc360490e`, stable) and its page is in
`make_pages.py`. Its screenshots come from the same UI code built on Linux (Xvfb), not from the Windows installer;
the page says so. Not yet checked in FL Studio.
**v0.2.0** followed on 2026-12-23 from commit 03bb2ce (buildId `r4n.ninaivu@0.2.0+03bb2ce4d08c.44edbbe7807c`, stable)
with a new face, cover and page (revision 2). Its screenshots are the Windows build of that commit, taken by the
"Editor on a Windows desktop" step of its workflow. Not yet checked in FL Studio.
**v0.3.0** followed on 2026-12-24 from commit a73dc9f (buildId `r4n.ninaivu@0.3.0+a73dc9f39571.81df09cf8c7a`, stable)
with a rebuilt tape engine and page revision 3; same cover, screenshots from that Windows release run. Not yet checked in
FL Studio or by ear.
**v0.4.0** followed on 2026-12-25 from commit 0a0b507 (buildId `r4n.ninaivu@0.4.0+0a0b50744f37.c301b527f039`, stable)
with the opened first echo, whole held notes in Grain, right-click entry and a lower panel; page revision 4, same cover.
Its screenshots are the Windows build of commit 7b95ac4, whose editor, presets and face are identical. Not yet checked in
FL Studio or by ear.

## Kural (r4n.kural)

**v2.0.0-beta.1** was published on 2026-12-24 from commit 3af0ce6 on `claude/charming-hypatia-9jd9qf` (buildId
`r4n.kural@2.0.0-beta.1+3af0ce67cbd9.2b00be496842`) with page revision 2; same cover. It is listed under **Effect** (`library/library.json`);
a desktop launcher shows that from the first build made after this change, the phone page at once. Its version comes from the file `VERSION`.
Screenshots are the released source rendered by KuralSnapshot on Linux. Not yet checked in FL Studio or by ear.

## Trust model

- The catalog is signed **keylessly with Sigstore**, so there is no key to keep, rotate or leak. The signing
  certificate is issued to `R4N-WAV/R4N-LAUNCHER/.github/workflows/catalog.yml@refs/heads/*` by GitHub Actions
  OIDC and recorded in the public Rekor log. The launcher verifies all of this offline, with the Sigstore trust
  root built into it, before it uses anything in the catalog.
- **Revocation:** delete or fix the release; the next catalog run drops it. A launcher refuses a catalog older
  (by sequence) than one it already trusts. A catalog not re-signed for 30 days is shown as out of date.
- **Root rotation:** if Sigstore rotates its public-good root, replace
  `src/R4N.Launcher.Core/Trust/sigstore-trusted-root.json` with the new `trusted_root.json` from
  sigstore/root-signing and ship a launcher update.
- Anyone who can push to a branch of R4N-LAUNCHER can sign a catalog, so treat write access to this
  repository like a signing key. The same holds for write access to the plug-in repositories and their
  releases.

## Old moving releases and the release branches

The release set-up lives on branch `claude/clever-knuth-7syfzn` in each plug-in repository, which has published
v1.0.0. Until that branch is merged into a repository's main branch, pushes to main still run the old workflow.
For Anbu, Thudi, Neethi and Kural that means the `latest` release is recreated; Isai's `test-build` works the
same way. Merge the branch (or copy its `.github/` changes) to stop that.

The old `latest` / `test-build` releases are ignored by the launcher (they have no manifest). They were left in
place in case the R4N website links to them. Delete them on GitHub once nothing links there any more.
