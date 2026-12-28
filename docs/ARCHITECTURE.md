# How the 4 Audio Launcher (formerly R4N Launcher) works

## Processes and privileges

There is one ordinary-user process (WPF UI plus the core library). It never runs elevated. Installing,
updating, repairing and removing run each **product's own installer** (Inno Setup, NSIS, X Setup) with a
Windows permission prompt for that one run. The installer stays the single owner of a product's files and
its Apps & Features entry, so installs made before the launcher existed and installs made by the launcher are
the same thing. There is no tray agent, no service, no startup task and no background process after exit.
While the window is open, the only timers are a catalog check every 6 hours and, while a listening example plays, its position display. Plug-in binaries are never loaded.

## The Library (2.0)

- **One list for both devices.** `library/library.json` assigns every product ID to a section and describes the
  applications (`tool.*`). The desktop embeds it, the phone gets it from `library/build_site.py`. An ID that is not in
  it appears under *Other plugins*; a duplicate ID is shown once and logged. Applications never reach the operation
  engine.
- **The desktop's pictures** (since 2.0.0-beta.2). `library/stage/` holds a still and a short silent film for every
  product and application, made by `library/stage.py` from Blender renders (`library/stage/source/`). `StageView` shows
  one at a time. The still is packaged in the program and checked by digest; the film (JPEG pictures in one
  file, also checked) lies beside the program and ends exactly on the still. The launcher plays it itself: Windows' own
  video player changed the colours, differently per PC. The words and buttons are ordinary controls bound to
  the same view models as the list and never wait for a picture. No picture (a product newer than this build): the name
  on a dark ground. Reduced motion, or a missing or damaged film: the still. On a slow PC late
  pictures are skipped. At most three decoded stills are kept, and the player is gone as soon as the still is up.
- **The phone** shows the same scenes, rendered upright (`library/stage/phone/`): native scroll snapping, one hardware-decoded
  film at a time, everything stored on the phone ([web/README.md](../web/README.md)). `library/orbs.py` crops the reviewed
  screenshot of each product to the small square picture of its list.
- **Nothing runs while nothing moves.** Neither has a clock, decoder or timer between two choices.
- **One ticket per operation.** `OperationLedger` gives every install, repair, removal or check its own ticket and
  cancellation. A late callback of an older attempt changes nothing, and progress only shows what the
  engine reported. Success is shown after a fresh look at the PC agrees with it.
- **Preferences** (`library-view.json`): view, the picture that was up last, window size, and addresses entered for applications without a
  confirmed one. It is never exported or logged; `settings.json` stays as 1.x wrote it.

## Catalog: where versions come from

```
plug-in repo (any branch) --tag / Run workflow / release.json--> GitHub release vX.Y.Z + r4n-manifest.json
        |                                                  (private repos: identical distribution copy here)
        v
catalog.yml (hourly) -- checks every manifest against the uploaded files --> feed.json
        -- Sigstore keyless signature (this workflow's identity, Rekor log, timestamp) --> catalog.json
        v
launcher -- verifies the signature offline (embedded Sigstore root, identity, time), bounds every field -->
```

The launcher:
- shows two facts for every product, everywhere: **Installed** (what this PC has) and **Latest** (the highest
  published version, by semantic-version precedence, whatever its publication channel: a GitHub pre-release is a
  published release like any other, and a version only has a suffix such as `-beta.2` if it was published with one);
- picks versions by semantic-version order, never by date;
- respects the minimum launcher version and Windows build: a Latest this PC cannot install is still shown as
  Latest, with the reason, and is never offered as an update;
- offers Update only when Latest is newer than Installed and its plug-in files verifiably differ; an installed
  build newer than Latest (a local build) is never downgraded;
- refuses a same version published twice with different files (the catalog builder drops both);
- applies the publisher's **version corrections** (`catalog/reviewed.json`): a release published under a label that
  only renumbered an existing build (IH1 0.6.0, Atelier 0.4.0, Kural 0.2.0 and X 0.5.2 were published as 1.0.0)
  reads as its own version; the published label is kept as `publishedVersion` for audit and to recognise installer
  records that carry it. Applied to the exact buildId only, never by the string "1.0.0";
