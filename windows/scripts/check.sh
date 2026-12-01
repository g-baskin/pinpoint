#!/bin/bash
# Builds the Windows version's projects (warnings are errors) and runs its tests. Works on macOS, Linux and Windows (Git Bash).
# The UI tests (tests/Pinpoint.App.Tests) need Windows to run; elsewhere they're built but not run.
# Usage: windows/scripts/check.sh
set -euo pipefail
cd "$(dirname "$0")/.."
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
  export PATH="$HOME/.dotnet:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
if [ "${OS:-}" = "Windows_NT" ]; then
  echo "== windows: build and test (including UI tests)"
  dotnet test Pinpoint.Windows.sln --nologo -v quiet
else
  echo "== windows: build everything, run Core tests (UI tests only run on Windows)"
  dotnet build Pinpoint.Windows.sln --nologo -v quiet
  dotnet test tests/Pinpoint.Core.Tests --no-build --nologo -v quiet
fi
