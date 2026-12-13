#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
[[ "$(uname -s)" == Darwin ]] || { echo 'Run this script on macOS.' >&2; exit 1; }
hedra_window_app="${1:-$PWD/.macos-build/Project Hedra.app}"
hedra_window_app="$(cd "$hedra_window_app" && pwd -P)"
hedra_window_bin="$hedra_window_app/Contents/MacOS"
hedra_window_major=$(python3 -c 'import json,sys; r=json.load(open(sys.argv[1]))["runtimeOptions"]; print(r.get("includedFrameworks",[r.get("framework",{})])[0]["version"].split(".")[0])' "$hedra_window_bin/Hedra.runtimeconfig.json")
if [[ "$hedra_window_major" != 6 && -z "${HEDRA_TARGET_FRAMEWORK:-}" ]]; then
  HEDRA_TARGET_FRAMEWORK="net$hedra_window_major.0"
fi
source scripts/macos-dotnet-env.sh
DOTNET_ROLL_FORWARD=Major "$hedra_dotnet" build utilities/WindowCheck/WindowCheck.csproj -c Release "${hedra_framework_args[@]}" -p:Platform=AnyCPU --nologo --verbosity quiet
DOTNET_ROLL_FORWARD=Major "$hedra_dotnet" build utilities/FramePipelineCheck/FramePipelineCheck.csproj -c Release "${hedra_framework_args[@]}" -p:Platform=AnyCPU --nologo --verbosity quiet
mkdir -p .macos-build/validation
hedra_window_stage=$(mktemp -d "$PWD/.macos-build/validation/window-check-XXXXXX")
trap 'rm -rf "$hedra_window_stage"' EXIT
cp -cR "$hedra_window_app" "$hedra_window_stage/Project Hedra.app"
hedra_window_runtime="$hedra_window_stage/Project Hedra.app/Contents/MacOS"
cp "utilities/WindowCheck/bin/Release/$hedra_tool_tfm/WindowCheck.dll" "$hedra_window_runtime/"
cp "utilities/FramePipelineCheck/bin/Release/$hedra_tool_tfm/FramePipelineCheck.dll" "$hedra_window_runtime/"
mkdir -p "$hedra_window_stage/config/Project Hedra"
HEDRA_GL_WINDOW_RESIZE_CHECK=1 XDG_CONFIG_HOME="$hedra_window_stage/config" "$hedra_dotnet" exec --runtimeconfig "$hedra_window_runtime/Hedra.runtimeconfig.json" \
  --depsfile "$hedra_window_runtime/Hedra.deps.json" "$hedra_window_runtime/FramePipelineCheck.dll" \
  "$PWD" 256 144 "$hedra_window_runtime"
mkdir -p "$hedra_window_stage/config/Project Hedra"
if [[ -f "$HOME/.config/Project Hedra/settings.cfg" ]]; then
  cp "$HOME/.config/Project Hedra/settings.cfg" "$hedra_window_stage/config/Project Hedra/"
fi
XDG_CONFIG_HOME="$hedra_window_stage/config" "$hedra_dotnet" exec --runtimeconfig "$hedra_window_runtime/Hedra.runtimeconfig.json" \
  --depsfile "$hedra_window_runtime/Hedra.deps.json" "$hedra_window_runtime/WindowCheck.dll" \
  "$PWD/.macos-build/validation/native-window" "$hedra_window_stage/config"
