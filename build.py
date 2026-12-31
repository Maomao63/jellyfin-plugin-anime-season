#!/usr/bin/env python3
"""Builds a plugin and keeps manifest.json, the list Jellyfin reads.

  python3 build.py <plugin>                 dist/<plugin>_<version>.zip, installable by Jellyfin
  python3 build.py <plugin> --manifest      also adds the zip as a new version to manifest.json
  python3 build.py <plugin> --version       prints the version

<plugin> is the name of a folder with a build.json. The version comes from its .csproj.
"""
import datetime
import hashlib
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys
import zipfile

ROOT = pathlib.Path(__file__).resolve().parent
REPOSITORY = "Maomao63/jellyfin-plugin-anime-season"


def now():
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def project_of(plugin):
    projects = list((ROOT / plugin / "src").glob("*/*.csproj"))
    if len(projects) != 1:
        sys.exit(f"{plugin}: expected one project in src/, found {len(projects)}")
    return projects[0]


def version_of(project):
    return re.search(r"<Version>(.*?)</Version>", project.read_text()).group(1)


def build(plugin, info, project, version):
    work = ROOT / "dist" / plugin
    shutil.rmtree(work, ignore_errors=True)
    env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    subprocess.run(["dotnet", "publish", project, "-c", "Release", "-o", work / "out", "--nologo"], check=True, env=env)
    library = project.stem + ".dll"
    meta = {key: info[key] for key in ("category", "changelog", "description", "guid", "name", "overview", "owner", "targetAbi")}
    meta |= {"timestamp": now(), "version": version, "status": "Active", "autoUpdate": True, "imagePath": "", "assemblies": [library]}
    target = ROOT / "dist" / f"{plugin}_{version}.zip"
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as archive:  # files at the root, like JPRM does it
        archive.write(work / "out" / library, library)
        archive.write(ROOT / plugin / "logo.png", "logo.png")
        archive.writestr("meta.json", json.dumps(meta, indent=2, ensure_ascii=False))
    shutil.rmtree(work)
    return target


def add_to_manifest(plugin, info, version, archive):
    path = ROOT / "manifest.json"
    manifest = json.loads(path.read_text()) if path.exists() else []
    entry = next((p for p in manifest if p["guid"] == info["guid"]), None)
    if entry is None:
        entry = {"guid": info["guid"], "versions": []}
        manifest.append(entry)
    entry |= {key: info[key] for key in ("name", "description", "overview", "owner", "category")}
    entry["imageUrl"] = f"https://raw.githubusercontent.com/{REPOSITORY}/main/{plugin}/logo.png"
    release = {
        "version": version,
        "changelog": info["changelog"],
        "targetAbi": info["targetAbi"],
        "sourceUrl": f"https://github.com/{REPOSITORY}/releases/download/{plugin}-v{version}/{archive.name}",
        "checksum": hashlib.md5(archive.read_bytes()).hexdigest(),  # the format Jellyfin expects
        "timestamp": now(),
    }
    entry["versions"] = [release] + [v for v in entry["versions"] if v["version"] != version]
    manifest.sort(key=lambda p: p["name"])  # the badges in the READMEs go by position
    path.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n")


def main():
    arguments = sys.argv[1:]
    if not arguments or not (ROOT / arguments[0] / "build.json").is_file():
        sys.exit(__doc__)
    plugin = arguments[0]
    info = json.loads((ROOT / plugin / "build.json").read_text())
    project = project_of(plugin)
    version = version_of(project)
    if "--version" in arguments:
        print(version)
        return
    archive = build(plugin, info, project, version)
    if "--manifest" in arguments:
        add_to_manifest(plugin, info, version, archive)
    print(f"Built {archive.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
