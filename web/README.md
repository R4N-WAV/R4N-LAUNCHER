# 4 Audio Launcher for the phone

A browser version of the launcher for mobile, with two parts only:

- **Prompts**: write, search, pin, duplicate, delete with Undo, and Copy exactly what is on screen. Prompts are
  kept in this browser on this phone (localStorage) and never sent anywhere. **Import / Export** (menu ⋯) use the
  desktop launcher's file format (`r4n-prompts`, version 1) with the same rules: identical prompts are skipped,
  a changed prompt with a known id is kept as a copy. Export on the PC and import here to carry your library
  over, and the other way round.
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

## Download page

`web/download/index.html` is a password-protected download page for the Windows setup, published with the site at
`…/R4N-LAUNCHER/download/`. The download details are encrypted in the page (AES-256-GCM, key from the password by
PBKDF2-SHA-256, 600,000 iterations), so the link cannot be read without the password. Rebuild it for a new release
or a new password with `node download/seal.mjs '<password>' web/download/index.html` (template:
`download/page.template.html`). The password itself is never stored in the repository.
