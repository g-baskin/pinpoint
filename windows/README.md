# Pinpoint for Windows

A Windows version of Pinpoint, built with C# / .NET 8 and WPF. It's a preview: it hasn't been tested on Windows yet. Download it from the releases page as `Pinpoint-Windows-<version>-x64.zip` or `-arm64.zip`.

## Layout

- `src/Pinpoint.Core`: app logic with no Windows-only dependencies, so it builds and is tested on any OS. It covers markup, the capture library, sensitive-data detection, AI providers and the editing agent, guides, handoff text, scroll stitching and UI region detection.
- `tests/Pinpoint.Core.Tests`: xUnit tests for the core.
- `src/Pinpoint.App`: the WPF app, at feature parity with the macOS app. It captures an area, a window or panel, a full screen, all screens, or a scrolling area (Ctrl+Shift+1 to 5, or the taskbar-corner icon). Captures open in the editor: every markup tool, quick styles, notes (typed or spoken), crop, undo, copy, export, handoff and the AI assistant. The library has search, auto-naming and guides. Settings covers every AI provider (including Sign in with ChatGPT), capture options, redact words and dictation.

Build the app on Windows with `dotnet run --project windows/src/Pinpoint.App`. It also compiles on macOS and Linux (`EnableWindowsTargeting`), but only runs on Windows 10 (2004) or later.

Windows-specific pieces plug in through small interfaces: `IVisionEngine` (Windows OCR and face detection), `IImageCodec` (Windows Imaging Component), `ITextMeasurer` (WPF text layout) and `ISecretStore` (DPAPI, already in the core).

## Where data lives

- Captures: `%USERPROFILE%\Pictures\Pinpoint\<UUID>\` with `original.png`, `rendered.png`, `thumb.png` and `meta.json` (the same `meta.json` format as the macOS app).
- Settings: `%LOCALAPPDATA%\Pinpoint\settings.json`.
- API keys and sign-in tokens: `%LOCALAPPDATA%\Pinpoint\Secrets\`, each file encrypted with Windows DPAPI for your Windows account.
- Log: `%LOCALAPPDATA%\Pinpoint\Logs\pinpoint.log`.

Changing these paths orphans users' data, so a change needs a migration.

## Differences from the macOS app

- Highlights are a translucent wash; WPF has no multiply blend.
- Built-in dictation uses Windows speech recognition, which needs Online speech recognition turned on in Windows privacy settings and always uses the default microphone. Windows voice typing (Win+H) and other dictation apps type into the note box too.
- Captures need no permission prompt on Windows.
- There's no screen recording, capture delay or pointer setting on Windows yet.

## Checks

Install the .NET 8 SDK, then run `windows/scripts/check.sh`, or `dotnet test windows/Pinpoint.Windows.sln`. The repository's `scripts/check.sh` runs it too when .NET is installed.

## Release build

`windows/scripts/release.sh` builds `dist/Pinpoint-Windows-<version>-x64.zip` and `-arm64.zip`, each with a `.sha256` checksum. They're self-contained, so nothing else needs installing. The version comes from `CFBundleShortVersionString` in `Resources/Info.plist`, so both apps share one number. The zips aren't code-signed yet, so SmartScreen warns on first launch; the `READ ME FIRST.txt` inside explains "More info > Run anyway".
