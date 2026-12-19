#!/usr/bin/env python3
"""Build a real release ZIP and derive its Jellyfin catalog checksum."""
import argparse
import hashlib
import json
from datetime import datetime, timezone
from pathlib import Path
import re
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
GUID = "e43cbdbc-a65f-4f34-8898-b7d08ac7ec26"


def release_notes(version, changelog):
    """Extract one version's actual notes as plain text for Jellyfin's catalog."""
    headings = list(re.finditer(r"^##\s+(.+)$", changelog, re.MULTILINE))
    matches = [index for index, heading in enumerate(headings)
               if heading.group(1).split()[0] == version]
    if len(matches) != 1:
        raise ValueError(f"Expected exactly one CHANGELOG.md section for {version}")
    index = matches[0]
    end = headings[index + 1].start() if index + 1 < len(headings) else len(changelog)
    notes = changelog[headings[index].end():end].strip()
    notes = re.sub(r"\[([^\]]+)\]\(([^)]+)\)", r"\1 (\2)", notes)
    notes = re.sub(r"(?m)^#{1,6}\s+", "", notes)
    notes = re.sub(r"(?m)^\s*[*+]\s+", "- ", notes)
    notes = notes.replace("**", "").replace("__", "").replace("`", "")
    if re.search(r"<[^>]+>", notes):
        raise ValueError(f"Release notes for {version} must not contain HTML")
    notes = notes.strip()
    if not notes or re.search(
        r"(?im)^\s*(?:[-*]\s*)?(?:see\s+(?:changelog\.md|(?:the\s+)?release notes)|tbd\b|todo\b|coming soon\b)", notes
    ):
        raise ValueError(f"Missing actual release notes for {version}")
    return notes


def update_catalog_notes(catalog, changelog):
    """Update only changelog fields; retain historical package identities and hashes."""
    for plugin in catalog:
        if plugin["guid"] == GUID:
            for version in plugin["versions"]:
                version["changelog"] = release_notes(version["version"], changelog)
    return catalog


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", required=True, help="Four-part release version, e.g. 0.1.5.0")
    args = parser.parse_args()
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)", args.version):
        parser.error("--version must contain four nonnegative integer components")
    if any(int(component) > 65534 for component in args.version.split(".")):
        parser.error("version components must be at most 65534")

    changelog = (ROOT / "CHANGELOG.md").read_text()
    try:
        notes = release_notes(args.version, changelog)
        catalog = update_catalog_notes(json.loads((ROOT / "manifest.json").read_text()), changelog)
    except ValueError as error:
        parser.error(str(error))
    plugin = next(entry for entry in catalog if entry["guid"] == GUID)
    out = ROOT / "dist"
    out.mkdir(exist_ok=True)
    archive = out / f"triggerguard_{args.version}.zip"
    thumbnail = ROOT / "assets/trigger-guard-plugin.png"
    logo = ROOT / "assets/trigger-guard-logo.png"
    vector = ROOT / "assets/trigger-guard-logo.svg"
    for asset in (thumbnail, logo, vector):
        if not asset.is_file():
            parser.error(f"Missing release artwork: {asset}")
    plugin["imageUrl"] = f"https://github.com/forntoh/jellyfin-plugin-triggerguard/releases/download/v{args.version}/{thumbnail.name}"
    # A preceding test/build may have cached compiler output with a local PDB
    # path. Clean before publishing so release debug flags cannot reuse that DLL.
    subprocess.run([
        "dotnet", "clean", str(ROOT / "Jellyfin.Plugin.TriggerGuard/Jellyfin.Plugin.TriggerGuard.csproj"),
        "--configuration", "Release",
    ], cwd=ROOT, check=True)
    with tempfile.TemporaryDirectory(prefix="triggerguard-publish-") as temp:
        subprocess.run([
            "dotnet", "publish", str(ROOT / "Jellyfin.Plugin.TriggerGuard/Jellyfin.Plugin.TriggerGuard.csproj"),
            "--configuration", "Release", "--output", temp, "--no-self-contained",
            "-p:DebugType=None", "-p:DebugSymbols=false",
            f"-p:Version={args.version}", f"-p:AssemblyVersion={args.version}",
            f"-p:FileVersion={args.version}",
        ], cwd=ROOT, check=True)
        assembly = Path(temp) / "Jellyfin.Plugin.TriggerGuard.dll"
        if not assembly.is_file():
            raise RuntimeError("Publish did not produce the plugin assembly")
        # Jellyfin provides its own runtime/server assemblies. The plugin currently
        # has no private runtime dependencies; update this allowlist if that changes.
        with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_DEFLATED) as package:
            for source in (assembly, thumbnail, ROOT / "LICENSE", ROOT / "THIRD_PARTY_NOTICES.md"):
                info = zipfile.ZipInfo(source.name, date_time=(1980, 1, 1, 0, 0, 0))
                info.compress_type = zipfile.ZIP_DEFLATED
                info.external_attr = 0o644 << 16
                package.writestr(info, source.read_bytes())
    for asset in (thumbnail, logo, vector):
        (out / asset.name).write_bytes(asset.read_bytes())
    checksum = hashlib.md5(archive.read_bytes(), usedforsecurity=False).hexdigest()
    archive.with_suffix(".md5").write_text(checksum + "\n")
    entry = {
        "version": args.version,
        "changelog": notes,
        "targetAbi": "12.0.0.0",
        "sourceUrl": f"https://github.com/forntoh/jellyfin-plugin-triggerguard/releases/download/v{args.version}/{archive.name}",
        "checksum": checksum,
        "timestamp": datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z"),
    }
    plugin["versions"] = [entry] + [v for v in plugin["versions"] if v["version"] != args.version]
    plugin["versions"].sort(key=lambda v: tuple(map(int, v["version"].split("."))), reverse=True)
    (out / "manifest.json").write_text(json.dumps(catalog, indent=2) + "\n")
    print(f"Created {archive.name}, {archive.with_suffix('.md5').name}, and manifest.json in {out}")


if __name__ == "__main__":
    main()
