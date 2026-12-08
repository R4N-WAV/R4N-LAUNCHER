#!/usr/bin/env python3
"""Build and sign the R4N catalog (catalog.json) that the R4N Launcher reads.

Runs in GitHub Actions (catalog.yml) every hour, on demand, and when catalog files change.

Where products come from
  * catalog/sources.json lists the approved products and the repository each one is published from.
  * Any PUBLIC repository of the publisher account carrying the discovery topic (r4n-plugin) is scanned
    too, so a new plugin appears without rebuilding the launcher. Its product id must start with the
    publisher prefix and must not belong to another repository. The topic is only a hint: what counts
    is a valid r4n-manifest.json whose files match the uploaded assets, signed into this catalog.
  * Products whose source repository is private are served from distribution copies in the distribution
    repository (releases tagged <productId>-v<version>, made by mirror.py).

What is checked for every release (drafts are ignored)
  r4n-manifest.json schema and field formats, product id owned by that repository, version equal to the
  tag, installer family known, safe relative bundle paths, and the SHA-256 and size of every asset the
  manifest names (installer, portable zip, artwork, previews), downloaded and hashed here. A release
  failing any check is left out and reported in "problems". Two releases of one product with the same
  version but different builds are both left out (a publisher error that needs a new version number).

Output
  out/feed.json, the signed payload (sorted keys, compact). The workflow signs it with Sigstore (keyless:
  a short-lived certificate for this repository's catalog workflow, logged in Rekor and timestamped) and
  wraps both into catalog.json = {"schema": 1, "payload": base64(feed.json), "sigstoreBundle": {...}}.
  One file, so a reader never sees a feed and a signature that do not belong together. The feed has an
  increasing "sequence" and an "expiresUtc"; the launcher refuses a feed older than the one it has and
  shows an expired one as stale.
"""
from __future__ import annotations

import argparse
import base64
import datetime as dt
import hashlib
import json
import os
import re
import sys
import urllib.error
import urllib.parse
import urllib.request
import tempfile
from pathlib import Path, PurePosixPath

SEMVER = re.compile(r"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$")
PRODUCT_ID = re.compile(r"^[a-z0-9]+(\.[a-z0-9-]+)+$")
UNINSTALL_KEY = re.compile(r"^(\{[0-9A-Fa-f-]{36}\}_is1|[A-Za-z0-9 ._-]{1,64})$")
BUNDLE = re.compile(r"^[A-Za-z0-9 _.-]{1,64}\.vst3$")
SHA = re.compile(r"^[0-9a-f]{64}$")
FAMILIES = {"inno", "nsis", "xsetup"}
LIMITS = {"manifest": 512 * 1024, "installer": 1024 << 20, "portable": 1024 << 20, "artwork": 4 << 20, "preview": 40 << 20}
MAX_FILES = 20000
EXPIRY_DAYS = 30
RESIGN_DAYS = 10            # re-sign an unchanged feed when it expires within this many days
API = "https://api.github.com"


class GitHub:
    """Minimal REST client (urllib). Token optional for public data."""

    def __init__(self, token: str | None):
        self.token = token
        self.calls = 0

    def _req(self, url: str, accept: str = "application/vnd.github+json"):
        headers = {"Accept": accept, "User-Agent": "r4n-catalog", "X-GitHub-Api-Version": "2022-11-28"}
        if self.token and url.startswith(API):
            headers["Authorization"] = f"Bearer {self.token}"
        self.calls += 1
        return urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=120)

    def get_json(self, path: str):
        """GET with pagination (Link: rel=next). Returns a list for list endpoints."""
        url = path if path.startswith("http") else f"{API}/{path.lstrip('/')}"
        out = None
        while url:
            with self._req(url) as r:
                data = json.loads(r.read())
                link = r.headers.get("Link", "")
            if isinstance(data, list):
                out = (out or []) + data
            else:
                return data
            m = re.search(r'<([^>]+)>;\s*rel="next"', link)
            url = m.group(1) if m else None
        return out or []

    def download(self, url: str, limit: int) -> bytes:
        """Download (following redirects) at most `limit` bytes; larger is an error."""
        with self._req(url, accept="application/octet-stream") as r:
            data = r.read(limit + 1)
        if len(data) > limit:
            raise ValueError(f"larger than the {limit}-byte limit")
        return data

    def release_assets(self, repo: str):
        return self.get_json(f"repos/{repo}/releases?per_page=100")

    def public_repos_with_topic(self, owner: str, topic: str):
        repos = self.get_json(f"users/{owner}/repos?type=owner&per_page=100")
        return [r["full_name"] for r in repos if not r.get("private") and not r.get("archived") and topic in (r.get("topics") or [])]


