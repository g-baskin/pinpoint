# Pinpoint for Windows

A Windows version of Pinpoint, built with C# / .NET 8 and WPF. Work in progress: capture, the editor, the library and settings work; scrolling capture and dictation come next.

## Layout

- `src/Pinpoint.Core`: app logic with no Windows-only dependencies, so it builds and is tested on any OS. It covers markup, the capture library, sensitive-data detection, AI providers and the editing agent, guides, handoff text, scroll stitching and UI region detection.
- `tests/Pinpoint.Core.Tests`: xUnit tests for the core.
- `src/Pinpoint.App`: the WPF app. It captures an area, a window or panel, a full screen or all screens (Ctrl+Shift+1 to 4, or the taskbar-corner icon). Captures open in the editor, which has every markup tool, quick styles, notes, crop, undo, copy, export and handoff, plus the AI assistant. The library window has search, auto-naming and guides. Settings covers every AI provider (including Sign in with ChatGPT), capture options and redact words. Scrolling capture and dictation are still to come.

Build the app on Windows with `dotnet run --project windows/src/Pinpoint.App`. It also compiles on macOS and Linux (`EnableWindowsTargeting`), but only runs on Windows 10 (2004) or later.

Windows-specific pieces plug in through small interfaces: `IVisionEngine` (Windows OCR and face detection), `IImageCodec` (Windows Imaging Component), `ITextMeasurer` (WPF text layout) and `ISecretStore` (DPAPI, already in the core).

## Where data lives

- Captures: `%USERPROFILE%\Pictures\Pinpoint\<UUID>\` with `original.png`, `rendered.png`, `thumb.png` and `meta.json` (the same `meta.json` format as the macOS app).
- Settings: `%LOCALAPPDATA%\Pinpoint\settings.json`.
- API keys and sign-in tokens: `%LOCALAPPDATA%\Pinpoint\Secrets\`, each file encrypted with Windows DPAPI for your Windows account.
- Log: `%LOCALAPPDATA%\Pinpoint\Logs\pinpoint.log`.

Changing these paths orphans users' data, so a change needs a migration.

## Checks

Install the .NET 8 SDK, then run `windows/scripts/check.sh`, or `dotnet test windows/Pinpoint.Windows.sln`. The repository's `scripts/check.sh` runs it too when .NET is installed.