- checks automatically on start when the cache is older than 30 min and every 6 h; **Check for updates always reads
  the catalog again** (Cache-Control: no-cache, conditional on the ETag of the verified catalog in use), joins a
  check already running, and only waits when the server asked it to (Retry-After, rate-limit reset);
- says what the check found ("Checked just now · 1 update", "no newer published versions") or why it failed
  (offline, timeout, rate limit, refused, not found, failed verification) and keeps the last verified catalog.

### Product pages

Each product has a publisher-authored page per release (`catalog/presentation/<productId>.json` and its media):
purpose, two to four features naming the real controls, captioned screenshots attested for that release, listening
examples when supplied, facts, and a logo-led square cover. `build_feed.py` publishes pages in the signed catalog
(media at the commit's immutable URL, checked against their digests first); the launcher packages the same files as
its offline baseline. A page is switched as one unit: a complete page replaces the previous one, lists are never
merged, a lower revision needs an explicit rollback, a new brand revision needs a cover made for it. When Latest
has no page yet, the last page stays, labelled with its version.

### Local records

A versioned recovery runs before any operation: receipts that name a corrected build by its published label get the
corrected version (the label is kept) and an entry in `version-recovery.jsonl`. Plug-in files are never touched.

## Detection

For each product the launcher reads the installer's uninstall record (by the installer's key, from the signed
catalog) and looks for the bundle in:
- the record's install location;
- `%CommonProgramFiles%\VST3`;
- `%LocalAppData%\Programs\Common\VST3`;
- any folders added in Settings.

It never scans whole drives. It identifies the build by SHA-256 of the plug-in binary against every published
build, with results cached by size and timestamp. It reports:
- "version unknown" when that does not match;
- duplicates, with their paths;
- record and file disagreements;
- copies made by hand. These are shown, but not changed until installed from the launcher.

## An operation

1. Download into the package cache, hashing while writing. Resume only when the server confirms the same
   asset with a Range response. Disk space is checked first, and a mismatch deletes the file.
2. Keep the verified installer open read-only (no writers, no delete or rename) and hash it again through that
   handle. The bytes the elevated installer reads are therefore the bytes that were verified.
3. Ask Windows Restart Manager whether an app (for example the DAW) holds the plug-in open. If one does,
   wait: say which app it is and offer Retry without downloading again.
4. Copy any files the producer put inside the plug-in folder to `Documents\4 Audio\Launcher\Preserved files`.
5. Journal the step, then run the installer with the family's fixed quiet arguments. Commands, flags and paths
   never come from remote data.
6. Do not trust the exit code alone: re-detect, then check the version and every file digest. Only then write
   the receipt.
7. On the next start, an interrupted operation (closed window, crash, power loss) is reconciled from the
   journal and the actual state.

**Repair** works like this:
- It identifies the installed build, then checks each file. If all match: "Installation verified".
- Otherwise it re-runs that same build's installer (cached or downloaded), checks again and reports how many
  files were restored.
- If the build can't be identified or is no longer published, it explains this and offers a separately
  labelled Reinstall.

**Uninstall** runs the product's uninstaller, waits until the record and the bundle are gone, and keeps
presets and settings (they are outside the bundle).

## Prompts

A single SQLite file in `%LocalAppData%\4 Audio\Launcher`:
- Schema v1: `prompts(id, title, body, pinned, createdUtc, editedUtc, deletedUtc)`, with parameterized
  statements and transactional migrations. A library from a newer launcher is refused rather than changed.
- Order: pinned first, then edited time descending, then id.
- Delete is a soft delete with Undo; deleted rows are purged after 30 days.
- Copy puts the saved body on the clipboard as Unicode text, unchanged.
- Export is versioned UTF-8 JSON. Import is validated first and applied in one transaction: identical prompts
  are skipped, and a changed prompt with a known id is kept as a separate copy.
- Prompt text never reaches logs or the network.
