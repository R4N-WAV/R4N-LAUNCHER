#!/usr/bin/env python3
"""The Library's pictures (library/stage): makes them from rendered frames, and checks the ones in the repository.

  library/stage.py build --renders DIR [--only id,id]   needs numpy and Pillow; library/stage/source/README.md says
                                                        what DIR holds and how it is rendered
  library/stage.py phone --renders DIR [--only id,id]   the same pictures upright, for the phone (library/stage/phone); needs ffmpeg
  library/stage.py --check                              standard library only: every entry has its files, with the digests
                                                        and sizes in index.json, and every product and application has one

A picture is a still (1920 x 1200 JPEG) and a short film (1280 x 800 JPEG pictures in one file, see StageFilm) that
starts in the dark and comes to rest exactly on the still, so that the program can change to the still without a jump.

On the phone a page is first `start` (590 x 840, small enough to be stored with the page), which is the film's very first
picture; the film is H.264 without sound, which the phone decodes in hardware, tagged with the pictures' own colours; it
ends on `still` (1180 x 1680, one picture pixel per screen pixel). File names carry the digest and never change."""
import argparse, base64, hashlib, io, json, pathlib, struct, subprocess, sys, tempfile

HERE = pathlib.Path(__file__).resolve().parent
STAGE = HERE / "stage"
# id: (render key, the moment of the still in seconds, the dark the words stand on)
PICTURES = {
    "r4n.anbu": ("anbu", 0.62, (30, 3, 4)), "r4n.mq5": ("mq5", 1.25, (6, 7, 10)), "r4n.neethi": ("neethi", 1.5, (6, 2, 4)),
    "r4n.isai": ("isai", 1.5, (26, 13, 8)), "r4n.thudi": ("thudi", 1.86, (4, 4, 6)), "r4n.x": ("x", 0.72, (16, 9, 6)),
    "r4n.cry": ("cry", 1.3, (3, 14, 56)), "r4n.ih1": ("ih1", 2.0, (4, 4, 9)), "r4n.kural": ("kural", 1.5, (14, 40, 52)),
    "r4n.ninaivu": ("ninaivu", 2.05, (30, 50, 31)), "r4n.ringo": ("ringo", 1.62, (40, 37, 33)), "r4n.atelier": ("atelier", 1.7, (38, 28, 18)),
    "tool.audio-gallery": ("gallery", 1.95, (5, 5, 6)), "tool.arai": ("arai", 1.85, (8, 4, 6)), "tool.sample": ("sample", 1.62, (12, 12, 13)),
}
FPS, REST = 24, 0.5


def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()


