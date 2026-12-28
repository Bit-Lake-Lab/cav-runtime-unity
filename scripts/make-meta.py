#!/usr/bin/env python3
"""Write the .meta file of everything in the package: its GUID, which never changes for a path,
and, for the native libraries, the platforms each is for.

Usage: python3 scripts/make-meta.py [--check]     (--check: only say what is missing or stale)
"""
import hashlib
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PACKAGE = ROOT / "com.bitlakelab.cav-runtime"

FOOT = "  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
# The build targets Unity writes in a plugin's .meta, with the settings of one that is off.
OFF = [
    ("Android: Android", "Android", {"CPU": "ARMv7"}),
    ("Any: ", None, {}),
    ("Editor: Editor", "Editor", {"CPU": "AnyCPU", "DefaultValueInitialized": "true", "OS": "AnyOS"}),
    ("Standalone: Linux64", "Linux64", {"CPU": "None"}),
    ("Standalone: OSXUniversal", "OSXUniversal", {"CPU": "None"}),
    ("Standalone: Win", "Win", {"CPU": "None"}),
    ("Standalone: Win64", "Win64", {"CPU": "None"}),
    ("iPhone: iOS", "iOS", {"AddToEmbeddedBinaries": "false", "CPU": "AnyCPU", "CompileFlags": "", "FrameworkDependencies": ""}),
]
ON = {
    "macOS": {"Editor": {"CPU": "ARM64", "OS": "OSX"}, "OSXUniversal": {"CPU": "ARM64"}},
    "Windows": {"Editor": {"CPU": "x86_64", "OS": "Windows"}, "Win64": {"CPU": "x86_64"}},
    "Linux": {"Editor": {"CPU": "x86_64", "OS": "Linux"}, "Linux64": {"CPU": "x86_64"}},
    "Android": {"Android": {"CPU": "ARM64"}},
    "iOS": {"iOS": {"CPU": "ARM64", "FrameworkDependencies": "CoreFoundation;CoreGraphics;Metal;QuartzCore;"}},
}


def guid(path: Path) -> str:
    # The repository's first name: changing it would change every GUID, and break the projects that use them.
    return hashlib.md5(("cav-unity/" + path.relative_to(PACKAGE).as_posix()).encode()).hexdigest()


def plugin(on: dict) -> str:
    out = ["PluginImporter:", "  externalObjects: {}", "  serializedVersion: 2", "  iconMap: {}", "  executionOrder: {}",
           "  defineConstraints: []", "  isPreloaded: 0", "  isOverridable: 0", "  isExplicitlyReferenced: 0",
           "  validateReferences: 1", "  platformData:", "  - first:", "      : Any", "    second:", "      enabled: 0", "      settings:"]
    out += [f"        Exclude {name}: {0 if name in on else 1}" for _, name, _ in OFF if name]
    for first, name, settings in OFF:
        out += ["  - first:", f"      {first}", "    second:", f"      enabled: {1 if name in on else 0}"]
        settings = {**settings, **on.get(name, {})}
        out += ["      settings:"] + [f"        {k}: {v}" for k, v in settings.items()] if settings else ["      settings: {}"]
    return "\n".join(out) + "\n"


def meta(path: Path, folder: bool) -> str:
    head = f"fileFormatVersion: 2\nguid: {guid(path)}\n"
    default = "  externalObjects: {}\n" + FOOT
    if folder:
        return head + "folderAsset: yes\nDefaultImporter:\n" + default
    parts = path.relative_to(PACKAGE).parts
    if parts[:2] == ("Runtime", "Plugins"):
        return head + plugin(ON[parts[2]]) + FOOT
    if path.name == "package.json":
        return head + "PackageManifestImporter:\n" + default
    if path.suffix == ".cs":
        return head + ("MonoImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  defaultReferences: []\n"
                       "  executionOrder: 0\n  icon: {instanceID: 0}\n") + FOOT
    if path.suffix == ".asmdef":
        return head + "AssemblyDefinitionImporter:\n" + default
    return head + "TextScriptImporter:\n" + default


def wanted() -> dict:
    """Every .meta the package must have: its path to its text."""
    natives = {PACKAGE / "Runtime" / "Plugins" / p["plugin"]
               for p in json.loads((ROOT / "natives.json").read_text())["platforms"].values()}
    files = {p for p in PACKAGE.rglob("*") if p.is_file() and p.suffix != ".meta" and not p.name.startswith(".")} | natives
    out = {}
    for f in files:
        # Unity does not import folders whose name ends in "~"; a sample's own files are, once copied.
        rel = f.relative_to(PACKAGE).parts
        if rel[0] == "Documentation~":
            continue
        out[Path(f"{f}.meta")] = meta(f, False)
        for d in f.parents:
            if d == PACKAGE or d.name.endswith("~"):
                break
            out[Path(f"{d}.meta")] = meta(d, True)
    return out


def main() -> int:
    check = "--check" in sys.argv[1:]
    want = wanted()
    stale = [p for p in PACKAGE.rglob("*.meta") if p not in want]
    wrong = [p for p, text in want.items() if not p.exists() or p.read_text() != text]
    for p in stale + wrong:
        print(("stale: " if p in stale else "missing or different: ") + str(p.relative_to(ROOT)))
        if check:
            continue
        if p in stale:
            p.unlink()
        else:
            p.parent.mkdir(parents=True, exist_ok=True)
            p.write_text(want[p])
    link = guid(PACKAGE / "Runtime" / "link.xml")
    if link not in (PACKAGE / "Editor" / "CavBuild.cs").read_text():
        print(f"Editor/CavBuild.cs: LinkXmlGuid must be {link}")
        return 1
    return 1 if check and (stale or wrong) else 0


if __name__ == "__main__":
    sys.exit(main())
