#!/usr/bin/env python3
"""Packages a compiled Jellyfin plugin into a release zip and updates manifest.json.

Uses only the Python standard library so it runs cleanly on GitHub Actions runners.
"""

from __future__ import annotations

import datetime as dt
import hashlib
import json
import os
import pathlib
import re
import sys
import urllib.error
import urllib.request
import zipfile


VERSION_RE = re.compile(r"^v?(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?$")


def normalize_version(raw: str) -> str:
    """Normalize a tag/version like 'v0.1', 'v1.1.0', or '1.1.0.0' into a 4-part Jellyfin version."""
    match = VERSION_RE.match(raw.strip())
    if not match:
        raise ValueError(f"Unsupported version format: '{raw}'. Expected X.Y, X.Y.Z, or X.Y.Z.W.")
    major, minor, patch, build = match.groups()
    return f"{major}.{minor}.{patch or '0'}.{build or '0'}"


def parse_build_yaml(path: pathlib.Path) -> dict[str, object]:
    """Parse the subset of YAML used by Jellyfin build.yaml files."""
    data: dict[str, object] = {}
    lines = path.read_text(encoding="utf-8").splitlines()
    i = 0

    while i < len(lines):
        line = lines[i]
        stripped = line.strip()
        if not stripped or stripped == "---" or stripped.startswith("#"):
            i += 1
            continue

        if ":" not in line or line.startswith(" "):
            i += 1
            continue

        key, raw_value = line.split(":", 1)
        key = key.strip()
        value = raw_value.strip()

        if value in (">", "|", ">-", "|-"):
            block_lines: list[str] = []
            i += 1
            while i < len(lines) and (lines[i].startswith(" ") or lines[i].strip() == ""):
                block_lines.append(lines[i].strip())
                i += 1
            joiner = " " if value.startswith(">") else "\n"
            data[key] = joiner.join(part for part in block_lines if part).strip()
            continue

        if value == "":
            items: list[str] = []
            i += 1
            while i < len(lines) and lines[i].lstrip().startswith("- "):
                item = lines[i].lstrip()[2:].strip().strip('"').strip("'")
                items.append(item)
                i += 1
            data[key] = items
            continue

        data[key] = value.strip('"').strip("'")
        i += 1

    return data


def compute_md5(path: pathlib.Path) -> str:
    """Compute lowercase hexadecimal MD5 checksum matching Jellyfin repository manifests."""
    digest = hashlib.md5()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(65536), b""):
            digest.update(chunk)
    return digest.hexdigest()


def fetch_existing_manifest(url: str) -> list[dict]:
    """Download the previously published manifest.json from the latest GitHub Release if it exists."""
    request = urllib.request.Request(url, headers={"User-Agent": "jellyfin-pause-timeout-ci"})
    try:
        with urllib.request.urlopen(request, timeout=15) as response:
            payload = json.loads(response.read().decode("utf-8"))
            if isinstance(payload, list):
                return payload
    except urllib.error.HTTPError as exc:
        if exc.code == 404:
            return []
        print(f"Warning: could not fetch existing manifest (HTTP {exc.code}); starting fresh.", file=sys.stderr)
    except Exception as exc:  # pragma: no cover - defensive CI fallback
        print(f"Warning: could not fetch existing manifest ({exc}); starting fresh.", file=sys.stderr)

    return []


def version_sort_key(entry: dict) -> tuple[int, ...]:
    """Sort manifest version entries newest-first."""
    parts = str(entry.get("version", "0.0.0.0")).split(".")
    nums: list[int] = []
    for part in parts[:4]:
        try:
            nums.append(int(part))
        except ValueError:
            nums.append(0)
    while len(nums) < 4:
        nums.append(0)
    return tuple(nums)


