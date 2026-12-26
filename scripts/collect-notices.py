# SPDX-License-Identifier: GPL-2.0-only
"""Include license files from the actual published packages, also for offline builds."""
import json
from pathlib import Path
import shutil
import sys

root = Path(__file__).resolve().parents[1]
stage = Path(sys.argv[1])
dest = stage / "Licenses"
shutil.copytree(root / "LICENSES", dest)
folders = json.loads((root / "MacEngine/obj/project.assets.json").read_text())["packageFolders"]
libraries = json.loads((stage / "garbro-cli.deps.json").read_text())["libraries"]


def copy_notice(package, version, source):
    for folder in folders:
        path = Path(folder) / package.lower() / version / source
        if path.is_file():
            shutil.copyfile(path, dest / f"{package}-{version}-{source}")
            return
    raise FileNotFoundError(f"Missing {source} for {package} {version}")


for identifier, metadata in libraries.items():
    name, version = identifier.split("/")
    if name.startswith("runtimepack.Microsoft.NETCore.App.Runtime."):
        runtime = name.split(".", 1)[1]
        copy_notice(runtime, version, "LICENSE.TXT")
        copy_notice(runtime, version, "THIRD-PARTY-NOTICES.TXT")
    elif name.startswith("System."):
        copy_notice(name, version, "THIRD-PARTY-NOTICES.TXT")
    elif name == "CommunityToolkit.HighPerformance":
        copy_notice(name, version, "ThirdPartyNotices.txt")
        if not (dest / (name + ".txt")).is_file():
            raise FileNotFoundError(f"Missing MIT license for {identifier}")
    elif name == "NVorbis":
        copy_notice(name, version, "LICENSE")
    elif metadata["type"] == "package" and not (dest / (name + ".txt")).is_file():
        raise FileNotFoundError(f"Add a license notice for {identifier} in LICENSES/")
