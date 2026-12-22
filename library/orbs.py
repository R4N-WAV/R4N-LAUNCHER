"""The screens inside the glass balls of the Library.

  python library/orbs.py            build library/art/ (512 and 256 px screens, index.json)
  python library/orbs.py --check    exit 1 when library/art/ does not match library.json, the screenshots or this recipe

A real plug-in or application screen becomes a square texture, cropped in linear light around its reviewed focal point.
The glass itself is not in it: library/glass/orb.frag refracts and lights it on the sphere mesh.
src/R4N.Launcher.Core/Library/OrbOptics.cs makes the same square for a product page newer than this build; a golden
image in the tests keeps the two equal. Originals are never changed."""
import argparse, concurrent.futures, hashlib, io, json, os, pathlib, sys
os.environ.setdefault("OPENBLAS_NUM_THREADS", "1")      # one process per picture already uses every core
import numpy as np
from PIL import Image

RECIPE = 2
SIZES = (512, 256)
ROOT = pathlib.Path(__file__).resolve().parent.parent
LIB, ART, PAGES = ROOT / "library", ROOT / "library" / "art", ROOT / "catalog" / "presentation"


def to_linear(v):
    v = np.asarray(v, np.float32) / 255.0
    return np.where(v <= 0.04045, v / 12.92, ((v + 0.055) / 1.055) ** 2.4).astype(np.float32)


def to_srgb(v):
    v = np.clip(v, 0, 1)
    return np.floor(np.where(v <= 0.0031308, v * 12.92, 1.055 * np.power(v, 1 / 2.4) - 0.055) * 255 + 0.5).astype(np.uint8)


def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def box_axis(n_src, start, length, n_out):
    """Area-average weights for n_out cells over [start, start+length) source pixels, clamped to the image."""
    edges = start + length * np.arange(n_out + 1, dtype=np.float64) / n_out
    w = np.zeros((n_out, n_src), np.float32)
    for i in range(n_out):
        lo, hi = edges[i], edges[i + 1]
        if hi - lo < 1:                       # magnified: linear interpolation at the cell centre
            c = min(max((lo + hi) / 2 - 0.5, 0), n_src - 1)
            k = int(np.floor(c)); f = c - k
            w[i, k] += 1 - f
            w[i, min(k + 1, n_src - 1)] += f
            continue
        for k in range(max(0, int(np.floor(lo))), min(n_src, int(np.ceil(hi)))):
            w[i, k] = max(0.0, min(hi, k + 1) - max(lo, k))
        s = w[i].sum()
        if s > 0:
            w[i] /= s
        else:
            w[i, min(max(int(lo), 0), n_src - 1)] = 1
    return w


def crop(lin, x, y, w, h, n):
    wy = box_axis(lin.shape[0], y, h, n)
    wx = box_axis(lin.shape[1], x, w, n)
    rows = (wy @ lin.reshape(lin.shape[0], -1)).reshape(n, lin.shape[1], 3)
    return (wx @ rows).astype(np.float32)


def bilinear(img, u, v):
    h, w = img.shape[:2]
    x, y = np.clip(u * w - 0.5, 0, w - 1), np.clip(v * h - 0.5, 0, h - 1)
    x0, y0 = np.floor(x).astype(int), np.floor(y).astype(int)
    x1, y1 = np.minimum(x0 + 1, w - 1), np.minimum(y0 + 1, h - 1)
    fx, fy = (x - x0)[..., None], (y - y0)[..., None]
    return (img[y0, x0] * (1 - fx) + img[y0, x1] * fx) * (1 - fy) + (img[y1, x0] * (1 - fx) + img[y1, x1] * fx) * fy


def screen(rgb, focal, inset=False, gain=1.0, n=512):
    """The square screen that stands inside the ball: the largest square around the focal point, or (inset, for a very
    wide interface) the whole panel over a blurred continuation of itself. gain lifts a nearly black interface."""
    lin = to_linear(rgb)
    if gain != 1:
        lin = np.minimum(1, lin * gain)
    h, w = lin.shape[:2]
    a = w / h
    sx, sy = min(1, 1 / a), min(1, a)
    fx = min(max(focal[0], sx / 2), 1 - sx / 2)
    fy = min(max(focal[1], sy / 2), 1 - sy / 2)
    c = crop(lin, (fx - sx / 2) * w, (fy - sy / 2) * h, sx * w, sy * h, n)
    if inset:
        g = (np.arange(n, dtype=np.float32) + 0.5) / n * 2 - 1
        qx, qy = np.meshgrid(g, g)
        soft = crop(lin, 0, 0, w, h, 8)                      # 8 cells, interpolated: a very soft continuation
        c = bilinear(soft, 0.5 + 0.5 * qx, 0.5 + 0.5 * qy) * 0.6
        half = 0.88 / a                                       # the panel is 1.76 wide in a square of 2
        px, py = qx / 0.88, qy / half
        panel = bilinear(crop(lin, 0, 0, w, h, n), 0.5 + 0.5 * px, 0.5 + 0.5 * py)
        cover = smoothstep(0, 0.10, (1 - np.abs(px)) * 0.88) * smoothstep(0, min(0.10, half * 0.4), (1 - np.abs(py)) * half)
        c = c * (1 - cover[..., None]) + panel * cover[..., None]
    return to_srgb(c)


