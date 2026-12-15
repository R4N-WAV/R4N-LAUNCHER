#!/usr/bin/env python3
"""Public distribution copies of releases whose source repository is private (Isai, Neethi, ...).

The launcher installs from public URLs only, and private source stays private: the approved binaries and
their r4n-manifest.json are copied, byte for byte, into release <productId>-v<version> of the
distribution repository (this one). Run by catalog.yml before the catalog is built.

Two inputs:
  * mirror/inbox/<productId>/<version>/  committed files: r4n-manifest.json plus every asset it names
    and source.json {"repo": ..., "tag": ...}. One-time path, used when no token is available.
  * R4N_SOURCE_TOKEN (optional secret: fine-grained token with read access to the private product
    repositories): new releases with a manifest are copied automatically, nothing to commit.

Never replaces an existing release. Every file is checked against the manifest before upload, and the
uploads are downloaded again and compared before the release is published (draft until then).
"""
import hashlib, json, os, subprocess, sys, tempfile, urllib.request
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_feed import validate_manifest, SEMVER  # noqa: E402

DIST = os.environ.get("GITHUB_REPOSITORY", "R4N-WAV/R4N-LAUNCHER")


def sha(p: Path) -> str:
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for c in iter(lambda: f.read(1 << 20), b""):
            h.update(c)
    return h.hexdigest()


def run(*cmd):
    print("+", " ".join(cmd), flush=True)
    subprocess.run(cmd, check=True)


def exists(tag: str) -> bool:
    return subprocess.run(["gh", "api", f"repos/{DIST}/releases/tags/{tag}"], capture_output=True).returncode == 0


def publish(folder: Path, source_repo: str, source_tag: str) -> None:
    m = json.loads((folder / "r4n-manifest.json").read_text(encoding="utf-8"))
    errs = validate_manifest(m)
    if errs:
        raise SystemExit(f"{folder}: invalid manifest: {'; '.join(errs)}")
    pid, ver = m["productId"], m["version"]
    tag = f"{pid}-v{ver}"
    if exists(tag):
        print(f"{tag} already published: skipped")
        return
    named = [m["installer"]] + [m[k] for k in ("portable", "artwork") if m.get(k)] + list(m.get("previews") or [])
    files = []
    for a in named:
        p = folder / a["name"]
        if not p.is_file() or sha(p) != a["sha256"] or p.stat().st_size != a["size"]:
            raise SystemExit(f"{p}: missing or not the file the manifest describes")
        files.append(p)
    files.append(folder / "r4n-manifest.json")
    pre = ["--prerelease"] if SEMVER.match(ver).group(4) or m["channel"] == "beta" else []
    notes = folder / "_notes.md"
    # Local packages have no upstream private release to cite.
    notes.write_text((folder / "notes.md").read_text(encoding="utf-8") if source_repo == DIST else
        f"{m['displayName']} {ver} for Windows (VST3, 64-bit): the distribution copy used by the R4N Launcher.\n\n"
        f"The files are identical, byte for byte, to release {source_tag} of {source_repo} (built from "
        f"`{m['sourceCommit']}`), whose source code is private.\n\n"
        f"- **{m['installer']['name']}**: close your DAW, run it, then rescan plug-ins. Windows may say *Windows protected your PC*: "
        f"click *More info* > *Run anyway* (the installer is not code-signed).\n"
        + (f"- **{m['portable']['name']}**: portable; copy {m['bundle']['name']} into C:\\Program Files\\Common Files\\VST3.\n" if m.get("portable") else "")
        + "- **r4n-manifest.json**: file list and SHA-256 digests the R4N Launcher uses to install, verify and repair this exact build.\n",
        encoding="utf-8")
    run("gh", "release", "create", tag, "--draft", "--target", os.environ.get("GITHUB_SHA", "HEAD"), *pre,
        "--title", f"{m['displayName']} {ver}", "--notes-file", str(notes), *map(str, files))
    check = Path(tempfile.mkdtemp())
    run("gh", "release", "download", tag, "--dir", str(check))
    for f in files:
        if sha(f) != sha(check / f.name):
            raise SystemExit(f"uploaded {f.name} differs; {tag} stays a draft")
    run("gh", "release", "edit", tag, "--draft=false", "--latest=false")
    print(f"published {tag}")


def from_inbox(root: Path) -> None:
    for folder in sorted(p for p in root.glob("*/*") if (p / "r4n-manifest.json").is_file()):
        src = json.loads((folder / "source.json").read_text(encoding="utf-8"))
        publish(folder, src["repo"], src["tag"])


def from_sources(token: str, sources: dict) -> None:
    def api(url, accept="application/vnd.github+json"):
        req = urllib.request.Request(url if url.startswith("http") else f"https://api.github.com/{url}",
                                     headers={"Authorization": f"Bearer {token}", "Accept": accept, "User-Agent": "r4n-mirror"})
        with urllib.request.urlopen(req, timeout=300) as r:
            return r.read()
    for p in (x for x in sources["products"] if x.get("private")):
        for rel in json.loads(api(f"repos/{p['repo']}/releases?per_page=100")):
            assets = {a["name"]: a for a in rel["assets"]}
            if rel["draft"] or "r4n-manifest.json" not in assets:
                continue
            m = json.loads(api(assets["r4n-manifest.json"]["url"], "application/octet-stream"))
            if m.get("productId") != p["productId"] or not SEMVER.match(str(m.get("version", ""))) or exists(f"{m['productId']}-v{m['version']}"):
                continue
            folder = Path(tempfile.mkdtemp())
            for name in [m["installer"]["name"]] + [m[k]["name"] for k in ("portable", "artwork") if m.get(k)] + [x["name"] for x in m.get("previews") or []] + ["r4n-manifest.json"]:
                (folder / name).write_bytes(api(assets[name]["url"], "application/octet-stream"))
            publish(folder, p["repo"], rel["tag_name"])


if __name__ == "__main__":
    from_inbox(Path("mirror/inbox"))
    token = os.environ.get("R4N_SOURCE_TOKEN")
    if token:
        from_sources(token, json.loads(Path("catalog/sources.json").read_text(encoding="utf-8")))
    else:
        print("R4N_SOURCE_TOKEN not set: private releases are mirrored only from mirror/inbox")
