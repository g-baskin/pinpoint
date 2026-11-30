# Pinpoint for Windows

A Windows version of Pinpoint, built with C# / .NET 8 and WPF. Work in progress: the shared logic is done and tested, and the app can capture; editing comes next.

## Layout

- `src/Pinpoint.Core`: app logic with no Windows-only dependencies, so it builds and is tested on any OS. It covers markup, the capture library, sensitive-data detection, AI providers and the editing agent, guides, handoff text, scroll stitching and UI region detection.
- `tests/Pinpoint.Core.Tests`: xUnit tests for the core.
- `src/Pinpoint.App`: the WPF tray app. So far it captures an area, a window or panel, a full screen or all screens (Ctrl+Shift+1 to 4, or the taskbar-corner icon), saves captures to the library, copies them, and names them from on-screen text (and with AI when set up). The editor, library window and settings are still to come.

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