def placeholder(size=512):
    """Clear glass with only a faint dusk inside: shown, with a visible label, while a product has no real screenshot."""
    g = np.linspace(0, 1, size, dtype=np.float32)[:, None]
    flat = np.stack([34 - 12 * g, 38 - 16 * g, 50 - 16 * g], -1)
    return np.repeat(flat, size, 1).astype(np.uint8)


def sha(b):
    return hashlib.sha256(b).hexdigest()


def load():
    return json.loads((LIB / "library.json").read_text(encoding="utf-8"))


def hero_of(page, override):
    """The reviewed hero asset of a page if it has it, else its first gallery image; never the cover."""
    want = (override or {}).get("asset")
    for g in page.get("gallery", []):
        if g["assetId"] == want or g.get("id") == want:
            return page["assets"][g["assetId"]]
    return page["assets"][page["gallery"][0]["assetId"]] if page.get("gallery") else None


def key_of(source_sha, focal, inset, gain):
    return sha(f"{source_sha}|{focal[0]:.4f},{focal[1]:.4f}|{int(bool(inset))}|{gain:.2f}|{RECIPE}".encode())[:16]


def sources(lib):
    """id -> (bytes, focal, inset, gain) for everything that has a real screenshot, and the ids that do not."""
    out, missing = {}, []
    for pid in lib["groups"]:
        page = json.loads((PAGES / f"{pid}.json").read_text(encoding="utf-8"))
        o = lib.get("heroes", {}).get(pid, {})
        a = hero_of(page, o)
        if a is None:
            f = o.get("file")
            if f is None:
                missing.append(pid)
                continue
            data = (LIB / "media" / f).read_bytes()
        else:
            data = (PAGES / "assets" / a["path"]).read_bytes()
            assert sha(data) == a["sha256"], f"{pid}: {a['path']} differs from its page"
        out[pid] = (data, o.get("focal", [0.5, 0.5]), o.get("inset", False), o.get("gain", 1.0))
    for t in lib["tools"]:
        out[t["id"]] = ((LIB / "media" / t["hero"]["file"]).read_bytes(), t["hero"].get("focal", [0.5, 0.5]), t["hero"].get("inset", False), t["hero"].get("gain", 1.0))
    return out, missing


def encode(tex):
    b = io.BytesIO()
    Image.fromarray(tex).save(b, "JPEG", quality=90, subsampling=0, optimize=True)
    return b.getvalue()


def bake_files(name, data, focal, inset, gain, folder):
    """Writes the immutable, content-keyed textures and returns their index entry."""
    src = sha(data)
    key = key_of(src, focal, inset, gain)
    entry = {"source": src, "key": key, "files": {}}
    big = None
    for s in SIZES:
        f = folder / f"{name}-{key}-{s}.jpg"
        if not f.exists():
            if big is None:
                big = screen(np.asarray(Image.open(io.BytesIO(data)).convert("RGB")), focal, inset, gain, SIZES[0])
            t = big if s == SIZES[0] else np.asarray(Image.fromarray(big).resize((s, s), Image.BOX))
            f.write_bytes(encode(t))
        b = f.read_bytes()
        entry["files"][str(s)] = {"path": f.name, "sha256": sha(b), "size": len(b)}
    return entry


