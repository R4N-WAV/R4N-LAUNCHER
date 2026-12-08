#!/usr/bin/env python3
"""A release published without r4n-manifest.json (Cry v1.6.0, a GitHub pre-release carrying only its setup) is
listed by the catalog builder after verifying it from its installer; other manifest-less releases are reported,
never skipped in silence. Builds a real NSIS installer with Cry's own installer script (needs makensis and 7z).

usage: python3 catalog/tests/test_without_manifest.py <cry installer dir: cry.nsi, cry.ico, welcome.bmp, header.bmp> [out-feed.json]
"""
import hashlib, json, subprocess, sys, tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "catalog"))
import build_feed as bf  # noqa: E402


class FakeGitHub:
    def __init__(self, releases, blobs):
        self.releases, self.blobs, self.calls, self.downloads = releases, blobs, 0, 0

    def release_assets(self, repo):
        return self.releases.get(repo, [])

    def public_repos_with_topic(self, owner, topic):
        return []

    def get_json(self, path):
        raise AssertionError(f"unexpected API call {path}")

    def download(self, url, limit):
        self.downloads += 1
        return self.blobs[url]


def main():
    nsis_dir = Path(sys.argv[1])
    with tempfile.TemporaryDirectory() as tmp:
        tmp = Path(tmp)
        b = tmp / "bundle" / "Cry.vst3"
        (b / "Contents" / "x86_64-win").mkdir(parents=True)
        (b / "Contents" / "Resources").mkdir(parents=True)
        (b / "Contents" / "x86_64-win" / "Cry.vst3").write_bytes(b"cry 1.6.0 binary")
        (b / "Contents" / "Resources" / "bg_cobalt.png").write_bytes(b"png")
        for f in ("cry.nsi", "cry.ico", "welcome.bmp", "header.bmp"):
            (tmp / f).write_bytes((nsis_dir / f).read_bytes())
        subprocess.run(["makensis", "-V1", "-DVERSION=1.6.0", f"-DBUNDLE={b}", "cry.nsi"], cwd=tmp, check=True)
        exe = (tmp / "Cry-v1.6.0-Windows-x64-Setup.exe").read_bytes()

    url = "https://github.com/R4N-WAV/cry-vst/releases/download/v1.6.0/Cry-v1.6.0-Windows-x64-Setup.exe"
    commit = "e277d1fa4d170630c22c452a085c3efee6692587"
    rel = {"tag_name": "v1.6.0", "draft": False, "prerelease": True, "target_commitish": commit, "published_at": "2026-12-07T20:10:00Z",
           "html_url": "https://github.com/R4N-WAV/cry-vst/releases/tag/v1.6.0", "body": "Pre-release: FL Studio checks and listening are pending.",
           "assets": [{"id": 4242, "name": "Cry-v1.6.0-Windows-x64-Setup.exe", "size": len(exe), "updated_at": "2026-12-07T20:10:00Z", "browser_download_url": url}]}
    moving = {"tag_name": "latest", "draft": False, "prerelease": False, "assets": [{"id": 1, "name": "Old.exe", "size": 1, "updated_at": "x", "browser_download_url": "u"}]}
    sources = json.loads((ROOT / "catalog" / "sources.json").read_text(encoding="utf-8"))
    xbass_bare = {"tag_name": "v9.9.9", "draft": False, "prerelease": False, "assets": []}
    gh = FakeGitHub({"R4N-WAV/cry-vst": [rel, moving], "R4N-WAV/xbass": [xbass_bare]}, {url: exe})

    problems = []
    found = bf.collect(gh, sources, {}, problems, log=lambda *_: None)
    feed = bf.build_feed(found, sources, "https://raw.githubusercontent.com/R4N-WAV/R4N-LAUNCHER/" + "0" * 40, ROOT, problems)
    cry = next(p for p in feed["products"] if p["productId"] == "r4n.cry")
    r = cry["releases"][0]
    assert r["version"] == "1.6.0" and r["channel"] == "beta", r
    assert r["installer"]["sha256"] == hashlib.sha256(exe).hexdigest()
    assert r["installer"]["url"] == url and r["installer"]["family"] == "nsis" and r["installer"]["uninstallKey"] == "Cry"
    assert {f["path"] for f in r["files"]} == {"Cry.vst3/Contents/x86_64-win/Cry.vst3", "Cry.vst3/Contents/Resources/bg_cobalt.png"}, r["files"]
    assert r["sourceCommit"] == commit and r["buildId"].startswith("r4n.cry@1.6.0+e277d1fa4d17.")
    assert "manifestOrigin" in r
    assert any("xbass@v9.9.9: published without r4n-manifest.json" in p for p in feed["problems"]), feed["problems"]
    assert not any("@latest" in p for p in feed["problems"])
    assert gh.downloads == 1

    # the next run reuses what it verified (same asset id, size and upload time): no second download
    prev = {"products": feed["products"]}
    prev_files = {}
    for p in prev["products"]:
        for x in p["releases"]:
            i = x["installer"]
            if x.get("manifestOrigin"):
                prev_files[f"{i['assetId']}:{i['size']}:{i['updatedAt']}"] = (i["sha256"], x["files"])
    gh2 = FakeGitHub({"R4N-WAV/cry-vst": [rel]}, {url: exe})
    cache = {f"{x['installer']['assetId']}:{x['installer']['size']}:{x['installer']['updatedAt']}": x["installer"]["sha256"] for p in prev["products"] for x in p["releases"]}
    again = bf.collect(gh2, sources, cache, [], log=lambda *_: None, prev_files=prev_files)
    assert gh2.downloads == 0 and again["releases"]["r4n.cry"][0]["files"] == r["files"]

    if len(sys.argv) > 2:
        feed.update({"sequence": 99, "generatedUtc": "2026-12-08T00:00:00Z", "expiresUtc": "2027-01-07T00:00:00Z"})
        Path(sys.argv[2]).write_text(json.dumps(feed), encoding="utf-8")
    print("ok: Cry 1.6.0 (pre-release, no manifest) listed from its installer; other manifest-less releases reported")


if __name__ == "__main__":
    main()