def semver_key(v: str):
    m = SEMVER.match(v)
    major, minor, patch, pre = int(m.group(1)), int(m.group(2)), int(m.group(3)), m.group(4)
    # a pre-release sorts below its release; identifiers compare numerically when numeric
    pre_key = (1,) if pre is None else (0, *[(0, int(p), "") if p.isdigit() else (1, 0, p) for p in pre.split(".")])
    return (major, minor, patch, pre_key)


def safe_rel_path(p: str, bundle: str) -> bool:
    if not p or "\\" in p or ":" in p or p.startswith("/") or "\x00" in p:
        return False
    parts = PurePosixPath(p).parts
    return len(parts) >= 2 and parts[0] == bundle and all(x not in ("", ".", "..") for x in parts) \
        and all(not re.match(r"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\..*)?$", x, re.I) for x in parts)


def validate_manifest(m: dict) -> list[str]:
    e = []
    if m.get("schema") != 1:
        e.append("schema must be 1")
    pid = m.get("productId", "")
    if not PRODUCT_ID.match(pid):
        e.append(f"bad productId {pid!r}")
    if not SEMVER.match(str(m.get("version", ""))):
        e.append(f"bad version {m.get('version')!r}")
    if m.get("platform") != "win-x64":
        e.append("platform must be win-x64")
    if m.get("method") != "installer":
        e.append("method must be installer")
    if m.get("channel") not in ("stable", "beta"):
        e.append("channel must be stable or beta")
    if not re.fullmatch(r"[0-9a-f]{40}", str(m.get("sourceCommit", ""))):
        e.append("sourceCommit must be a full SHA")
    for k, n in (("displayName", 64), ("description", 400), ("category", 32), ("buildId", 200)):
        if not isinstance(m.get(k), str) or not m[k] or len(m[k]) > n:
            e.append(f"{k} missing or longer than {n}")
    if not SEMVER.match(str(m.get("minLauncherVersion", "1.0.0"))):
        e.append("bad minLauncherVersion")
    inst = m.get("installer") or {}
    if inst.get("family") not in FAMILIES:
        e.append(f"unknown installer family {inst.get('family')!r}")
    if not UNINSTALL_KEY.match(str(inst.get("uninstallKey", ""))):
        e.append("bad uninstallKey")
    if inst.get("scope") != "machine":
        e.append("installer scope must be machine")
    for k in ("installer", "portable", "artwork"):
        a = m.get(k)
        if a is None:
            continue
        if not (isinstance(a.get("name"), str) and SHA.match(str(a.get("sha256", ""))) and isinstance(a.get("size"), int) and a["size"] > 0):
            e.append(f"{k}: name/sha256/size invalid")
    if "installer" not in m:
        e.append("installer missing")
    bundle = (m.get("bundle") or {}).get("name", "")
    if not BUNDLE.match(bundle) or (m.get("bundle") or {}).get("root") != "vst3":
        e.append(f"bad bundle {bundle!r}")
    files = m.get("files") or []
    if not files or len(files) > MAX_FILES:
        e.append("files missing or too many")
    seen = set()
    for f in files:
        p = f.get("path", "")
        if f.get("root") != "vst3" or not safe_rel_path(p, bundle) or not SHA.match(str(f.get("sha256", ""))) \
                or not isinstance(f.get("size"), int) or f["size"] < 0:
            e.append(f"unsafe or invalid file entry {p!r}")
            break
        if p.lower() in seen:
            e.append(f"duplicate path (case-insensitive) {p!r}")
            break
        seen.add(p.lower())
    for pv in m.get("previews") or []:
        if not (isinstance(pv.get("title"), str) and isinstance(pv.get("name"), str) and SHA.match(str(pv.get("sha256", "")))):
            e.append("bad preview entry")
    return e


