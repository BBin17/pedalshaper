#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
"${DOTNET_EXE:-dotnet}" publish -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=None -o artifacts/publish

driver_dir=artifacts/dependencies
driver_file="$driver_dir/vJoySetup.exe"
driver_sha256=ef569a3105cd301b89580f18f60c66b339e95296acf2c0dfcaf4b4bbf8ab68fe
verify_driver() {
  printf '%s  %s\n' "$driver_sha256" "$1" | shasum -a 256 -c -
}
mkdir -p "$driver_dir"
if ! test -f "$driver_file" || ! verify_driver "$driver_file"; then
  driver_download=$(mktemp "$driver_dir/vJoySetup.XXXXXX")
  trap 'rm "$driver_download"' EXIT
  curl --fail --location --silent --show-error --retry 2 --max-time 120 \
    'https://github.com/BrunnerInnovation/vJoy/releases/download/v2.2.2.0/vJoySetup_v2.2.2.0_Win10_Win11.exe' \
    --output "$driver_download"
  verify_driver "$driver_download"
  mv "$driver_download" "$driver_file"
  trap - EXIT
fi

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
