#!/usr/bin/env python3
"""MQ-5 (r4n.mq5, R4N-WAV/MQ-5) is an approved product: the catalog lists its releases (v0.1.0 carries only its NSIS
setup, which the catalog verifies with the publisher kit: sources.json "withoutManifest"; later ones may carry
r4n-manifest.json), with its logo-led cover as the card art; while it has no release it is simply not listed and
nothing is reported. Its cover exists, is a 1200 px square and is built by make_covers.py; its page describes v0.2.0-beta.1 (its first release with an editor, published with
r4n-manifest.json).

usage: python3 catalog/tests/test_mq5_listed.py   (no network: the GitHub API is faked)
"""
import hashlib, json, sys
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "catalog"))
sys.path.insert(0, str(ROOT / "catalog" / "tools"))
import build_feed as bf  # noqa: E402
import make_covers  # noqa: E402

ART_BASE = "https://raw.githubusercontent.com/R4N-WAV/R4N-LAUNCHER/" + "0" * 40


class FakeGitHub:
    def __init__(self, releases, blobs):
        self.releases, self.blobs = releases, blobs

    def release_assets(self, repo):
        return self.releases.get(repo, [])

    def public_repos_with_topic(self, owner, topic):
        return []

    def download(self, url, limit):
        return self.blobs[url]


def run(gh, sources):
    problems = []
    found = bf.collect(gh, sources, {}, problems, log=lambda *_: None)
    return bf.build_feed(found, sources, ART_BASE, ROOT, problems)


def main():
    sources = json.loads((ROOT / "catalog" / "sources.json").read_text(encoding="utf-8"))
    entry = next(p for p in sources["products"] if p["productId"] == "r4n.mq5")
    assert entry["repo"] == "R4N-WAV/MQ-5" and entry["displayName"] == "MQ-5", entry
    assert bf.PRODUCT_ID.match(entry["productId"])
    wm = entry["withoutManifest"]      # from MQ-5's installer/mq5_installer.nsi at v0.1.0
    assert (wm["family"], wm["uninstallKey"], wm["bundle"]) == ("nsis", "R4N MQ-5", "MQ-5.vst3"), wm
    assert bf.UNINSTALL_KEY.match(wm["uninstallKey"]) and bf.BUNDLE.match(wm["bundle"])
    page = json.loads((ROOT / "catalog" / "presentation" / "r4n.mq5.json").read_text(encoding="utf-8"))
    assert page["version"] == "0.2.0-beta.1" and page["releaseId"] == "r4n.mq5@0.2.0-beta.1+cc682f7c79b0.934d263f8eb0"
    assert page["brand"]["revision"] == page["assets"]["cover"]["brandRevision"] == "mq5-2026-12b"
    assert all(g["verifiedRelease"] == "0.2.0-beta.1" for g in page["gallery"]) and page["gallery"]
    assert page["assets"]["cover"]["sha256"] == hashlib.sha256((ROOT / entry["artwork"]).read_bytes()).hexdigest()

    # the cover: built by make_covers.py, a 1200 px square, and the card art the catalog points at
    assert "r4n.mq5" in make_covers.PRODUCTS
    cover = ROOT / entry["artwork"]
    assert cover == ROOT / "catalog" / "presentation" / "assets" / "r4n.mq5" / "cover.jpg"
    assert Image.open(cover).size == (1200, 1200)
    assert cover.stat().st_size <= bf.LIMITS["artwork"]

    # no release yet: not listed, nothing reported
    feed = run(FakeGitHub({}, {}), sources)
    assert all(p["productId"] != "r4n.mq5" for p in feed["products"])
    assert not any("MQ-5" in x or "mq5" in x for x in feed["problems"]), feed["problems"]

    # a release published with the R4N kit: listed with its cover
    setup = b"MQ-5 0.1.0 setup"
    dll = b"MQ-5 0.1.0 binary"
    url = "https://github.com/R4N-WAV/MQ-5/releases/download/v0.1.0/MQ-5-v0.1.0-Windows-x64-Setup.exe"
    murl = "https://github.com/R4N-WAV/MQ-5/releases/download/v0.1.0/r4n-manifest.json"
    commit = "1" * 40
    manifest = {
        "schema": 1, "productId": "r4n.mq5", "displayName": "MQ-5", "version": "0.1.0", "channel": "stable",
        "description": "Five-band dynamic EQ.", "category": "Fx|EQ", "platform": "win-x64", "method": "installer",
        "sourceCommit": commit, "buildId": f"r4n.mq5@0.1.0+{commit[:12]}.000000000000",
        "installer": {"name": "MQ-5-v0.1.0-Windows-x64-Setup.exe", "sha256": hashlib.sha256(setup).hexdigest(), "size": len(setup),
                      "family": "inno", "uninstallKey": "{C81D6B2B-3580-4301-B1F2-15EBB9BF5C93}_is1", "scope": "machine"},
        "bundle": {"name": "MQ-5.vst3", "root": "vst3"},
        "files": [{"root": "vst3", "path": "MQ-5.vst3/Contents/x86_64-win/MQ-5.vst3", "sha256": hashlib.sha256(dll).hexdigest(), "size": len(dll)}],
    }
    raw = json.dumps(manifest).encode()
    rel = {"tag_name": "v0.1.0", "draft": False, "prerelease": False, "published_at": "2026-12-10T12:00:00Z",
           "html_url": "https://github.com/R4N-WAV/MQ-5/releases/tag/v0.1.0", "body": "",
           "assets": [{"id": 1, "name": "r4n-manifest.json", "size": len(raw), "updated_at": "t", "browser_download_url": murl},
                      {"id": 2, "name": manifest["installer"]["name"], "size": len(setup), "updated_at": "t", "browser_download_url": url}]}
    feed = run(FakeGitHub({"R4N-WAV/MQ-5": [rel]}, {murl: raw, url: setup}), sources)
    assert not feed["problems"], feed["problems"]
    p = next(p for p in feed["products"] if p["productId"] == "r4n.mq5")
    assert p["displayName"] == "MQ-5" and p["sourceRepo"] == "R4N-WAV/MQ-5"
    assert [r["version"] for r in p["releases"]] == ["0.1.0"]
    data = cover.read_bytes()
    assert p["artwork"] == {"url": f"{ART_BASE}/catalog/presentation/assets/r4n.mq5/cover.jpg",
                            "sha256": hashlib.sha256(data).hexdigest(), "size": len(data)}, p["artwork"]
    print("ok: MQ-5 is listed once published, with its cover; not listed (and not reported) before")


if __name__ == "__main__":
    main()