def asset_record(gh: GitHub, rel_asset: dict, expect: dict, kind: str, cache: dict) -> dict:
    """Verify one release asset against the manifest entry and return its feed record."""
    if rel_asset["size"] != expect["size"]:
        raise ValueError(f"{expect['name']}: size {rel_asset['size']} != manifest {expect['size']}")
    key = f"{rel_asset['id']}:{rel_asset['size']}:{rel_asset['updated_at']}"
    if cache.get(key) != expect["sha256"]:
        data = gh.download(rel_asset["browser_download_url"], LIMITS[kind])
        got = hashlib.sha256(data).hexdigest()
        if got != expect["sha256"]:
            raise ValueError(f"{expect['name']}: SHA-256 {got} != manifest {expect['sha256']}")
    return {"name": expect["name"], "url": rel_asset["browser_download_url"], "sha256": expect["sha256"],
            "size": expect["size"], "assetId": rel_asset["id"], "updatedAt": rel_asset["updated_at"]}


def _kit():
    """The publisher kit's manifest maker (publisher/kit/r4n_manifest.py): the same unpacking and hashing a
    product's own publish job uses."""
    import importlib.util
    spec = importlib.util.spec_from_file_location("r4n_manifest", Path(__file__).resolve().parents[1] / "publisher" / "kit" / "r4n_manifest.py")
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def manifest_from_release(gh: GitHub, repo: str, rel: dict, assets: dict, product: dict, cache: dict, prev_files: dict) -> tuple[dict, bytes]:
    """A release published without r4n-manifest.json (for example by a product's older publish step, as Cry
    v1.6.0 was) is verified here instead: its one installer is downloaded, unpacked with the publisher kit
    (7z for NSIS, innoextract for Inno Setup) and every file of the plug-in bundle is hashed, exactly as the
    product's own publish job would have done. Only for approved products whose sources.json entry names the
    installer family, uninstall key and bundle; the version must be the tag's. Returns the manifest and its bytes."""
    spec = product["withoutManifest"]
    tag = rel["tag_name"]
    m = re.fullmatch(r"v(.+)", tag)
    if not m or not SEMVER.match(m.group(1)):
        raise ValueError(f"tag {tag} is not v<semantic version>")
    version = m.group(1)
    exes = [a for a in assets.values() if a["name"].lower().endswith(".exe")]
    if len(exes) != 1:
        raise ValueError(f"expected exactly one installer (.exe) on the release, found {len(exes)}")
    inst = exes[0]
    commit = rel.get("target_commitish", "")
    if not re.fullmatch(r"[0-9a-f]{40}", commit):
        commit = gh.get_json(f"repos/{repo}/commits/{urllib.parse.quote(tag)}")["sha"]
    key = f"{inst['id']}:{inst['size']}:{inst['updated_at']}"
    if key in prev_files:
        sha, files = prev_files[key]            # the same uploaded bytes were unpacked and hashed before
    else:
        data = gh.download(inst["browser_download_url"], LIMITS["installer"])
        if len(data) != inst["size"]:
            raise ValueError(f"{inst['name']}: downloaded {len(data)} bytes, the release says {inst['size']}")
        sha = hashlib.sha256(data).hexdigest()
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / inst["name"]
            path.write_bytes(data)
            try:
                files = _kit().bundle_files_from_installer(path, spec["family"], spec["bundle"])
            except SystemExit as ex:
                raise ValueError(f"{inst['name']}: {ex}") from None
    cache[key] = sha
    man = {
        "schema": 1, "productId": product["productId"], "displayName": product["displayName"],
        "description": spec["description"], "category": spec["category"], "version": version,
        "buildId": f"{product['productId']}@{version}+{commit[:12]}.{sha[:12]}",
        "channel": "beta" if rel.get("prerelease") or SEMVER.match(version).group(4) else "stable",
        "platform": "win-x64", "sourceRepo": repo, "sourceCommit": commit,
        "minLauncherVersion": spec.get("minLauncherVersion", "1.0.0"), "minWindowsBuild": spec.get("minWindowsBuild", 17763),
        "method": "installer",
        "installer": {"name": inst["name"], "sha256": sha, "size": inst["size"], "family": spec["family"],
                      "uninstallKey": spec["uninstallKey"], "scope": "machine"},
        "bundle": {"name": spec["bundle"], "root": "vst3"},
        "files": files,
        "manifestOrigin": "catalog: verified from the release's installer (the release has no r4n-manifest.json)",
    }
    return man, json.dumps(man, sort_keys=True, separators=(",", ":")).encode("utf-8")


