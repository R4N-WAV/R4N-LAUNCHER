#!/usr/bin/env python3
"""catalog.json envelope: the feed and its Sigstore bundle in one file.

    envelope.py wrap   out/feed.json out/feed.sigstore.json out/catalog.json
    envelope.py verify catalog.json [--extract feed.json]

`verify` checks the Sigstore bundle with the public-good trust root (certificate chain, transparency
log, timestamps) and the identity the R4N Launcher requires: a certificate issued to this repository's
catalog workflow by GitHub Actions. It is the same rule the launcher applies (CatalogVerifier.cs).
"""
import base64
import json
import re
import sys
from pathlib import Path

REPO = "R4N-WAV/R4N-LAUNCHER"
ISSUER = "https://token.actions.githubusercontent.com"
IDENTITY = re.compile(r"^https://github\.com/" + re.escape(REPO) + r"/\.github/workflows/catalog\.yml@refs/heads/[\x21-\x7e]+$")


def wrap(feed: str, bundle: str, out: str) -> None:
    payload = Path(feed).read_bytes()
    env = {"schema": 1, "payload": base64.b64encode(payload).decode(), "sigstoreBundle": json.loads(Path(bundle).read_text())}
    Path(out).write_text(json.dumps(env, separators=(",", ":")) + "\n", encoding="utf-8")
    print(f"{out}: {len(payload)} payload bytes")


class CatalogIdentity:
    """sigstore VerificationPolicy: issuer and SAN URI of the catalog workflow."""

    def verify(self, cert) -> None:
        from cryptography import x509
        from sigstore.errors import VerificationError
        sans = cert.extensions.get_extension_for_class(x509.SubjectAlternativeName).value.get_values_for_type(x509.UniformResourceIdentifier)
        if not any(IDENTITY.match(u) for u in sans):
            raise VerificationError(f"certificate identity {sans} is not the R4N catalog workflow")
        issuer = None
        for oid in ("1.3.6.1.4.1.57264.1.8", "1.3.6.1.4.1.57264.1.1"):
            try:
                raw = cert.extensions.get_extension_for_oid(x509.ObjectIdentifier(oid)).value.value
            except x509.ExtensionNotFound:
                continue
            # .8 is a DER UTF8String, .1 the raw string
            issuer = raw[2:].decode() if oid.endswith(".8") and raw[:1] == b"\x0c" else raw.decode()
            break
        if issuer != ISSUER:
            raise VerificationError(f"certificate issuer {issuer!r} is not GitHub Actions")


def verify(path: str, extract: str | None) -> None:
    from sigstore.models import Bundle
    from sigstore.verify import Verifier
    env = json.loads(Path(path).read_text(encoding="utf-8"))
    payload = base64.b64decode(env["payload"])
    bundle = Bundle.from_json(json.dumps(env["sigstoreBundle"]))
    Verifier.production().verify_artifact(payload, bundle, CatalogIdentity())
    feed = json.loads(payload)
    print(f"{path}: valid, sequence {feed.get('sequence')}, generated {feed.get('generatedUtc')}")
    if extract:
        Path(extract).write_bytes(payload)


if __name__ == "__main__":
    if len(sys.argv) >= 5 and sys.argv[1] == "wrap":
        wrap(*sys.argv[2:5])
    elif len(sys.argv) >= 3 and sys.argv[1] == "verify":
        verify(sys.argv[2], sys.argv[4] if len(sys.argv) >= 5 and sys.argv[3] == "--extract" else None)
    else:
        sys.exit(__doc__)