def build():
    lib = load()
    ART.mkdir(parents=True, exist_ok=True)
    src, missing = sources(lib)
    index = {"schema": 1, "recipe": RECIPE, "orbs": {}, "missing": sorted(missing), "media": {}}
    with concurrent.futures.ProcessPoolExecutor() as pool:
        jobs = {i: pool.submit(bake_files, i, *src[i], ART) for i in sorted(src)}
        for i, j in jobs.items():
            index["orbs"][i] = j.result()
    ph = encode(placeholder())
    small = encode(placeholder(256))
    files = {}
    for s, b in ((512, ph), (256, small)):
        n = f"placeholder-r{RECIPE}-{s}.jpg"
        (ART / n).write_bytes(b)
        files[str(s)] = {"path": n, "sha256": sha(b), "size": len(b)}
    index["placeholder"] = {"source": "", "key": f"placeholder-r{RECIPE}", "files": files}
    for f in sorted((LIB / "media").rglob("*.jpg")):
        b = f.read_bytes()
        w, h = Image.open(io.BytesIO(b)).size
        index["media"][f.relative_to(LIB / "media").as_posix()] = {"sha256": sha(b), "size": len(b), "width": w, "height": h}
    keep = {x["path"] for e in [*index["orbs"].values(), index["placeholder"]] for x in e["files"].values()}
    for f in ART.glob("*.jpg"):
        if f.name not in keep:
            f.unlink()
    (ART / "index.json").write_text(json.dumps(index, indent=1) + "\n", encoding="utf-8")
    print(f"{len(index['orbs'])} orbs, missing: {', '.join(missing) or 'none'}, {sum(f.stat().st_size for f in ART.glob('*.jpg')) // 1024} KiB")


def check():
    """Structure, coverage, provenance and freshness. Returns the problems."""
    from urllib.parse import urlsplit
    lib, bad = load(), []
    index = json.loads((ART / "index.json").read_text(encoding="utf-8"))
    sections = {s["id"] for s in lib["sections"]}
    registered = {p["productId"] for p in json.loads((ROOT / "catalog" / "sources.json").read_text(encoding="utf-8"))["products"]}
    bad += [f"{p}: registered in catalog/sources.json but not grouped" for p in sorted(registered - set(lib["groups"]))]
    bad += [f"{p}: grouped but not registered" for p in sorted(set(lib["groups"]) - registered)]
    bad += [f"{p}: unknown group {g}" for p, g in lib["groups"].items() if g not in sections]
    ids = [t["id"] for t in lib["tools"]]
    bad += [f"{i}: duplicate tool" for i in {i for i in ids if ids.count(i) > 1}]
    for t in lib["tools"]:
        if not t["id"].startswith("tool.") or t["section"] not in sections:
            bad.append(f"{t['id']}: bad id or section")
        for f in [t["hero"]["file"], *(g["file"] for g in t["gallery"])]:
            if ".." in f or f.startswith("/") or "\\" in f or not (LIB / "media" / f).is_file():
                bad.append(f"{t['id']}: unsafe or missing media {f}")
        if t["destination"] is not None:
            u = urlsplit(t["destination"])
            if u.scheme != "https" or u.username or u.password or u.port or u.query or u.fragment or not u.hostname or u.geturl() != t["destination"]:
                bad.append(f"{t['id']}: destination is not a plain https address")
    glass = json.loads((LIB / "glass" / "glass.json").read_text(encoding="utf-8"))
    if glass["shader"] != sha((LIB / "glass" / "orb.frag").read_bytes()) or glass["cast"] != sha((LIB / "glass" / "cast.frag").read_bytes()):
        bad.append("the desktop glass layers are older than the shaders: run node library/glass/bake.js")
    for n, h in glass["files"].items():
        if sha((LIB / "glass" / n).read_bytes()) != h:
            bad.append(f"{n}: altered")
    if index["recipe"] != RECIPE:
        bad.append("library/art was built with another recipe: run python library/orbs.py")
    src, missing = sources(lib)
    if sorted(missing) != index["missing"]:
        bad.append("library/art: list of products without art is stale")
    for i, (data, *how) in src.items():
        e = index["orbs"].get(i)
        if e is None or e["key"] != key_of(sha(data), *how):
            bad.append(f"{i}: art is stale: run python library/orbs.py")
    for e in [*index["orbs"].values(), index["placeholder"]]:
        for x in e["files"].values():
            f = ART / x["path"]
            if not f.is_file() or sha(f.read_bytes()) != x["sha256"]:
                bad.append(f"{x['path']}: missing or altered")
    for p, m in index["media"].items():
        f = LIB / "media" / p
        if not f.is_file() or sha(f.read_bytes()) != m["sha256"]:
            bad.append(f"media {p}: missing or altered")
    return bad


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    if ap.parse_args().check:
        problems = check()
        print("\n".join(problems) or "library: complete and current")
        sys.exit(1 if problems else 0)
    build()