def glow(im):
    """Light spilling round bright things and a soft fall-off to the edges, the same at every size."""
    import numpy as np
    from PIL import Image, ImageFilter
    a = np.asarray(im.convert("RGB"), np.float32) / 255
    W, H = im.size
    light = a * np.clip((a.max(2, keepdims=True) - .72) / .28, 0, 1) ** 1.5
    small = Image.fromarray((light * 255).astype(np.uint8)).resize((W // 4, H // 4), Image.BOX)
    spill = sum(np.asarray(small.filter(ImageFilter.GaussianBlur(r * W / 1280 / 4)).resize((W, H), Image.BICUBIC), np.float32) / 255 * w
                for r, w in ((10, .5), (36, .32), (110, .35)))
    a = 1 - (1 - a) * (1 - np.clip(spill * .34, 0, 1))
    y, x = np.mgrid[0:H, 0:W]
    a *= 1 - .38 * np.clip(np.hypot((x / W - .5) * 1.1, y / H - .5)[..., None] - .30, 0, 1) ** 1.4
    return np.clip(a, 0, 1)


def moments(still):
    """The film's clock: real time, then the last half second takes a second and comes to a halt."""
    t, out = 0.0, []
    start = max(0.0, still - REST)
    while t < start:
        out.append(t)
        t += 1 / FPS
    n = round((still - start) * 2 * FPS)
    out += [start + (still - start) * (1 - (1 - i / n) ** 2) for i in range(n + 1)]
    return out


def build(renders, only):
    import numpy as np
    from PIL import Image
    STAGE.mkdir(exist_ok=True)
    f = STAGE / "index.json"
    index = json.loads(f.read_text(encoding="utf-8")) if f.exists() else {"schema": 1, "pictures": {}}
    for pid, (key, at, tint) in PICTURES.items():
        if only and pid not in only:
            continue
        still = STAGE / f"{pid}.jpg"
        Image.fromarray((glow(Image.open(renders / "ship" / f"{key}.png")) * 255 + .5).astype(np.uint8)).save(still, quality=90, subsampling=0, optimize=True, progressive=True)
        frames = renders / "frames" / key
        last = int(at * FPS)
        cache = {}

        def frame(i):
            i = min(i, last)
            if i not in cache:
                cache.clear() if len(cache) > 3 else None
                cache[i] = glow(Image.open(frames / f"{i:03d}.png").resize((1280, 800), Image.LANCZOS))
            return cache[i]
        rest = np.asarray(Image.open(still).convert("RGB").resize((1280, 800), Image.LANCZOS), np.float32) / 255
        ts = moments(at)
        with tempfile.TemporaryDirectory() as d:
            for n, t in enumerate(ts):
                x = min(t * FPS, last)
                i, q = int(x), x - int(x)
                a = frame(i) if q < .01 else frame(i) * (1 - q) + frame(i + 1) * q
                a = a * min(1, (n + 1) / 8)                                       # out of the dark
                near = max(0.0, 1 - (len(ts) - 1 - n) / 10)                       # and onto the sharp still
                a = a * (1 - near) + rest * near
                Image.fromarray((np.clip(a, 0, 1) * 255 + .5).astype(np.uint8)).save(f"{d}/{n:04d}.jpg", quality=64, optimize=True)
            pictures = [open(f"{d}/{n:04d}.jpg", "rb").read() for n in range(len(ts))]
        film = STAGE / f"{pid}.film"
        film.write_bytes(b"4FLM" + struct.pack("<4H", 1280, 800, FPS, len(pictures)) + struct.pack(f"<{len(pictures)}I", *map(len, pictures)) + b"".join(pictures))
        w, h = Image.open(still).size
        index["pictures"][pid] = {"still": still.name, "stillSha256": sha(still), "width": w, "height": h, "film": film.name, "filmBytes": film.stat().st_size,
                                  "filmSha256": sha(film), "tint": list(tint)}
        print(pid, still.stat().st_size // 1024, "KiB still,", film.stat().st_size // 1024, "KiB film,", len(ts), "frames", flush=True)
    index["pictures"] = dict(sorted(index["pictures"].items()))
    f.write_text(json.dumps(index, indent=1) + "\n", encoding="utf-8")


def phone(renders, only):
    import numpy as np
    from PIL import Image
    out = STAGE / "phone"
    out.mkdir(parents=True, exist_ok=True)
    f = STAGE / "phone.json"
    index = json.loads(f.read_text(encoding="utf-8")) if f.exists() else {"schema": 1, "pictures": {}}
    to8 = lambda a: Image.fromarray((np.clip(a, 0, 1) * 255 + .5).astype(np.uint8))

    def keep(pid, kind, ext, data):
        for old in out.glob(f"{pid}-{kind}-*"):
            old.unlink()
        name = f"{pid}-{kind}-{hashlib.sha256(data).hexdigest()[:12]}.{ext}"
        (out / name).write_bytes(data)
        return {"file": name, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()}

    def jpeg(im, q, **o):
        b = io.BytesIO()
        im.save(b, "JPEG", quality=q, optimize=True, **o)
        return b.getvalue()
    for pid, (key, at, tint) in PICTURES.items():
        if only and pid not in only:
            continue
        frames, last = renders / "phone" / key, int(at * FPS)
        still = to8(glow(Image.open(renders / "shipp" / f"{key}.png")))
        W, H = still.size
        w, h = 708, 1008
        got = {}

        def frame(i):
            i = min(i, last)
            if i not in got:
                if len(got) > 3:
                    got.clear()
                got[i] = glow(Image.open(frames / f"{i:03d}.png").convert("RGB").resize((w, h), Image.LANCZOS))
            return got[i]
        rest, ts = np.asarray(still.resize((w, h), Image.LANCZOS), np.float32) / 255, moments(at)
        with tempfile.TemporaryDirectory() as d:
            for n, t in enumerate(ts):
                x = min(t * FPS, last)
                i, q = int(x), x - int(x)
                a = frame(i) if q < .01 else frame(i) * (1 - q) + frame(i + 1) * q
                near = max(0.0, 1 - (len(ts) - 1 - n) / 10)
                to8(a * (1 - near) + rest * near).save(f"{d}/{n:04d}.png", compress_level=1)
            subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-framerate", str(FPS), "-i", f"{d}/%04d.png", "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p",
                            "-c:v", "libx264", "-preset", "veryslow", "-crf", "22", "-profile:v", "high", "-level", "4.0", "-bf", "2", "-an", "-colorspace", "bt709",
                            "-color_primaries", "bt709", "-color_trc", "iec61966-2-1", "-color_range", "tv", "-movflags", "+faststart", "-map_metadata", "-1", f"{d}/f.mp4"], check=True)
            film = pathlib.Path(d, "f.mp4").read_bytes()
        first = to8(frame(0))
        e = {"start": keep(pid, "start", "jpg", jpeg(first.resize((590, 840), Image.LANCZOS), 72)), "still": keep(pid, "still", "jpg", jpeg(still, 84, progressive=True)),
             "film": keep(pid, "film", "mp4", film), "width": W, "height": H, "tint": list(tint),
             "tiny": "data:image/jpeg;base64," + base64.b64encode(jpeg(first.resize((14, 20), Image.LANCZOS), 40)).decode()}
        index["pictures"][pid] = e
        print(pid, *(f"{k} {e[k]['bytes'] // 1024} KiB" for k in ("start", "still", "film")), len(ts), "frames", flush=True)
    index["pictures"] = dict(sorted(index["pictures"].items()))
    f.write_text(json.dumps(index, indent=1) + "\n", encoding="utf-8")


def check():
    index = json.loads((STAGE / "index.json").read_text(encoding="utf-8"))["pictures"]
    lib = json.loads((HERE / "library.json").read_text(encoding="utf-8"))
    bad = [f"{i}: no picture" for i in [*lib["groups"], *(t["id"] for t in lib["tools"])] if i not in index]
    named = {"index.json", "phone.json"}
    for i, p in index.items():
        for name, want in ((p["still"], p["stillSha256"]), (p["film"], p["filmSha256"])):
            named.add(name)
            f = STAGE / name
            if not f.is_file() or sha(f) != want:
                bad.append(f"{i}: {name} is missing or differs from index.json")
        if (STAGE / p["film"]).is_file() and (STAGE / p["film"]).stat().st_size != p["filmBytes"]:
            bad.append(f"{i}: the film's size differs from index.json")
    bad += [f"{f.name}: not in index.json" for f in STAGE.iterdir() if f.is_file() and f.name not in named]
    upright = json.loads((STAGE / "phone.json").read_text(encoding="utf-8"))["pictures"]
    bad += [f"phone: {i} has no picture" for i in index if i not in upright]
    files = {e[k]["file"]: e[k] for e in upright.values() for k in ("start", "still", "film")}
    for n, e in files.items():
        f = STAGE / "phone" / n
        if not f.is_file() or f.stat().st_size != e["bytes"] or sha(f) != e["sha256"] or e["sha256"][:12] not in n:
            bad.append(f"phone: {n} is missing or differs from phone.json")
    bad += [f"phone/{f.name}: not in phone.json" for f in (STAGE / "phone").iterdir() if f.name not in files]
    # what a phone fetches before the first page stands complete stays small
    bad += [f"phone: {e[k]['file']} is {e[k]['bytes'] // 1024} KiB, more than {most}" for e in upright.values() for k, most in (("start", 70), ("still", 520), ("film", 1400)) if e[k]["bytes"] > most * 1024]
    print("\n".join(bad) or f"{len(index)} pictures for the desktop and {len(upright)} for the phone, all as described")
    return 1 if bad else 0


if __name__ == "__main__":
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("what", nargs="?", choices=["build", "phone"])
    a.add_argument("--check", action="store_true")
    a.add_argument("--renders", type=pathlib.Path)
    a.add_argument("--only", default="")
    a = a.parse_args()
    if a.what == "build":
        build(a.renders, set(filter(None, a.only.split(","))))
        sys.exit(0)
    if a.what == "phone":
        phone(a.renders, set(filter(None, a.only.split(","))))
        sys.exit(0)
    sys.exit(check())
