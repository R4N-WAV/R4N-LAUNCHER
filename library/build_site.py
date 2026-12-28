#!/usr/bin/env python3
"""Builds the phone site: web/ and the Library's own files, plus the verified feed's newer pictures.

  python library/build_site.py --out site [--feed site/feed.json]

The page's code, style and data go to v/<id>/, where <id> is the digest of all of them: a phone never mixes two
versions, and the service worker's cache carries the same id. Pictures have their digest in their name and never change.

--feed is the payload of a catalog whose signature was verified before (web.yml). When a product's screenshot there
differs from the packaged one, it is fetched from its pinned commit, checked (place, type, size, digest) and turned
into the picture for its ball; orbs.json says which picture belongs to which screenshot. A picture that cannot be
fetched or fails a check leaves the packaged one in place. The feed itself is not changed."""
import argparse, hashlib, io, json, pathlib, re, shutil, sys, urllib.request
from concurrent.futures import ThreadPoolExecutor

from PIL import Image

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import orbs

ROOT, LIB, WEB = orbs.ROOT, orbs.LIB, orbs.ROOT / "web"
PINNED = re.compile(r"https://raw\.githubusercontent\.com/r4n-wav/r4n-launcher/[0-9a-f]{40}/catalog/presentation/assets/(?!.*\.\.)[A-Za-z0-9._/-]+", re.I)
TYPES = {"image/png": "PNG", "image/jpeg": "JPEG", "image/webp": "WEBP"}
MAX_BYTES, MAX_PIXELS = 8 << 20, 40_000_000
CODE = ["app.js", "core.js", "library.js", "style.css"]


def fetch(url, limit):
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "launcher-site-build"}), timeout=30) as r:
        if r.geturl() != url:
            raise ValueError("redirected")
        return r.read(limit + 1)


def checked(asset, get=fetch):
    """The picture's bytes, only if everything the feed says about it is true."""
    url, size, kind = asset.get("path", ""), asset.get("size"), TYPES.get(asset.get("type"))
    if not PINNED.fullmatch(url):
        raise ValueError("not a pinned address of the catalog")
    if kind is None or not isinstance(size, int) or not 0 < size <= MAX_BYTES:
        raise ValueError("type or size is not allowed")
    data = get(url, size)
    if len(data) != size or orbs.sha(data) != str(asset.get("sha256", "")).lower():
        raise ValueError("size or digest differs")
    with Image.open(io.BytesIO(data)) as im:
        if im.format != kind or im.width * im.height > MAX_PIXELS:
            raise ValueError(f"it is {im.format} {im.width}x{im.height}")
        im.verify()
    return data


def from_feed(feed, lib, index, art, get=fetch):
    """id -> picture entry for the products whose verified screenshot is not the packaged one."""
    out, said = {}, []

    def one(p):
        pid, page, o = p["productId"], p.get("presentation"), lib.get("heroes", {}).get(p["productId"], {})
        if not re.fullmatch(r"[a-z0-9]+(\.[a-z0-9-]+)+", pid) or not page:
            return None
        a = orbs.hero_of(page, o)
        if a is None or index["orbs"].get(pid, {}).get("source") == a.get("sha256"):
            return None
        return pid, orbs.bake_files(pid, checked(a, get), o.get("focal", [0.5, 0.5]), o.get("inset", False), o.get("gain", 1.0), art)

    with ThreadPoolExecutor(4) as pool:
        for p, job in [(p, pool.submit(one, p)) for p in feed["products"]]:
            try:
                if r := job.result():
                    out[r[0]] = r[1]
                    said.append(f"{r[0]}: new picture {r[1]['key']}")
            except Exception as e:  # one picture must not stop the feed: the packaged one stays
                said.append(f"{p.get('productId')}: packaged picture kept ({type(e).__name__}: {e})")
    return out, said


def once(text, old, new):
    if text.count(old) != 1:
        raise SystemExit(f"expected exactly one {old!r}")
    return text.replace(old, new)


