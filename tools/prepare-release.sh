#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
"${DOTNET_EXE:-dotnet}" publish -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=None -o artifacts/publish
python3 - <<'PY'
from pathlib import Path
import json
import shutil

project = json.loads(Path("obj/project.assets.json").read_text(encoding="utf-8"))
notices = Path("artifacts/publish/notices")
notices.mkdir(parents=True, exist_ok=True)
for framework in project["project"]["frameworks"].values():
    versions = {
        item["name"].lower(): item["version"].strip("[]").split(",")[0]
        for item in framework["downloadDependencies"]
    }
    for package, names in {
        "microsoft.netcore.app.runtime.win-x64": ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"),
        "microsoft.windowsdesktop.app.runtime.win-x64": ("LICENSE",),
    }.items():
        if package not in versions:
            continue
        for filename in names:
            for cache in project["packageFolders"]:
                source = Path(cache) / package / versions[package] / filename
                if source.is_file():
                    shutil.copyfile(source, notices / f"{package}-{filename}.txt")
                    break
            else:
                raise SystemExit(f"Missing runtime license file {package}/{filename}")
shutil.copyfile("LICENSE", notices / "HePedalCurves-LICENSE.txt")
shutil.copyfile("THIRD-PARTY-NOTICES.txt", notices / "THIRD-PARTY-NOTICES.txt")
PY
