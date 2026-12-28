#!/usr/bin/env python3
"""Write the release: dist/com.bitlakelab.cav-runtime-<version>.tgz (Package Manager > Install package
from tarball), dist/cav-runtime-unity-<version>.unitypackage (double click) and SHA256SUMS.
Run scripts/fetch-natives.py first.

Usage: python3 scripts/package.py [--out DIR] [--allow-missing-functions]

A library without one of the functions the C# calls is refused: on iOS the game would not link.
"""
import argparse
import gzip
import hashlib
import io
import json
import re
import subprocess
import sys
import tarfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PACKAGE = ROOT / "com.bitlakelab.cav-runtime"
SAMPLES = "Assets/Samples/CAV Runtime"


class Tar:
    """A .tar.gz whose bytes depend on its files only."""

    def __init__(self, path: Path):
        self.gz = gzip.GzipFile(filename="", mode="wb", fileobj=path.open("wb"), compresslevel=6, mtime=0)
        self.tar = tarfile.open(fileobj=self.gz, mode="w", format=tarfile.USTAR_FORMAT)

    def add(self, name: str, data) -> None:
        info = tarfile.TarInfo(name)
        info.mode = 0o644
        info.mtime = 499162500  # what npm pack writes
        if isinstance(data, Path):
            info.size = data.stat().st_size
            with data.open("rb") as f:
                self.tar.addfile(info, f)
        else:
            info.size = len(data)
            self.tar.addfile(info, io.BytesIO(data))

    def close(self) -> None:
        self.tar.close()
        raw = self.gz.fileobj
        self.gz.close()
        raw.close()


def problems(version: str) -> list:
    out = []
    constant = re.search(r'Version = "([^"]+)"', (PACKAGE / "Runtime/Core/CavRuntime.cs").read_text()).group(1)
    if constant != version:
        out.append(f"CavRuntime.Version is {constant}, package.json says {version}")
    if f"## [{version}]" not in (ROOT / "CHANGELOG.md").read_text():
        out.append(f"CHANGELOG.md has no section [{version}]")
    for name in ("LICENSE.md", "LICENSE-BINARIES.md", "CHANGELOG.md"):
        source = ROOT / ("LICENSE" if name == "LICENSE.md" else name)
        if (PACKAGE / name).read_text() != source.read_text():
            out.append(f"{name} in the package differs from {source.name}: copy it again")
    if not (PACKAGE / "Third-Party Notices.txt").exists():
        out.append("the package has no Third-Party Notices.txt: run scripts/fetch-natives.py")
    return out


def missing_functions(spec: dict) -> list:
    called = set(re.findall(r"extern \w+ (cavs_mesh_\w+)\(", (PACKAGE / "Runtime/Core/Native.cs").read_text()))
    out = []
    for name, info in spec["platforms"].items():
        lib = PACKAGE / "Runtime/Plugins" / info["plugin"]
        if not lib.exists():
            sys.exit(f"{lib.relative_to(ROOT)} is not there: run scripts/fetch-natives.py")
        found = {f.decode() for f in re.findall(rb"cavs_mesh_[a-z_]+", lib.read_bytes())}
        out += [f"{name}: the library has no {f}" for f in sorted(called - found)]
    return out


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", type=Path, default=ROOT / "dist")
    ap.add_argument("--allow-missing-functions", action="store_true", help="for a trial package with an older runtime")
    args = ap.parse_args()
    version = json.loads((PACKAGE / "package.json").read_text())["version"]
    if subprocess.run([sys.executable, str(ROOT / "scripts/make-meta.py"), "--check"]).returncode:
        sys.exit("run scripts/make-meta.py")
    if bad := problems(version):
        sys.exit("\n".join(bad))
    if missing := missing_functions(json.loads((ROOT / "natives.json").read_text())):
        print("\n".join(missing), file=sys.stderr)
        if not args.allow_missing_functions:
            return 1

    args.out.mkdir(parents=True, exist_ok=True)
    files = sorted(p for p in PACKAGE.rglob("*") if p.is_file() and not p.name.startswith("."))
    tgz = args.out / f"com.bitlakelab.cav-runtime-{version}.tgz"
    out = Tar(tgz)
    for f in files:
        out.add("package/" + f.relative_to(PACKAGE).as_posix(), f)
    out.close()

    # A .unitypackage holds a folder for each asset, named by its GUID. Its assets go to Packages/, so
    # Unity takes them for an embedded package and installs its dependencies; the samples, to Assets/.
    unitypackage = args.out / f"cav-runtime-unity-{version}.unitypackage"
    out = Tar(unitypackage)
    for m in (f for f in files if f.suffix == ".meta"):
        asset = m.with_suffix("")
        rel = asset.relative_to(PACKAGE).as_posix()
        path = f"{SAMPLES}/{rel[len('Samples~/'):]}" if rel.startswith("Samples~/") else f"Packages/{PACKAGE.name}/{rel}"
        guid = re.search(r"^guid: (\w{32})$", m.read_text(), re.M).group(1)
        if asset.is_file():
            out.add(f"{guid}/asset", asset)
        out.add(f"{guid}/asset.meta", m)
        out.add(f"{guid}/pathname", path.encode())
    out.close()

    with (args.out / "SHA256SUMS").open("w") as sums:
        for p in (tgz, unitypackage):
            with p.open("rb") as f:
                sums.write(f"{hashlib.file_digest(f, 'sha256').hexdigest()}  {p.name}\n")
            print(f"{p.name}: {p.stat().st_size / 1e6:.0f} MB")
    return 0


if __name__ == "__main__":
    sys.exit(main())