def main() -> int:
    build_yaml_path = pathlib.Path(os.environ.get("BUILD_YAML", "build.yaml"))
    output_dir = pathlib.Path(os.environ.get("OUTPUT_DIR", "Jellyfin.Plugin.PauseTimeout/bin/Release/net10.0"))
    dist_dir = pathlib.Path(os.environ.get("DIST_DIR", "dist"))
    package_name = os.environ.get("PACKAGE_NAME", "jellyfin-plugin-pausetimeout")

    github_repo = os.environ.get("GITHUB_REPOSITORY", "").strip()
    release_tag = os.environ.get("RELEASE_TAG", "").strip()
    github_output = os.environ.get("GITHUB_OUTPUT", "").strip()

    meta = parse_build_yaml(build_yaml_path)
    raw_version = release_tag if release_tag else str(meta.get("version", "1.0.0.0"))
    version = normalize_version(raw_version)
    tag_name = release_tag if release_tag else f"v{version}"

    artifacts = meta.get("artifacts", [])
    if not isinstance(artifacts, list) or not artifacts:
        raise RuntimeError("build.yaml must list at least one entry under 'artifacts'.")

    missing = [name for name in artifacts if not (output_dir / name).is_file()]
    if missing:
        raise FileNotFoundError(f"Missing build artifact(s) in '{output_dir}': {', '.join(missing)}")

    dist_dir.mkdir(parents=True, exist_ok=True)
    timestamp = dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")

    meta_json = {
        "category": str(meta.get("category", "General")),
        "changelog": str(meta.get("changelog", "")),
        "description": str(meta.get("description", "")),
        "guid": str(meta["guid"]),
        "name": str(meta["name"]),
        "overview": str(meta.get("overview", "")),
        "owner": str(meta.get("owner", "")),
        "targetAbi": str(meta["targetAbi"]),
        "timestamp": timestamp,
        "version": version,
    }
    meta_path = dist_dir / "meta.json"
    meta_path.write_text(json.dumps(meta_json, indent=2) + "\n", encoding="utf-8")

    zip_filename = f"{package_name}_{version}.zip"
    zip_path = dist_dir / zip_filename
    with zipfile.ZipFile(zip_path, mode="w", compression=zipfile.ZIP_DEFLATED) as archive:
        for artifact_name in artifacts:
            artifact_path = output_dir / artifact_name
            archive.write(artifact_path, arcname=artifact_name)
        archive.write(meta_path, arcname="meta.json")

    checksum = compute_md5(zip_path)

    if github_repo:
        source_url = f"https://github.com/{github_repo}/releases/download/{tag_name}/{zip_filename}"
        manifest_url = f"https://github.com/{github_repo}/releases/latest/download/manifest.json"
        existing_manifest = fetch_existing_manifest(manifest_url)
    else:
        source_url = zip_filename
        manifest_url = "manifest.json"
        existing_manifest = []

    new_version_entry = {
        "version": version,
        "changelog": str(meta.get("changelog", "")),
        "targetAbi": str(meta["targetAbi"]),
        "sourceUrl": source_url,
        "checksum": checksum,
        "timestamp": timestamp,
    }

    plugin_guid = str(meta["guid"])
    plugin_entry: dict | None = None
    for entry in existing_manifest:
        if isinstance(entry, dict) and str(entry.get("guid", "")).lower() == plugin_guid.lower():
            plugin_entry = entry
            break

    if plugin_entry is None:
        plugin_entry = {
            "guid": plugin_guid,
            "name": str(meta["name"]),
            "description": str(meta.get("description", "")),
            "overview": str(meta.get("overview", "")),
            "owner": str(meta.get("owner", "")),
            "category": str(meta.get("category", "General")),
            "versions": [],
        }
        existing_manifest.append(plugin_entry)
    else:
        plugin_entry["name"] = str(meta["name"])
        plugin_entry["description"] = str(meta.get("description", ""))
        plugin_entry["overview"] = str(meta.get("overview", ""))
        plugin_entry["owner"] = str(meta.get("owner", ""))
        plugin_entry["category"] = str(meta.get("category", "General"))

    versions = [
        v for v in plugin_entry.get("versions", [])
        if isinstance(v, dict) and str(v.get("version", "")) != version
    ]
    versions.append(new_version_entry)
    versions.sort(key=version_sort_key, reverse=True)
    plugin_entry["versions"] = versions

    manifest_path = dist_dir / "manifest.json"
    manifest_path.write_text(json.dumps(existing_manifest, indent=2) + "\n", encoding="utf-8")

    metadata_path = dist_dir / "release-metadata.json"
    metadata_path.write_text(
        json.dumps(
            {
                "version": version,
                "tag": tag_name,
                "zipFilename": zip_filename,
                "checksum": checksum,
                "sourceUrl": source_url,
                "manifestUrl": manifest_url,
            },
            indent=2,
        )
        + "\n",
        encoding="utf-8",
    )

    if github_output:
        with pathlib.Path(github_output).open("a", encoding="utf-8") as handle:
            handle.write(f"version={version}\n")
            handle.write(f"tag={tag_name}\n")
            handle.write(f"zip_filename={zip_filename}\n")
            handle.write(f"checksum={checksum}\n")
            handle.write(f"source_url={source_url}\n")
            handle.write(f"manifest_url={manifest_url}\n")

    print(f"Packaged {zip_filename} (version={version}, md5={checksum})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