def build(out, feed=None, get=fetch):
    if problems := orbs.check():
        raise SystemExit("\n".join(problems))
    lib, index = orbs.load(), json.loads((orbs.ART / "index.json").read_text(encoding="utf-8"))
    out.mkdir(parents=True, exist_ok=True)
    skip = {"README.md", "index.html", "sw.js", "name.woff2", *CODE}
    for f in WEB.rglob("*"):
        rel = f.relative_to(WEB)
        if f.is_file() and str(rel) not in skip:
            (out / rel).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(f, out / rel)

    art, media = out / "art", out / "media"
    art.mkdir(exist_ok=True)
    for f in orbs.ART.glob("*.jpg"):
        shutil.copyfile(f, art / f.name)
    paths = {}
    for name, m in index["media"].items():
        p = pathlib.PurePosixPath(name)
        paths[name] = {"path": f"media/{p.parent}/{p.stem}-{m['sha256'][:12]}{p.suffix}", "width": m["width"], "height": m["height"]}
        (out / paths[name]["path"]).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(LIB / "media" / name, out / paths[name]["path"])

    # the Library's full-screen pictures and films, and what the plug-ins are for: all there before the first check
    upright, stage = json.loads((LIB / "stage" / "phone.json").read_text(encoding="utf-8"))["pictures"], {}
    (out / "stage").mkdir(exist_ok=True)
    for i, e in upright.items():
        stage[i] = {k: f"stage/{e[k]['file']}" for k in ("start", "still", "film")} | {k: e[k] for k in ("width", "height", "tint", "tiny")}
        for k in ("start", "still", "film"):
            shutil.copyfile(LIB / "stage" / "phone" / e[k]["file"], out / stage[i][k])
    names = {p["productId"]: p["displayName"] for p in json.loads((ROOT / "catalog" / "sources.json").read_text(encoding="utf-8"))["products"]}
    known = [{"id": i, "name": names[i], "purpose": json.loads((orbs.PAGES / f"{i}.json").read_text(encoding="utf-8"))["purpose"]} for i in lib["groups"] if i in names and (orbs.PAGES / f"{i}.json").is_file()]

    slim = lambda e: {"source": e["source"], "files": {s: {"path": f["path"], "size": f["size"]} for s, f in e["files"].items()}}
    data = {"version": json.loads((ROOT / "release.json").read_text(encoding="utf-8"))["version"],
            "map": lib, "media": paths, "orbs": {i: slim(e) for i, e in index["orbs"].items()}, "placeholder": slim(index["placeholder"]),
            "stage": stage, "known": known}
    files = {n: (WEB / n).read_bytes() for n in CODE}
    files["name.woff2"] = (WEB / "name.woff2").read_bytes()
    with Image.open(WEB / "icons" / "4_white.png") as mark:                      # the supplied 4, at the size the bar shows it on a 3x screen
        buf = io.BytesIO()
        mark.convert("RGBA").resize((round(84 * mark.width / mark.height), 84), Image.LANCZOS).save(buf, "PNG", optimize=True)
        files["mark.png"] = buf.getvalue()
    files["data.js"] = ("// built by library/build_site.py\nexport default " + json.dumps(data, ensure_ascii=False, sort_keys=True) + ";\n").encode()
    page, worker = (WEB / "index.html").read_text(encoding="utf-8"), (WEB / "sw.js").read_text(encoding="utf-8")
    still = ["manifest.webmanifest", *(f"icons/{f.name}" for f in sorted((WEB / "icons").iterdir()))]
    h = hashlib.sha256()
    for n, b in [*sorted(files.items()), ("index.html", page.encode()), ("sw.js", worker.encode()), *((n, (WEB / n).read_bytes()) for n in still)]:
        h.update(f"{n}\0{len(b)}\0".encode() + b)
    ident = h.hexdigest()[:12]
    folder = out / "v" / ident
    folder.mkdir(parents=True, exist_ok=True)
    for n, b in files.items():
        (folder / n).write_bytes(b)
    page = once(once(once(page, 'href="style.css"', f'href="v/{ident}/style.css"'), 'src="app.js"', f'src="v/{ident}/app.js"'), 'src="mark.png"', f'src="v/{ident}/mark.png"')
    # everything the first picture needs is asked for at once, not one file after the other
    page = once(page, "</head>", f'<link rel="preload" href="v/{ident}/name.woff2" as="font" type="font/woff2" crossorigin>\n' + "".join(f'<link rel="modulepreload" href="v/{ident}/{n}">\n' for n in ("app.js", "core.js", "library.js", "data.js")) + "</head>")
    (out / "index.html").write_text(page, encoding="utf-8")
    shell = ["./", *still, *(f"v/{ident}/{n}" for n in sorted(files)), *(e["start"] for e in stage.values()),
             *(f"art/{e['files']['256']['path']}" for e in [*index["orbs"].values(), index["placeholder"]])]
    later = [*(e["still"] for e in stage.values()), *(e["film"] for e in stage.values()), *(m["path"] for m in paths.values())]
    worker = once(once(once(worker, "const ID = 'dev'", f"const ID = '{ident}'"), "FILES = []", f"FILES = {json.dumps(shell)}"), "LATER = []", f"LATER = {json.dumps(later)}")
    (out / "sw.js").write_text(worker, encoding="utf-8")

    derived, said = from_feed(feed, lib, index, art, get) if feed else ({}, ["no feed: packaged pictures only"])
    (out / "orbs.json").write_text(json.dumps({"schema": 1, "orbs": {i: slim(e) for i, e in derived.items()}}), encoding="utf-8")
    (out / ".nojekyll").touch()
    print("\n".join(said + [f"site {ident}: {sum(f.stat().st_size for f in out.rglob('*') if f.is_file()) // 1024} KiB"]))
    return ident


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", required=True, type=pathlib.Path)
    ap.add_argument("--feed", type=pathlib.Path)
    a = ap.parse_args()
    build(a.out, json.loads(a.feed.read_text(encoding="utf-8")) if a.feed else None)