def collect(gh: GitHub, sources: dict, cache: dict, problems: list, log=print, prev_files: dict | None = None) -> dict:
    owner = sources["publisher"]["githubOwner"]
    prefix = sources["publisher"]["productIdPrefix"]
    dist = sources["distributionRepo"]
    approved = {p["productId"]: p for p in sources["products"]}
    owner_of = {p["productId"]: (dist if p.get("private") else p["repo"]) for p in sources["products"]}
    repos = sorted({owner_of[p] for p in owner_of} | {dist})
    try:
        discovered = [r for r in gh.public_repos_with_topic(owner, sources["publisher"]["discoveryTopic"]) if r not in repos]
    except Exception as ex:  # discovery is best effort; approved products still build
        problems.append(f"discovery failed: {ex}")
        discovered = []
    releases: dict[str, list] = {}
    for repo in repos + discovered:
        try:
            rels = gh.release_assets(repo)
        except Exception as ex:
            problems.append(f"{repo}: releases not readable ({ex})")
            continue
        for rel in rels:
            if rel.get("draft"):
                continue
            assets = {a["name"]: a for a in rel.get("assets", [])}
            where = f"{repo}@{rel['tag_name']}"
            without = None
            if "r4n-manifest.json" not in assets:
                # a numbered release without a manifest is never skipped in silence: verified here when the product
                # allows it (sources.json "withoutManifest"), reported otherwise
                if not re.fullmatch(r"(?:[a-z0-9.-]+-)?v\d+\.\d+\.\d+.*", rel["tag_name"]):
                    continue                     # moving tags such as "latest" or "test-build" are not releases
                if repo == dist and not rel["tag_name"].startswith(prefix):
                    continue                     # the launcher's own releases (launcher-vX.Y.Z), catalog, evidence
                without = next((p for p in sources["products"] if owner_of.get(p["productId"]) == repo and p.get("withoutManifest")), None)
                if without is None:
                    problems.append(f"{where}: published without r4n-manifest.json; not listed (publish it with the R4N kit)")
                    log(f"SKIP {where}: no r4n-manifest.json")
                    continue
            try:
                if without is not None:
                    m, raw = manifest_from_release(gh, repo, rel, assets, without, cache, prev_files or {})
                else:
                    raw = gh.download(assets["r4n-manifest.json"]["browser_download_url"], LIMITS["manifest"])
                    m = json.loads(raw)
                errs = validate_manifest(m)
                if errs:
                    raise ValueError("; ".join(errs))
                pid, ver = m["productId"], m["version"]
                if rel["tag_name"] not in (f"v{ver}", f"{pid}-v{ver}"):
                    raise ValueError(f"tag {rel['tag_name']} does not match version {ver}")
                if pid in owner_of:
                    if owner_of[pid] != repo:
                        raise ValueError(f"{pid} is published from {owner_of[pid]}, not {repo}")
                else:
                    if repo == dist or not pid.startswith(prefix):
                        raise ValueError(f"{pid} is not an approved product id for {repo}")
                    owner_of[pid] = repo      # first discovered repository claims a new id
                rec = {"version": ver, "channel": "beta" if rel.get("prerelease") else m["channel"],
                       "buildId": m["buildId"], "sourceCommit": m["sourceCommit"],
                       "publishedUtc": rel.get("published_at"), "releaseUrl": rel["html_url"], "tag": rel["tag_name"],
                       "releaseNotes": (rel.get("body") or "")[:20000],
                       "minLauncherVersion": m.get("minLauncherVersion", "1.0.0"),
                       "minWindowsBuild": int(m.get("minWindowsBuild", 17763)),
                       "installer": {**asset_record(gh, _need(assets, m["installer"]["name"]), m["installer"], "installer", cache),
                                     "family": m["installer"]["family"], "uninstallKey": m["installer"]["uninstallKey"],
                                     "scope": m["installer"]["scope"]},
                       "bundle": m["bundle"], "files": m["files"],
                       "manifestSha256": hashlib.sha256(raw).hexdigest()}
                if m.get("manifestOrigin"):
                    rec["manifestOrigin"] = m["manifestOrigin"]
                if m.get("portable"):
                    rec["portable"] = asset_record(gh, _need(assets, m["portable"]["name"]), m["portable"], "portable", cache)
                if m.get("artwork"):
                    rec["artwork"] = asset_record(gh, _need(assets, m["artwork"]["name"]), m["artwork"], "artwork", cache)
                if m.get("previews"):
                    rec["previews"] = [{"title": p["title"], **asset_record(gh, _need(assets, p["name"]), p, "preview", cache)} for p in m["previews"]]
                rec["_meta"] = {k: m[k] for k in ("displayName", "description", "category")}
                releases.setdefault(pid, []).append(rec)
                log(f"ok   {where}: {pid} {ver} ({rec['channel']})")
            except Exception as ex:
                problems.append(f"{where}: {ex}")
                log(f"SKIP {where}: {ex}")
    return {"releases": releases, "approved": approved, "owner_of": owner_of}


