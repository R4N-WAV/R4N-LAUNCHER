# How the R4N Launcher works

## Processes and privileges

There is one ordinary-user process (WPF UI plus the core library). It never runs elevated. Installing,
updating, repairing and removing run each **product's own installer** (Inno Setup, NSIS, X Setup) with a
Windows permission prompt for that one run. The installer stays the single owner of a product's files and
its Apps & Features entry, so installs made before the launcher existed and installs made by the launcher are
the same thing. There is no tray agent, no service, no startup task and no background process after exit.
While the window is open, the only timer is a catalog check every 6 hours. Plug-in binaries are never loaded.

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
- picks versions by semantic-version order, never by date;
- offers stable only unless beta is turned on;
- respects the minimum launcher version and Windows build;
- offers Update only when a version is strictly newer, and treats an older version as an explicit rollback;
- refuses a same version published twice with different files (the catalog builder drops both);
- refreshes on start when the cache is older than 30 min, on request, and every 6 h;
- uses ETag;
- backs off after failures (honouring `Retry-After`) and coalesces concurrent checks;
- shows the last verified catalog and its age when a check fails.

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
4. Copy any files the producer put inside the plug-in folder to `Documents\R4N Launcher\Preserved files`.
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

A single SQLite file in `%LocalAppData%\R4N\Launcher`:
- Schema v1: `prompts(id, title, body, pinned, createdUtc, editedUtc, deletedUtc)`, with parameterized
  statements and transactional migrations. A library from a newer launcher is refused rather than changed.
- Order: pinned first, then edited time descending, then id.
- Delete is a soft delete with Undo; deleted rows are purged after 30 days.
- Copy puts the saved body on the clipboard as Unicode text, unchanged.
- Export is versioned UTF-8 JSON. Import is validated first and applied in one transaction: identical prompts
  are skipped, and a changed prompt with a known id is kept as a separate copy.
- Prompt text never reaches logs or the network.
