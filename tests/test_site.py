#!/usr/bin/env python3
"""The phone site build: python3 -m unittest tests/test_site.py"""
import copy, hashlib, io, json, pathlib, re, sys, tempfile, unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "library"))
import build_site as B
from PIL import Image


def png(colour=(200, 40, 40), size=(320, 200), kind="PNG"):
    b = io.BytesIO(); Image.new("RGB", size, colour).save(b, kind); return b.getvalue()


def asset(data, **over):
    return {"path": f"https://raw.githubusercontent.com/R4N-WAV/R4N-LAUNCHER/{'a' * 40}/catalog/presentation/assets/r4n.cry/x.png", "sha256": hashlib.sha256(data).hexdigest(), "size": len(data), "type": "image/png"} | over


def feed(a, pid="r4n.cry"):
    return {"products": [{"productId": pid, "presentation": {"gallery": [{"id": "x", "assetId": "x"}], "assets": {"x": a}}}]}


class Site(unittest.TestCase):
    def test_checks_before_decoding(self):
        d = png()
        self.assertEqual(B.checked(asset(d), lambda u, n: d), d)
        for a in (asset(d, sha256="0" * 64), asset(d, size=len(d) - 1), asset(d, type="image/svg+xml"), asset(d, type="image/jpeg"),
                  asset(d, path="https://raw.githubusercontent.com/R4N-WAV/R4N-LAUNCHER/main/catalog/presentation/assets/x.png"),
                  asset(d, path="https://raw.githubusercontent.com.evil.example/x.png"),
                  asset(d, path=asset(d)["path"].replace("r4n.cry/", "../../../"))):
            with self.assertRaises(ValueError): B.checked(a, lambda u, n: d)

    def test_a_new_screenshot_and_a_failing_one(self):
        lib, index = B.orbs.load(), json.loads((B.orbs.ART / "index.json").read_text())
        with tempfile.TemporaryDirectory() as t:
            d = png()
            got, _ = B.from_feed(feed(asset(d)), lib, index, pathlib.Path(t), lambda u, n: d)
            self.assertEqual(got["r4n.cry"]["source"], hashlib.sha256(d).hexdigest())
            self.assertTrue((pathlib.Path(t) / got["r4n.cry"]["files"]["256"]["path"]).is_file())
            got, said = B.from_feed(feed(asset(d)), lib, index, pathlib.Path(t), lambda u, n: b"altered")
            self.assertEqual(got, {}); self.assertIn("packaged picture kept", said[0])
            same = feed(asset(d, sha256=index["orbs"]["r4n.cry"]["source"]))
            self.assertEqual(B.from_feed(same, lib, index, pathlib.Path(t), None), ({}, []))

    def test_the_built_site(self):
        with tempfile.TemporaryDirectory() as t:
            out = pathlib.Path(t, "site"); f = feed(asset(png())); before = copy.deepcopy(f)
            ident = B.build(out, f, lambda u, n: png())
            self.assertEqual(f, before)
            page, worker = (out / "index.html").read_text(), (out / "sw.js").read_text()
            self.assertIn(f"v/{ident}/app.js", page); self.assertNotIn("FILES = []", worker)
            for name in ("FILES", "LATER"):
                for p in json.loads(re.search(rf"{name} = (\[.*?\])", worker)[1]):
                    self.assertTrue((out / ("index.html" if p == "./" else p)).is_file(), p)
            self.assertEqual(B.build(pathlib.Path(t, "again")), ident)                       # same input, same id
            text = "".join(p.read_text(encoding="utf-8") for p in out.rglob("*") if p.suffix in (".js", ".html", ".json", ".webmanifest"))
            hosts = {h.lower() for h in re.findall(r"https?://([A-Za-z0-9.-]+)", text)}
            self.assertLessEqual(hosts, {"r4n-wav.github.io", "github.com", "raw.githubusercontent.com", "www.w3.org", "fonts.googleapis.com", "fonts.gstatic.com"})   # no private address
            self.assertNotIn("workers.dev", text)


if __name__ == "__main__":
    unittest.main()
