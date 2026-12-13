#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
[[ "$(uname -s)" == Darwin ]] || { echo 'Run this script on macOS.' >&2; exit 1; }
hedra_frame_width="${1:-1920}"
hedra_frame_height="${2:-1080}"
hedra_frame_app="${3:-$PWD/.macos-build/Project Hedra.app}"
hedra_frame_bin="$hedra_frame_app/Contents/MacOS"
[[ -f "$hedra_frame_bin/Hedra.runtimeconfig.json" ]] || { echo 'Build the macOS app first.' >&2; exit 1; }
hedra_frame_bin=$(cd "$hedra_frame_bin" && pwd)
hedra_frame_app="$(dirname "$(dirname "$hedra_frame_bin")")"
hedra_frame_major=$(python3 -c 'import json,sys; r=json.load(open(sys.argv[1]))["runtimeOptions"]; f=r.get("includedFrameworks",[r.get("framework",{})])[0]; print(f["version"].split(".")[0])' "$hedra_frame_bin/Hedra.runtimeconfig.json")
if [[ "$hedra_frame_major" != 6 && -z "${HEDRA_TARGET_FRAMEWORK:-}" ]]; then
  HEDRA_TARGET_FRAMEWORK="net$hedra_frame_major.0"
fi
source scripts/macos-dotnet-env.sh
DOTNET_ROLL_FORWARD=Major "$hedra_dotnet" build utilities/WorldFrameCheck/WorldFrameCheck.csproj "${hedra_framework_args[@]}" \
  -c Release -p:Platform=AnyCPU --nologo --verbosity quiet
mkdir -p .macos-build/validation
hedra_frame_stage=$(mktemp -d "$PWD/.macos-build/validation/world-runtime-check-XXXXXX")
trap 'rm -rf "$hedra_frame_stage"' EXIT
# Use the shipped game and flat self-contained runtime without changing the app.
cp -cR "$hedra_frame_app" "$hedra_frame_stage/Project Hedra.app"
hedra_frame_runtime="$hedra_frame_stage/Project Hedra.app/Contents/MacOS"
hedra_frame_tool="$PWD/utilities/WorldFrameCheck/bin/Release/$hedra_tool_tfm"
for hedra_frame_dll in "$hedra_frame_tool"/*.dll; do
  [[ -e "$hedra_frame_runtime/$(basename "$hedra_frame_dll")" ]] || cp "$hedra_frame_dll" "$hedra_frame_runtime/"
done
"$hedra_dotnet" exec --runtimeconfig "$hedra_frame_runtime/Hedra.runtimeconfig.json" \
  --depsfile "$hedra_frame_runtime/Hedra.deps.json" "$hedra_frame_runtime/WorldFrameCheck.dll" \
  "$PWD" "$hedra_frame_width" "$hedra_frame_height" "$hedra_frame_runtime"
