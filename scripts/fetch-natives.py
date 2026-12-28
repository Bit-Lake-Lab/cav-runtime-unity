#!/usr/bin/env python3
"""Put the runtime's libraries named in natives.json into the package
(Runtime/Plugins), checked against their SHA-256 and the commit they were built from.

Usage: python3 scripts/fetch-natives.py [--from DIR] [--platform NAME ...]

--from takes the archives from a folder instead of downloading them. --platform fetches
only those platforms (all by default; "host" is this machine's).
"""
import argparse
import hashlib
import json
import platform as host
import shutil
import sys
import tarfile
import tempfile
import urllib.request
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PLUGINS = ROOT / "com.bitlakelab.cav-runtime" / "Runtime" / "Plugins"
HOST = {"Darwin": "macos-arm64", "Windows": "windows-x64", "Linux": "linux-x64"}


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


class Archive:
    """The files of a .tar.gz or a .zip, by the end of their path."""

    def __init__(self, path: Path):
        self.zip = zipfile.ZipFile(path) if path.suffix == ".zip" else None
        self.tar = None if self.zip else tarfile.open(path)
        self.names = self.zip.namelist() if self.zip else self.tar.getnames()

    def open(self, member: str):
        name = next(n for n in self.names if n == member or n.endswith("/" + member))
        return self.zip.open(name) if self.zip else self.tar.extractfile(name)

    def close(self) -> None:
        (self.zip or self.tar).close()


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--from", dest="source", type=Path)
    ap.add_argument("--platform", action="append")
    args = ap.parse_args()
    spec = json.loads((ROOT / "natives.json").read_text())
    wanted = [HOST[host.system()] if p == "host" else p for p in args.platform or spec["platforms"]]
    with tempfile.TemporaryDirectory() as tmp:
        for name in wanted:
            info = spec["platforms"][name]
            file = info["url"].rsplit("/", 1)[1]
            path = (args.source or Path(tmp)) / file
            if not args.source:
                print(f"downloading {file}")
                with urllib.request.urlopen(info["url"]) as r, path.open("wb") as f:
                    shutil.copyfileobj(r, f)
            got = sha256(path)
            if got != info["sha256"]:
                print(f"{file}: checksum {got}, natives.json pins {info['sha256']}", file=sys.stderr)
                return 1
            archive = Archive(path)
            built = archive.open("BUILT_FROM").read().decode().strip()
            if built != spec["built_from"]:
                archive.close()
                print(f"{file}: built from {built}, natives.json says {spec['built_from']}", file=sys.stderr)
                return 1
            target = PLUGINS / info["plugin"]
            target.parent.mkdir(parents=True, exist_ok=True)
            with archive.open(info["member"]) as r, target.open("wb") as f:
                shutil.copyfileobj(r, f)
            print(f"{name}: {info['plugin']} ({target.stat().st_size // 1000000} MB)")
            archive.close()
            if not args.source:
                path.unlink()
    return 0


if __name__ == "__main__":
    sys.exit(main())
