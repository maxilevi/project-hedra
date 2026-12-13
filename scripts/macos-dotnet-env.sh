# Sourced after entering the repository root. Profiles do not change the system SDK.
hedra_dotnet="${HEDRA_DOTNET:-dotnet}"
if [[ -z "${HEDRA_DOTNET:-}" && "${HEDRA_TARGET_FRAMEWORK:-}" == net10.0 && -x "$PWD/.macos-build/dotnet10-sdk/dotnet" ]]; then
  hedra_dotnet="$PWD/.macos-build/dotnet10-sdk/dotnet"
fi
hedra_dotnet=$(command -v "$hedra_dotnet")
export PATH="$(dirname "$hedra_dotnet"):$PATH"
# Keep one argument even for the default profile: macOS Bash 3.2 treats an empty
# array as unset under `set -u`. An empty property retains each project's target.
hedra_framework_args=("-p:HedraTargetFramework=${HEDRA_TARGET_FRAMEWORK:-}")
hedra_game_tfm="${HEDRA_TARGET_FRAMEWORK:-netcoreapp6.0}"
hedra_tool_tfm="${HEDRA_TARGET_FRAMEWORK:-net6.0}"
