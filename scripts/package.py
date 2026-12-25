#!/usr/bin/env python3
"""Packages a built plugin for a Jellyfin plugin repository.

Writes two files to the output folder:
  holiday-collections_<version>.zip  the plugin's files and card image, plus the meta.json Jellyfin reads
  manifest.json                the repository manifest: this version first, then every earlier one

Usage: package.py --version 0.1.0.0 --bin <folder with the built DLL> --out <folder>
                  --url <where the zip will be downloaded from> [--previous <last manifest.json>]
"""

import argparse
import hashlib
import json
import sys
import zipfile
from datetime import datetime, timezone
from pathlib import Path

import yaml


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--version", required=True)
    parser.add_argument("--bin", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--url", required=True)
    parser.add_argument("--previous", type=Path)
    parser.add_argument("--config", type=Path, default=Path(__file__).parent.parent / "build.yaml")
    args = parser.parse_args()

    config = yaml.safe_load(args.config.read_text())
    if config["version"] != args.version:
        sys.exit(f"build.yaml says version {config['version']}, but this release is {args.version}")

    timestamp = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    changelog = config["changelog"].strip()
    # The catalog loads the card from its address; an installed plugin shows the copy in its own folder
    image = args.config.parent / "images" / config["imageUrl"].rsplit("/", 1)[1]
    if not image.is_file():
        sys.exit(f"{image} is missing, but build.yaml's imageUrl points to it")

    meta = {
        "category": config["category"],
        "changelog": changelog,
        "description": config["description"].strip(),
        "guid": config["guid"],
        "imagePath": image.name,
        "name": config["name"],
        "overview": config["overview"],
        "owner": config["owner"],
        "targetAbi": config["targetAbi"],
        "timestamp": timestamp,
        "version": args.version,
    }

    args.out.mkdir(parents=True, exist_ok=True)
    zip_path = args.out / f"holiday-collections_{args.version}.zip"
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as archive:
        for artifact in config["artifacts"]:
            source = args.bin / artifact
            if not source.is_file():
                sys.exit(f"{source} is missing: build the plugin first")
            archive.write(source, artifact)
        archive.write(image, image.name)
        archive.writestr("meta.json", json.dumps(meta, indent=2) + "\n")

    entry = {
        "version": args.version,
        "changelog": changelog,
        "targetAbi": config["targetAbi"],
        "sourceUrl": args.url,
        # Jellyfin checks the download against this MD5 before installing it
        "checksum": hashlib.md5(zip_path.read_bytes()).hexdigest(),
        "timestamp": timestamp,
    }

    earlier = []
    if args.previous and args.previous.is_file():
        for plugin in json.loads(args.previous.read_text()):
            if plugin.get("guid") == config["guid"]:
                earlier = [v for v in plugin.get("versions", []) if v.get("version") != args.version]

    manifest = [
        {
            "guid": config["guid"],
            "name": config["name"],
            "overview": config["overview"],
            "description": config["description"].strip(),
            "owner": config["owner"],
            "category": config["category"],
            "imageUrl": config["imageUrl"],
            "versions": [entry, *earlier],
        }
    ]
    (args.out / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
    print(f"{zip_path.name}: md5 {entry['checksum']}; manifest lists {len(manifest[0]['versions'])} version(s)")


if __name__ == "__main__":
    main()