def _need(assets, name):
    if name not in assets:
        raise ValueError(f"asset {name} named in the manifest is not attached to the release")
    return assets[name]


def build_feed(found: dict, sources: dict, art_base: str, art_root: Path, problems: list) -> dict:
    products = []
    for pid, recs in sorted(found["releases"].items()):
        by_version: dict[str, list] = {}
        for r in recs:
            by_version.setdefault(r["version"], []).append(r)
        kept = []
        for ver, rs in by_version.items():
            builds = {r["installer"]["sha256"] for r in rs}
            if len(builds) > 1:
                problems.append(f"{pid} {ver}: published more than once with different files; left out until a new version number is published")
                continue
            kept.append(rs[0])
        if not kept:
            continue
        kept.sort(key=lambda r: semver_key(r["version"]), reverse=True)
        newest = next((r for r in kept if r["channel"] == "stable"), kept[0])
        meta = newest.pop("_meta")
        for r in kept:
            r.pop("_meta", None)
        approved = found["approved"].get(pid, {})
        entry = {"productId": pid, "displayName": approved.get("displayName", meta["displayName"]),
                 "description": meta["description"], "category": meta["category"],
                 "sourceRepo": found["owner_of"][pid], "releases": kept}
        art = approved.get("artwork")
        if art and (art_root / art).is_file():
            data = (art_root / art).read_bytes()
            entry["artwork"] = {"url": f"{art_base}/{art}", "sha256": hashlib.sha256(data).hexdigest(), "size": len(data)}
        elif newest.get("artwork"):
            entry["artwork"] = {k: newest["artwork"][k] for k in ("url", "sha256", "size")}
        products.append(entry)
    return {"schema": 1, "publisher": sources["publisher"]["name"], "products": products, "problems": sorted(set(problems))}


REVIEWED_RELEASE_KEYS = ("notes", "equivalentTo", "equivalenceBasis")


def apply_reviewed(feed: dict, reviewed: dict, problems: list) -> dict:
    """Adds the publisher-reviewed facts of catalog/reviewed.json: bullet notes and declared equivalence per
    release (only to the exact buildId named, so a rebuild inherits nothing), legacy history and delivery per
    product. A reviewed buildId the feed does not carry is reported, never invented."""
    by_id = {p["productId"]: p for p in feed["products"]}
    for pid, rv in sorted(reviewed.get("products", {}).items()):
        prod = by_id.get(pid)
        if prod is None:
            continue
        builds = {r["buildId"]: r for r in prod["releases"]}
        for bid, facts in sorted(rv.get("releases", {}).items()):
            rel = builds.get(bid)
            if rel is None:
                problems.append(f"{pid}: reviewed facts name {bid}, which is not published; ignored")
                continue
            corr = facts.get("correction")
            if corr:
                taken = {r["version"] for r in prod["releases"] if r is not rel}
                if not SEMVER.match(corr.get("version", "")) or rel["version"] != corr.get("publishedAs") or corr["version"] in taken:
                    problems.append(f"{bid}: correction to {corr.get('version')!r} does not apply; ignored")
                else:
                    rel["publishedVersion"], rel["version"] = rel["version"], corr["version"]
                    rel["correctionBasis"] = corr.get("basis", "")[:400]
            if facts.get("review"):
                rel["versionReview"] = facts["review"][:400]
            for k in REVIEWED_RELEASE_KEYS:
                if facts.get(k):
                    rel[k] = facts[k]
            for v in facts.get("equivalentTo") or []:
                if not SEMVER.match(v) or semver_key(v) >= semver_key(rel["version"]):
                    problems.append(f"{bid}: equivalentTo {v} must be an older version; ignored")
                    rel.pop("equivalentTo", None)
                    rel.pop("equivalenceBasis", None)
                    break
        prod["releases"].sort(key=lambda r: semver_key(r["version"]), reverse=True)
        published = {r["version"] for r in prod["releases"]}
        hist = [h for h in rv.get("history") or [] if SEMVER.match(h.get("version", "")) and h["version"] not in published]
        if hist:
            prod["history"] = [{"version": h["version"], "channel": h.get("channel", "stable"), "date": h.get("date"),
                                "notes": h.get("notes", []), "source": h.get("source", "")} for h in hist]
        if rv.get("delivery"):
            prod["delivery"] = rv["delivery"]
    feed["problems"] = sorted(set(feed.get("problems", []) + problems))
    return feed


