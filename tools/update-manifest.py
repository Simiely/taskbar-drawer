#!/usr/bin/env python3
"""Build the schema-2 update manifest consumed by TaskbarDrawer clients.

Called by app-releases/.github/workflows/release.yml after release.ps1:
    python tools/update-manifest.py --version 1.25.0 \
        --zip dist/TaskbarDrawer-1.25.0-win-x64.zip --out release

Writes <out>/latest.json and <out>/SHA256SUMS.txt.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from datetime import datetime, timezone
from pathlib import Path

# Domestic accelerators tried in order when the direct GitHub link fails.
DOWNLOAD_MIRRORS = (
    "https://ghproxy.net/",
    "https://ghfast.top/",
    "https://gh-proxy.com/",
)

ASSET_TEMPLATE = "https://github.com/Simiely/app-releases/releases/download/td-v{version}/{filename}"


def digest_of(path: Path) -> str:
    sha = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            sha.update(chunk)
    return sha.hexdigest()


def make_manifest(version: str, package: Path, sha: str, size: int, now: datetime) -> dict:
    url = ASSET_TEMPLATE.format(version=version, filename=package.name)
    return {
        "schema": 2,
        "app": "taskbar-drawer",
        "channel": "stable",
        "version": version,
        "min_version": "1.23.0",
        "rollout": 100,
        "revoked": [],
        "notes": f"TaskbarDrawer v{version}",
        "released_at": now.strftime("%Y-%m-%d"),
        "pub_date": now.strftime("%Y-%m-%dT%H:%M:%SZ"),
        "platforms": {
            "windows-x86_64": {
                "variant": "bundle",
                "url": url,
                "size": size,
                "sha256": sha,
                "mirrors": [prefix + url for prefix in DOWNLOAD_MIRRORS],
            }
        },
        "assets": [{"name": package.name, "size": size, "sha256": sha, "url": url}],
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--version", required=True)
    parser.add_argument("--zip", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()

    package = args.zip.resolve()
    if not package.is_file():
        raise SystemExit(f"更新包不存在: {package}")

    size = package.stat().st_size
    sha = digest_of(package)
    manifest = make_manifest(args.version, package, sha, size, datetime.now(timezone.utc))

    args.out.mkdir(parents=True, exist_ok=True)
    manifest_path = args.out / "latest.json"
    manifest_path.write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    checksums = args.out / "SHA256SUMS.txt"
    checksums.write_text(f"{sha}  {package.name}\n", encoding="utf-8")

    print(f"manifest: {manifest_path}")
    print(f"sha256:   {sha}")
    print(f"size:     {size} bytes")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
