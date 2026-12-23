# 4 Audio Launcher for the phone

A browser version of the launcher for mobile, with these parts:

- **Library**: every plug-in and application as a glass ball, in the same sections as on the desktop. Press shows the
  name, a tap opens the page; *Show names* keeps the names visible. One WebGL2 canvas (`scene.js`, shaders in
  `library/glass/`) draws behind real buttons; without accelerated 3D the buttons show still pictures. Applications
  have a page with pictures; Audio Gallery and SAMPLE open in their tab, others in the browser.

- **Prompts**: write, search, pin, duplicate, delete with Undo, and Copy exactly what is on screen. Prompts are
  kept in this browser on this phone (localStorage) and never sent anywhere. **Import / Export** (menu ⋯) use the
  desktop launcher's file format (`r4n-prompts`, version 1) with the same rules: identical prompts are skipped,
  a changed prompt with a known id is kept as a copy. Export on the PC and import here to carry your library
  over, and the other way round.
- **Gallery** and **Sample**: Audio Gallery and SAMPLE, opened inside the launcher above the menu. Each loads at its first
  visit and keeps running while another tab is open. They are pages of the same origin, so they use what they have
  stored in this browser. The launcher reads and writes none of it.
- **Updates**: *Check for updates* reads the catalog again and says what it found or why it failed. Latest is the
  highest published version by semantic-version precedence, as on the desktop. Set *You have* on a plug-in's
  page and the phone tells you when there is an update for it; "New at the check" lists what changed since
  the previous check. Nothing is installed from the phone.

It works offline after the first visit (service worker) and can be added to the home screen (Share > Add to Home
Screen on iPhone, menu > Install app on Android).

## How it is published

`.github/workflows/web.yml` builds the site with `library/build_site.py` (from `web/` and `library/`) and deploys it to GitHub Pages: `https://r4n-wav.github.io/R4N-LAUNCHER/`.
Browsers cannot read `catalog.json` from the release download (no CORS headers), so the workflow downloads it,
verifies its Sigstore signature with `catalog/envelope.py` (the launcher's own rule), and publishes the feed
as `feed.json` with `catalog-meta.json` beside the page. A catalog that does not verify is not published. It
runs after every catalog run, on changes to `web/` or `library/`, and hourly. A new screenshot in the verified feed
is checked (pinned address, type, size, digest) and becomes the picture in its ball; otherwise the packaged one stays.

The code goes to `v/<id>/`, named after its content. The service worker stores one complete version and keeps serving
it until the page has saved the open prompt and the producer presses Reload. It touches only its own caches: other
pages share this origin.

One-time setup: **Settings > Pages > Build and deployment > Source: GitHub Actions**. The workflow deploys from
the default branch (and after catalog runs); a push to another branch only builds and checks the site.

Try it locally:

```bash
python catalog/envelope.py verify catalog.json --extract feed.json
python library/build_site.py --out site --feed feed.json && cp feed.json site/
python -m http.server --directory site
```

Tests: `node --test tests/web/core.test.mjs tests/web/site.test.mjs` and `python -m unittest tests/test_site.py`.

## Download page

`web/download/index.html` is a password-protected download page for the Windows setup, published with the site at
`…/R4N-LAUNCHER/download/`. The download details are encrypted in the page (AES-256-GCM, key from the password by
PBKDF2-SHA-256, 600,000 iterations), so the link cannot be read without the password. Rebuild it for a new
password with `node download/seal.mjs '<password>' web/download/index.html <version>` (template:
`download/page.template.html`). Another release needs no password: `node download/seal.mjs --release <version> '<size>'
web/download/index.html`. The password itself is never stored in the repository.