PAGE_URL_KEYS = ("path",)


def _without_urls(page: dict | None) -> dict | None:
    """A page as authored (asset locations relative), for comparing a published page with a new one."""
    if page is None:
        return None
    q = json.loads(json.dumps(page))
    for a in q.get("assets", {}).values():
        m = re.search(r"/catalog/presentation/assets/(.+)$", a.get("path", ""))
        if m:
            a["path"] = m.group(1)
    return q


def apply_presentation(feed: dict, pres_dir: Path, asset_base: str, prev: dict | None, problems: list) -> dict:
    """Publishes the reviewed product pages (catalog/presentation/<productId>.json) with the release they describe.
    Checks before anything is exposed: the page names a release this feed lists (with the same, corrected, version);
    every asset exists in this commit with its recorded digest and size (so the immutable commit URL serves exactly
    those bytes); every screenshot was attested for this release; a changed page carries a higher revision (or an
    explicit rollback); a changed brand comes with a new cover. A page that fails is left out and reported, and the
    previous signed page is not carried forward for a release it does not describe."""
    by_id = {p["productId"]: p for p in feed["products"]}
    prev_pages = {p["productId"]: _without_urls(p.get("presentation")) for p in (prev or {}).get("products", [])}
    for f in sorted(pres_dir.glob("r4n.*.json")):
        try:
            page = json.loads(f.read_text(encoding="utf-8"))
        except ValueError as ex:
            problems.append(f"{f.name}: not valid JSON ({ex})")
            continue
        pid = page.get("productId")
        prod = by_id.get(pid)
        if prod is None:
            continue
        rel = next((r for r in prod["releases"] if r["buildId"] == page.get("releaseId")), None)
        if rel is None or rel["version"] != page.get("version"):
            problems.append(f"{pid}: page describes {page.get('version')} ({page.get('releaseId')}), which this catalog does not list; left out")
            continue
        errs = []
        for aid, a in sorted(page.get("assets", {}).items()):
            local = pres_dir / "assets" / a["path"]
            if not local.is_file() or ".." in a["path"].split("/"):
                errs.append(f"asset {aid} missing")
                continue
            data = local.read_bytes()
            if len(data) != a["size"] or hashlib.sha256(data).hexdigest() != a["sha256"]:
                errs.append(f"asset {aid} does not match its digest")
        for g in page.get("gallery", []):
            if g.get("verifiedRelease") not in (page["version"], page["releaseId"]):
                errs.append(f"screenshot {g.get('id')} was checked against {g.get('verifiedRelease')}, not {page['version']}")
        cover = page.get("assets", {}).get(page.get("brand", {}).get("coverId", ""), {})
        if cover.get("brandRevision") != page.get("brand", {}).get("revision"):
            errs.append("the cover was not made for this brand revision")
        old = prev_pages.get(pid)
        if old is not None:
            if page.get("revision", 0) < old.get("revision", 0) and not page.get("rollback"):
                errs.append(f"revision {page.get('revision')} is older than the published {old.get('revision')}")
            elif page.get("revision") == old.get("revision") and page != old:
                errs.append(f"changed without a new revision (still {page.get('revision')})")
            old_brand, old_cover = old.get("brand", {}), old.get("assets", {}).get(old.get("brand", {}).get("coverId", ""), {})
            if page.get("brand", {}).get("revision") != old_brand.get("revision") and cover.get("sha256") == old_cover.get("sha256"):
                errs.append("the brand changed but the cover did not")
        if errs:
            problems.append(f"{pid}: page left out ({'; '.join(errs)})")
            continue
        out = json.loads(json.dumps(page))
        for a in out["assets"].values():
            a["path"] = f"{asset_base}/catalog/presentation/assets/{a['path']}"
        prod["presentation"] = out
    feed["problems"] = sorted(set(feed.get("problems", []) + problems))
    return feed


