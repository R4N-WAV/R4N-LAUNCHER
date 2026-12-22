#!/usr/bin/env python3
"""Decides exactly what a launcher release is, and publishes it.

  release.py plan    --dist DIR          prints the plan as JSON; nothing is contacted
  release.py publish --dist DIR --repo R --commit SHA [--dry-run]

One rule set for beta and stable: the version is the one in release.json (SemVer 2.0), the only setup in DIR must be
4-Audio-Launcher-<version>-Windows-x64-Setup.exe, a tag is never published twice, and a prerelease never becomes the
repository's latest release (the download page and stable users follow that one). The release stays a draft until the
uploaded file was downloaded again and its SHA-256 matches. Tests: tests/test_release.py."""
import argparse, hashlib, json, pathlib, re, subprocess, sys, tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
SEMVER = re.compile(r"(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-((?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*))?", re.ASCII)


class Refused(Exception):
    pass


def plan(release, dist, props):
    v = release.get("version", "")
    m = SEMVER.fullmatch(v)
    if not m or len(v) > 128:
        raise Refused(f"release.json: {v!r} is not a semantic version")
    fv = release.get("fileVersion", "")
    if not re.fullmatch(r"\d{1,5}(\.\d{1,5}){3}", fv) or fv.split(".")[:3] != [m[1], m[2], m[3]]:
        raise Refused(f"release.json: fileVersion {fv!r} does not belong to {v}")
    for tag, want in (("Version", v), ("FileVersion", fv), ("AssemblyVersion", ".".join((m[1], m[2], m[3], "0")))):
        if re.findall(rf"<{tag}>([^<]*)</{tag}>", props) != [want]:
            raise Refused(f"Directory.Build.props: <{tag}> is not {want}")
    name = f"4-Audio-Launcher-{v}-Windows-x64-Setup.exe"
    found = sorted(p.name for p in pathlib.Path(dist).rglob("*.exe"))
    if found != [name]:
        raise Refused(f"expected exactly {name}, found {', '.join(found) or 'nothing'}")
    setup = next(pathlib.Path(dist).rglob(name))
    beta = m[4] is not None
    return {"version": v, "tag": f"launcher-v{v}", "title": f"4 Audio Launcher {v}", "prerelease": beta, "latest": not beta,
            "asset": name, "path": str(setup), "sha256": hashlib.sha256(setup.read_bytes()).hexdigest()}


def flags(p):
    """Said on the draft and again when it is published: GitHub otherwise decides "latest" by date."""
    return [f"--prerelease={str(p['prerelease']).lower()}", f"--latest={str(p['latest']).lower()}"]


def notes(p, commit):
    kind = "**This is a beta** for testing. The stable download stays as it is.\n\n" if p["prerelease"] else ""
    return (f"4 Audio Launcher {p['version']} for Windows 10/11 (x64), built from `{commit}`.\n\n{kind}"
            f"Run **{p['asset']}**: it installs for your Windows user, no administrator rights needed (Windows may say *Windows protected your PC*: "
            f"*More info* > *Run anyway*; the installer is not code-signed).\n\nSHA-256: `{p['sha256']}`\n\n"
            "Uninstalling the launcher keeps your installed plug-ins and your prompt library.\n")


def publish(p, repo, commit, gh, dry_run=False):
    at = ["--repo", repo]
    # drafts have no tag yet, so both are asked for; anything but a clear answer stops here
    known = json.loads(gh("release", "list", *at, "--limit", "500", "--json", "tagName,isDraft"))
    if any(r["tagName"] == p["tag"] for r in known):
        raise Refused(f"{p['tag']} exists already (or as a draft); nothing was changed")
    if gh("api", f"repos/{repo}/git/matching-refs/tags/{p['tag']}", "--jq", f'map(select(.ref=="refs/tags/{p["tag"]}"))|length').strip() != "0":
        raise Refused(f"the tag {p['tag']} exists already; nothing was changed")
    if dry_run:
        return "dry run: nothing was published"
    with tempfile.TemporaryDirectory() as d:
        n = pathlib.Path(d, "notes.md")
        n.write_text(notes(p, commit), encoding="utf-8")
        gh("release", "create", p["tag"], *at, "--draft", *flags(p), "--target", commit, "--title", p["title"], "--notes-file", str(n), p["path"])
        gh("release", "download", p["tag"], *at, "--pattern", p["asset"], "--dir", d)
        if hashlib.sha256(pathlib.Path(d, p["asset"]).read_bytes()).hexdigest() != p["sha256"]:
            raise Refused("the uploaded file differs from the built one; the release stays a draft")
    gh("release", "edit", p["tag"], *at, "--draft=false", *flags(p))
    return f"published {p['tag']}"


def run_gh(*args):
    return subprocess.run(["gh", *args], check=True, stdout=subprocess.PIPE, text=True).stdout


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("what", choices=["plan", "publish"])
    a.add_argument("--dist", required=True)
    a.add_argument("--repo")
    a.add_argument("--commit")
    a.add_argument("--dry-run", action="store_true")
    a = a.parse_args()
    try:
        p = plan(json.loads((ROOT / "release.json").read_text(encoding="utf-8")), a.dist, (ROOT / "Directory.Build.props").read_text(encoding="utf-8"))
        print(json.dumps(p, indent=1))
        if a.what == "publish":
            if not a.repo or not a.commit:
                raise Refused("publish needs --repo and --commit")
            print(publish(p, a.repo, a.commit, run_gh, a.dry_run))
    except Refused as e:
        print(f"refused: {e}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
