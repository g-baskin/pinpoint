#!/bin/bash
# Builds the Windows downloads into dist/: self-contained zips for x64 and Arm64 (no .NET install needed) and their SHA-256 checksums.
# The version comes from CFBundleShortVersionString in Resources/Info.plist, so both apps carry the same number.
# Usage: windows/scripts/release.sh
set -euo pipefail
cd "$(dirname "$0")/../.."
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
  export PATH="$HOME/.dotnet:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
command -v zip >/dev/null 2>&1 || { echo "zip is required" >&2; exit 1; }

version="$(tr -d '\n' < Resources/Info.plist | sed -n 's#.*<key>CFBundleShortVersionString</key>[[:space:]]*<string>\([^<]*\)</string>.*#\1#p')"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Couldn't read the version from Resources/Info.plist" >&2; exit 1; }

sha256() { if command -v shasum >/dev/null 2>&1; then shasum -a 256 "$1"; else sha256sum "$1"; fi; }

mkdir -p dist
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
for rid in win-x64 win-arm64; do
  echo "== Pinpoint $version for $rid"
  out="$work/$rid/Pinpoint"
  dotnet publish windows/src/Pinpoint.App -c Release -r "$rid" --self-contained true \
    -p:Version="$version" -p:DebugType=none -p:GenerateDocumentationFile=false -o "$out" --nologo -v quiet
  # The speech runtime ships native builds for every Windows architecture; keep only this zip's.
  find "$out/runtimes" -mindepth 1 -maxdepth 1 -type d ! -name "$rid" -exec rm -rf {} +
  for f in "runtimes/$rid/whisper.dll" "runtimes/$rid/ggml-whisper.dll" Whisper.net.dll Vortice.MediaFoundation.dll Vortice.Direct3D11.dll NAudio.Wasapi.dll; do
    [ -f "$out/$f" ] || { echo "Missing $f in the $rid build" >&2; exit 1; }
  done
  cat > "$out/READ ME FIRST.txt" <<TXT
Pinpoint $version for Windows ($rid)

1. Unzip this folder somewhere permanent, for example Documents\\Pinpoint.
2. Double-click Pinpoint.exe. Pinpoint lives in the taskbar corner; press Ctrl+Shift+1 to capture.

This download isn't code-signed yet, so Windows SmartScreen may say it "protected your PC".
Click "More info", then "Run anyway". Check the download against the .sha256 file from the release page first.
To update, quit Pinpoint (taskbar-corner icon > Quit) and replace this folder; your captures, settings and keys stay.
TXT
  zip_name="Pinpoint-Windows-$version-${rid#win-}.zip"
  rm -f "dist/$zip_name" "dist/$zip_name.sha256"
  (cd "$work/$rid" && zip -qr -X "$OLDPWD/dist/$zip_name" Pinpoint)
  (cd dist && sha256 "$zip_name" > "$zip_name.sha256")
  echo "dist/$zip_name ($(du -h "dist/$zip_name" | cut -f1))"
done
