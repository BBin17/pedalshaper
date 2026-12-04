#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
"${DOTNET_EXE:-dotnet}" publish -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=None -o artifacts/publish

driver_dir=artifacts/dependencies
verify_driver() {
  printf '%s  %s\n' "$1" "$2" | shasum -a 256 -c -
}
mkdir -p "$driver_dir"
prepare_driver() (
  local driver_file="$driver_dir/$1" driver_sha256="$2" driver_url="$3"
  if test -f "$driver_file" && verify_driver "$driver_sha256" "$driver_file"; then
    return
  fi
  local driver_download
  driver_download=$(mktemp "$driver_file.XXXXXX")
  trap 'rm -f "$driver_download"' EXIT
  curl --fail --location --silent --show-error --retry 2 --max-time 120 "$driver_url" --output "$driver_download"
  verify_driver "$driver_sha256" "$driver_download"
  mv "$driver_download" "$driver_file"
)
prepare_driver vJoySetup.exe ef569a3105cd301b89580f18f60c66b339e95296acf2c0dfcaf4b4bbf8ab68fe \
  'https://github.com/BrunnerInnovation/vJoy/releases/download/v2.2.2.0/vJoySetup_v2.2.2.0_Win10_Win11.exe'
prepare_driver HidHideSetup.exe f4bbbcb82e6258641b887c74bc81c4c5f66e4aa811808dfc304347687b7605f6 \
  'https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe'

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
