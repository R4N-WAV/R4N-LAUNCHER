# R4N Launcher for the phone

A browser version of the launcher for mobile, with two parts only:

- **Prompts**: write, search, pin, duplicate, delete with Undo, and Copy exactly what is on screen. Prompts are
  kept in this browser on this phone (localStorage) and never sent anywhere. **Import / Export** (menu ⋯) use the
  desktop launcher's file format (`r4n-prompts`, version 1) with the same rules: identical prompts are skipped,
  a changed prompt with a known id is kept as a copy. Export on the PC and import here to carry your library
  over, and the other way round.
- **Send to desktop / Send to phone**: your whole prompt library as one link. In the desktop launcher,
  Prompts › ⋯ › **Send to phone…** shows a QR code (or a link to copy when the library is too big for one); open
  it on the phone and tap Import. On the phone, Prompts › ⋯ › **Send to desktop** shares or copies a link; paste
  it in the desktop launcher under Prompts › ⋯ › **Receive from phone…**. The prompts travel after the `#` of the
  link, which browsers never send to the server, so they are not stored online on the way; anyone who has the
  link can read them, so send it only to yourself. Format (shared with
  `src/R4N.Launcher.Core/Prompts/PromptTransfer.cs`): `#/receive/z` + base64url of the deflate-raw compressed
  export JSON (`j` + base64url of the plain JSON where the browser cannot compress).
- **Updates**: *Check for updates* reads the catalog again and says what it found or why it failed. Latest is the
  highest published version by semantic-version precedence, as on the desktop. Set *You have* on a plug-in's
  page and the phone tells you when there is an update for it; "New at the check" lists what changed since
  the previous check. Nothing is installed from the phone.

It works offline after the first visit (service worker) and can be added to the home screen (Share > Add to Home
Screen on iPhone, menu > Install app on Android).

## How it is published

`.github/workflows/web.yml` deploys `web/` to GitHub Pages: `https://r4n-wav.github.io/R4N-LAUNCHER/`.
Browsers cannot read `catalog.json` from the release download (no CORS headers), so the workflow downloads it,
verifies its Sigstore signature with `catalog/envelope.py` (the launcher's own rule), and publishes the feed
as `feed.json` with `catalog-meta.json` beside the page. A catalog that does not verify is not published. It
runs after every catalog run, on changes to `web/`, and hourly.

One-time setup: **Settings > Pages > Build and deployment > Source: GitHub Actions**. The workflow deploys from
the default branch (and after catalog runs); a push to another branch only builds and checks the site.

Try it locally: put a `feed.json` in `web/` (the payload of `catalog.json`, e.g.
`python catalog/envelope.py verify catalog.json --extract web/feed.json`) and run
`python -m http.server --directory web`.
