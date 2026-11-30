#!/bin/bash
# Builds the Windows version's projects (warnings are errors) and runs its tests. Works on macOS, Linux and Windows (Git Bash).
# Usage: windows/scripts/check.sh
set -euo pipefail
cd "$(dirname "$0")/.."
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
  export PATH="$HOME/.dotnet:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
echo "== windows: build and test"
dotnet test Pinpoint.Windows.sln --nologo -v quiet
