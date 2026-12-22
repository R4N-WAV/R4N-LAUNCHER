#!/usr/bin/env python3
"""The release selector (ci/release.py): python3 -m unittest tests/test_release.py"""
import json, pathlib, re, shutil, subprocess, sys, tempfile, unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "ci"))
import release as R

BETA, STABLE = {"version": "2.0.0-beta.1", "fileVersion": "2.0.0.1"}, {"version": "2.0.0", "fileVersion": "2.0.0.9"}


def props(r):
    return f"<Version>{r['version']}</Version><AssemblyVersion>2.0.0.0</AssemblyVersion><FileVersion>{r['fileVersion']}</FileVersion>"


class Fake:
    def __init__(self, tags=(), refs=0, corrupt=False):
        self.tags, self.refs, self.corrupt, self.calls, self.file = tags, refs, corrupt, [], None

    def __call__(self, *a):
        self.calls.append(a)
        if a[:2] == ("release", "list"): return json.dumps([{"tagName": t, "isDraft": False} for t in self.tags])
        if a[0] == "api": return f"{self.refs}\n"
        if a[:2] == ("release", "create"): self.file = a[-1]
        if a[:2] == ("release", "download"):
            to = pathlib.Path(a[a.index("--dir") + 1], pathlib.Path(self.file).name)
            to.write_bytes(b"x" if self.corrupt else pathlib.Path(self.file).read_bytes())
        return ""


class Release(unittest.TestCase):
    def setUp(self):
        self.d = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.d)

    def exe(self, name): (self.d / name).write_bytes(name.encode()); return name

    def test_beta_is_never_latest(self):
        self.exe("4-Audio-Launcher-2.0.0-beta.1-Windows-x64-Setup.exe")
        p = R.plan(BETA, self.d, props(BETA))
        self.assertEqual((p["tag"], p["prerelease"], p["latest"]), ("launcher-v2.0.0-beta.1", True, False))
        gh = Fake(["launcher-v1.2.1"])
        self.assertEqual(R.publish(p, "o/r", "abc", gh), "published launcher-v2.0.0-beta.1")
        writes = [c for c in gh.calls if c[:2] in (("release", "create"), ("release", "edit"))]
        self.assertEqual(len(writes), 2)
        for c in writes:
            self.assertIn("--prerelease=true", c); self.assertIn("--latest=false", c)
        self.assertIn("--draft", writes[0]); self.assertIn("--draft=false", writes[1])

    def test_stable_is_latest(self):
        self.exe("4-Audio-Launcher-2.0.0-Windows-x64-Setup.exe")
        p = R.plan(STABLE, self.d, props(STABLE))
        self.assertEqual(R.flags(p), ["--prerelease=false", "--latest=true"])

    def test_exactly_the_expected_setup(self):
        with self.assertRaises(R.Refused): R.plan(BETA, self.d, props(BETA))                 # none
        self.exe("4-Audio-Launcher-2.0.0-Windows-x64-Setup.exe")
        with self.assertRaises(R.Refused): R.plan(BETA, self.d, props(BETA))                 # another version
        self.exe("4-Audio-Launcher-2.0.0-beta.1-Windows-x64-Setup.exe")
        with self.assertRaises(R.Refused): R.plan(BETA, self.d, props(BETA))                 # one too many

    def test_versions_must_agree(self):
        self.exe("4-Audio-Launcher-2.0.0-beta.1-Windows-x64-Setup.exe")
        for bad in ({"version": "2.0.0-beta..1", "fileVersion": "2.0.0.1"}, {"version": "2.0.0-beta.01", "fileVersion": "2.0.0.1"},
                    {"version": "2.0.0-beta.1", "fileVersion": "1.2.1.0"}, {"version": "v2.0.0-beta.1", "fileVersion": "2.0.0.1"}, {"version": "2.0.0-beta.1"}):
            with self.assertRaises(R.Refused): R.plan(bad, self.d, props(BETA))
        with self.assertRaises(R.Refused): R.plan(BETA, self.d, props(STABLE))

    def test_a_tag_is_never_published_twice(self):
        self.exe("4-Audio-Launcher-2.0.0-beta.1-Windows-x64-Setup.exe")
        p = R.plan(BETA, self.d, props(BETA))
        for gh in (Fake(["launcher-v2.0.0-beta.1"]), Fake(refs=1)):
            with self.assertRaises(R.Refused): R.publish(p, "o/r", "abc", gh)
            self.assertFalse([c for c in gh.calls if c[:2] in (("release", "create"), ("release", "edit"))])
        self.assertIn("dry run", R.publish(p, "o/r", "abc", gh := Fake(), dry_run=True))
        self.assertFalse([c for c in gh.calls if c[:2] == ("release", "create")])

    def test_a_bad_upload_stays_a_draft(self):
        self.exe("4-Audio-Launcher-2.0.0-beta.1-Windows-x64-Setup.exe")
        gh = Fake(corrupt=True)
        with self.assertRaises(R.Refused): R.publish(R.plan(BETA, self.d, props(BETA)), "o/r", "abc", gh)
        self.assertFalse([c for c in gh.calls if c[:2] == ("release", "edit")])

    def test_this_repository_agrees(self):
        r = json.loads((ROOT / "release.json").read_text(encoding="utf-8"))
        self.exe(f"4-Audio-Launcher-{r['version']}-Windows-x64-Setup.exe")
        R.plan(r, self.d, (ROOT / "Directory.Build.props").read_text(encoding="utf-8"))

    @unittest.skipUnless(shutil.which("gh"), "gh is not installed")
    def test_gh_knows_the_flags(self):
        for sub, need in (("create", ("--draft", "--prerelease", "--latest", "--target", "--title", "--notes-file")), ("edit", ("--draft", "--prerelease", "--latest"))):
            text = subprocess.run(["gh", "release", sub, "--help"], capture_output=True, text=True).stdout
            for f in need: self.assertRegex(text, re.escape(f) + r"\b")


if __name__ == "__main__":
    unittest.main()
