#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
[[ "$(uname -s)" == Darwin ]] || { echo 'Run this script on macOS.' >&2; exit 1; }
hedra_check_app="${1:-$PWD/.macos-build/Project Hedra.app}"
hedra_check_bin="$hedra_check_app/Contents/MacOS"
hedra_check_regression="${2:-}"
[[ -z "$hedra_check_regression" || "$hedra_check_regression" == --regression ]] || { echo 'Unknown check option.' >&2; exit 1; }
[[ -f "$hedra_check_bin/Hedra.runtimeconfig.json" ]] || { echo 'Build the app bundle first.' >&2; exit 1; }
hedra_check_app="$(cd "$hedra_check_app" && pwd -P)"
hedra_check_bin="$hedra_check_app/Contents/MacOS"
hedra_check_major=$(python3 -c 'import json,sys; r=json.load(open(sys.argv[1]))["runtimeOptions"]; f=r.get("includedFrameworks",[r.get("framework",{})])[0]; print(f["version"].split(".")[0])' "$hedra_check_bin/Hedra.runtimeconfig.json")
if [[ "$hedra_check_major" != 6 && -z "${HEDRA_TARGET_FRAMEWORK:-}" ]]; then
  HEDRA_TARGET_FRAMEWORK="net$hedra_check_major.0"
fi
source scripts/macos-dotnet-env.sh
export HEDRA_EXPECT_RUNTIME_MAJOR="$hedra_check_major"
DOTNET_ROLL_FORWARD=Major "$hedra_dotnet" build utilities/BundleCheck/BundleCheck.csproj -c Release "${hedra_framework_args[@]}" \
  -p:HedraBundleDirectory="$hedra_check_bin" --nologo --verbosity quiet
DOTNET_ROLL_FORWARD=Major "$hedra_dotnet" build utilities/FramePipelineCheck/FramePipelineCheck.csproj -c Release "${hedra_framework_args[@]}" \
  -p:Platform=AnyCPU --nologo --verbosity quiet
if [[ "$hedra_check_regression" == --regression ]]; then
  hedra_check_mesh_baseline="${HEDRA_MESH_BASELINE_NATIVE:-$PWD/.macos-build/validation/libhedracore-before-blacklist.dylib}"
  hedra_check_noise_baseline="${HEDRA_NOISE_BASELINE_NATIVE:-$PWD/.macos-build/validation/libhedracore-before-native-edge-kernels.dylib}"
  [[ -f "$hedra_check_mesh_baseline" && -f "$hedra_check_noise_baseline" ]] || {
    echo 'Full regression requires saved native mesh/noise reference libraries; set HEDRA_MESH_BASELINE_NATIVE and HEDRA_NOISE_BASELINE_NATIVE.' >&2
    exit 1
  }
  DOTNET_ROLL_FORWARD=Major "$hedra_dotnet" build HedraTests/HedraTests.csproj -c Release "${hedra_framework_args[@]}" -p:Platform=AnyCPU --nologo --verbosity quiet
  DOTNET_ROLL_FORWARD=Major "$hedra_dotnet" build utilities/BundleRegressionCheck/BundleRegressionCheck.csproj -c Release "${hedra_framework_args[@]}" --nologo --verbosity quiet
fi
mkdir -p .macos-build/validation
hedra_check_stage=$(mktemp -d "$PWD/.macos-build/validation/bundle-runtime-check-XXXXXX")
trap 'rm -rf "$hedra_check_stage"' EXIT
# Reflink the self-contained runtime; never add validation tools to the app itself.
cp -cR "$hedra_check_app" "$hedra_check_stage/Project Hedra.app"
hedra_check_runtime="$hedra_check_stage/Project Hedra.app/Contents/MacOS"
cp "utilities/BundleCheck/bin/Release/$hedra_tool_tfm/BundleCheck.dll" "$hedra_check_runtime/"
cp "utilities/FramePipelineCheck/bin/Release/$hedra_tool_tfm/FramePipelineCheck.dll" "$hedra_check_runtime/"
# includedFrameworks selects this bundle's flat self-contained runtime, not the SDK runtime.
"$hedra_dotnet" exec --runtimeconfig "$hedra_check_runtime/Hedra.runtimeconfig.json" \
  --depsfile "$hedra_check_runtime/Hedra.deps.json" "$hedra_check_runtime/BundleCheck.dll" \
  "$hedra_check_runtime" "$PWD"
"$hedra_dotnet" exec --runtimeconfig "$hedra_check_runtime/Hedra.runtimeconfig.json" \
  --depsfile "$hedra_check_runtime/Hedra.deps.json" "$hedra_check_runtime/FramePipelineCheck.dll" \
  "$PWD" 129 73 "$hedra_check_runtime"
if [[ "$hedra_check_regression" == --regression ]]; then
  hedra_check_tests="$PWD/HedraTests/bin/Release/$hedra_game_tfm"
  # Keep packaged game/runtime assemblies. Add only missing test dependencies.
  for hedra_check_dll in "$hedra_check_tests"/*.dll; do
    [[ -e "$hedra_check_runtime/$(basename "$hedra_check_dll")" ]] || cp "$hedra_check_dll" "$hedra_check_runtime/"
  done
  cp "$hedra_check_tests/test_model.xml" "$hedra_check_runtime/"
  cp -R "$hedra_check_tests/Shaders" "$hedra_check_runtime/"
  cp "utilities/BundleRegressionCheck/bin/Release/$hedra_tool_tfm/BundleRegressionCheck.dll" "$hedra_check_runtime/"
  hedra_check_status=0
  HEDRA_GL_INDEX_UPLOAD_CHECK=1 HEDRA_GL_MODEL_OUTLINE_CHECK=1 HEDRA_GL_GROUPED_SHADOW_CHECK=1 \
  HEDRA_GL_PARTICLE_CHECK=1 HEDRA_GL_BUFFER_CACHE_CHECK=1 HEDRA_GL_VALUE_UNIFORM_CHECK=1 \
  HEDRA_GL_SSR_CHECK=1 HEDRA_GL_DRAW_CHECK=1 HEDRA_GL_SSAO_CHECK=1 HEDRA_GL_UNIFORM_CHECK=1 \
  HEDRA_GL_LIGHT_CHECK=1 HEDRA_GL_SHADOW_CHECK=1 HEDRA_VERIFY_MESH_CELLS=1 \
  HEDRA_MESH_BASELINE_NATIVE="$hedra_check_mesh_baseline" \
  HEDRA_NOISE_BASELINE_NATIVE="$hedra_check_noise_baseline" \
    "$hedra_dotnet" exec --runtimeconfig "$hedra_check_runtime/Hedra.runtimeconfig.json" \
    --depsfile "$hedra_check_runtime/Hedra.deps.json" "$hedra_check_runtime/BundleRegressionCheck.dll" \
    "$hedra_check_runtime/HedraTests.dll" "$PWD/utilities/BundleCheck/regression-filter.txt" 641 || hedra_check_status=$?
  cp "$hedra_check_runtime/bundle-regression-result.xml" .macos-build/validation/bundle-regression-result.xml
  exit "$hedra_check_status"
fi