def read_envelope_payload(path: str) -> dict | None:
    """The feed inside an existing catalog.json (its signature is checked by the workflow beforehand)."""
    try:
        env = json.loads(Path(path).read_text(encoding="utf-8"))
        return json.loads(base64.b64decode(env["payload"]))
    except Exception as ex:
        print(f"previous catalog ignored: {ex}")
        return None


def comparable(feed: dict) -> dict:
    return {k: v for k, v in feed.items() if k not in ("generatedUtc", "expiresUtc", "sequence")}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--sources", default="catalog/sources.json")
    ap.add_argument("--previous", help="the currently published catalog.json, already verified (sequence, digest cache)")
    ap.add_argument("--out", default="out/feed.json")
    ap.add_argument("--art-base", required=True, help="https://raw.githubusercontent.com/<repo>/<commit>")
    ap.add_argument("--reviewed", default="catalog/reviewed.json", help="publisher-reviewed notes, equivalence and history")
    ap.add_argument("--presentation", default="catalog/presentation", help="reviewed product pages and their media")
    ap.add_argument("--force", action="store_true", help="write a new sequence even if nothing changed")
    a = ap.parse_args()

    sources = json.loads(Path(a.sources).read_text(encoding="utf-8"))
    gh = GitHub(os.environ.get("GITHUB_TOKEN"))
    prev = read_envelope_payload(a.previous) if a.previous and Path(a.previous).is_file() else None
    cache = {}
    for p in (prev or {}).get("products", []):
        for r in p.get("releases", []):
            for x in [r.get("installer"), r.get("portable"), r.get("artwork"), *(r.get("previews") or [])]:
                if x and "assetId" in x:
                    cache[f"{x['assetId']}:{x['size']}:{x['updatedAt']}"] = x["sha256"]
    prev_files = {}
    for p in (prev or {}).get("products", []):
        for r in p.get("releases", []):
            i = r.get("installer") or {}
            if r.get("manifestOrigin") and "assetId" in i:
                prev_files[f"{i['assetId']}:{i['size']}:{i['updatedAt']}"] = (i["sha256"], r["files"])
    problems: list[str] = []
    found = collect(gh, sources, cache, problems, prev_files=prev_files)
    feed = build_feed(found, sources, a.art_base.rstrip("/"), Path("."), problems)
    if Path(a.reviewed).is_file():
        apply_reviewed(feed, json.loads(Path(a.reviewed).read_text(encoding="utf-8")), [])
    if Path(a.presentation).is_dir():
        apply_presentation(feed, Path(a.presentation), a.art_base.rstrip("/"), prev, [])
    now = dt.datetime.now(dt.timezone.utc).replace(microsecond=0)
    out = Path(a.out)
    out.parent.mkdir(parents=True, exist_ok=True)
    if prev and comparable(prev) == comparable(feed) and not a.force:
        left = dt.datetime.fromisoformat(prev["expiresUtc"].replace("Z", "+00:00")) - now
        if left > dt.timedelta(days=RESIGN_DAYS):
            print(f"catalog unchanged (sequence {prev['sequence']}, expires in {left.days} days): nothing to publish")
            out.with_suffix(".unchanged").write_text("1")
            return
    feed["sequence"] = (prev["sequence"] + 1) if prev else 1
    feed["generatedUtc"] = now.isoformat().replace("+00:00", "Z")
    feed["expiresUtc"] = (now + dt.timedelta(days=EXPIRY_DAYS)).isoformat().replace("+00:00", "Z")
    out.write_bytes(json.dumps(feed, ensure_ascii=False, separators=(",", ":"), sort_keys=True).encode("utf-8"))
    n = sum(len(p["releases"]) for p in feed["products"])
    print(f"catalog sequence {feed['sequence']}: {len(feed['products'])} products, {n} releases, {len(feed['problems'])} problems, {gh.calls} requests")
    for p in feed["problems"]:
        print(f"  problem: {p}")


if __name__ == "__main__":
    main()
