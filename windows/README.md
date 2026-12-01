# Pinpoint for Windows

A Windows version of Pinpoint, built with C# / .NET 8 and WPF. It's a preview: it hasn't been tested on Windows yet. Download it from the releases page as `Pinpoint-Windows-<version>-x64.zip` or `-arm64.zip`, unzip it and open `Pinpoint.exe`.

It isn't code-signed yet, so on first launch Windows warns that it's from an unknown publisher ("Windows protected your PC"). Click **More info**, then **Run anyway**. If a box says the publisher couldn't be verified, click **Run**.

## Layout

- `src/Pinpoint.Core`: app logic with no Windows-only dependencies, so it builds and is tested on any OS. It covers markup, the capture library, sensitive-data detection, AI providers and the editing agent, guides, handoff text, scroll stitching and UI region detection. For recordings it also has the geometry, area adjusting, audio mixing, key-frame picking, handoff markdown and the verified model download.
- `tests/Pinpoint.Core.Tests`: xUnit tests for the core.
- `tests/Pinpoint.App.Tests`: UI smoke tests that build, lay out and render the editor canvas, the capture picker, Settings and the main window, plus the Start menu and startup helpers. They need Windows to run.
- `src/Pinpoint.App`: the WPF app, at feature parity with the macOS app. It captures an area, a window or panel, a full screen, all screens, or a scrolling area (Ctrl+Shift+1 to 5, or the taskbar-corner icon). Captures open in the editor: every markup tool, quick styles, notes (typed or spoken), crop, undo, copy, export, handoff and the AI assistant. The library has search, auto-naming and guides. Settings covers every AI provider (including Sign in with ChatGPT), capture options, recording options, redact words, dictation, and the Start menu, sign-in and update-check options.

## Screen recording

Ctrl+Shift+6 records an area or a window, and Ctrl+Shift+7 records the display under the mouse. Press the shortcut again, click Stop next to the recording, or use the taskbar-corner icon to stop.

- **Recording:** each recording is saved as an MP4 with system audio and the microphone. The microphone is on by default; turn it off with Record Microphone in the taskbar-corner menu.
- **Picking the area:** after you drag an area or click a panel, drag its edges or corners to resize it, or its middle to move it, then click Record or press Enter.
- **While recording:** a red frame marks what's being recorded, with a Stop button and the elapsed time just outside it. Neither appears in the video. The taskbar-corner icon turns red.
- **Capture delay:** in Settings or the taskbar-corner menu, choose None, 3, 5 or 10 seconds. A countdown runs before a screenshot, or after you pick the area for a recording. Esc or a click cancels it.
- **Pointer:** separate settings show it in screenshots (off by default) and in recordings (on by default).

How it works:

- Frames come from Windows.Graphics.Capture.
- The GPU's video processor scales them to at most 1920 pixels on the long side and converts them to NV12.
- Media Foundation encodes H.264, on the hardware encoder when the PC has one, and AAC.
- WASAPI captures system audio (loopback) and the microphone. Both are mixed on the same clock as the video, with silence filled in while nothing plays.

### Recording handoff for coding agents

After each recording, Pinpoint builds a handoff in the background, on this PC:

- key frames as JPEGs
- a transcript of what you said
- `handoff.md`, which puts both in time order

In the library, right-click a recording and choose:

- **Copy for AI agent:** frames by absolute path.
- **Export Handoff Folder…:** a self-contained folder with relative paths, the frames, the transcript and the video.

The transcript uses Whisper "base" (multilingual) through Whisper.net. The model isn't in the download. The first time it's needed, Pinpoint asks before downloading it, about 148 MB from a pinned Hugging Face revision. It's kept only if its size and SHA-256 match. You can also download or remove it in Settings → Recording. If you say no, or the download fails, the handoff has key frames only, plus a note saying why. Audio never leaves the PC.

Build the app on Windows with `dotnet run --project windows/src/Pinpoint.App`. It also compiles on macOS and Linux (`EnableWindowsTargeting`), but only runs on Windows 10 (2004) or later.

Windows-specific pieces plug in through small interfaces: `IVisionEngine` (Windows OCR and face detection), `IImageCodec` (Windows Imaging Component), `ITextMeasurer` (WPF text layout) and `ISecretStore` (DPAPI, already in the core).

## Where data lives

- Captures: `%USERPROFILE%\Pictures\Pinpoint\<UUID>\` with `original.png`, `rendered.png`, `thumb.png` and `meta.json` (the same `meta.json` format as the macOS app). A recording also has `recording.mp4` (`"video"` in `meta.json`) and a `handoff\` folder with `frames\`, `transcript.json`, `handoff.json` and `handoff.md`.
- Recordings in progress: a `pinpoint-<id>` folder in `%TEMP%`, moved into the library when they finish.
- Transcript model: `%LOCALAPPDATA%\Pinpoint\Models\ggml-base.bin`, only after you agree to download it.
- Settings: `%LOCALAPPDATA%\Pinpoint\settings.json`.
- API keys and sign-in tokens: `%LOCALAPPDATA%\Pinpoint\Secrets\`, each file encrypted with Windows DPAPI for your Windows account.
- Log: `%LOCALAPPDATA%\Pinpoint\Logs\pinpoint.log`.
- Start menu shortcut: `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Pinpoint.lnk` (Settings > Windows > Add Pinpoint to the Start menu, on by default). Turning it off removes it only if it points to this copy of Pinpoint.
- Open at sign-in: a `Pinpoint` value under `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run` (off by default). Task Manager's Startup apps page can turn it off too, and Settings shows that.
- Both follow `Pinpoint.exe` if you move its folder: the next launch points them at the new place.

## Network

Besides the AI provider you set up and the optional transcript model download, Pinpoint makes one request of its own: at most once a day (first about 30 seconds after launch) it fetches `https://api.github.com/repos/g-baskin/pinpoint/releases/latest` to read the latest version number. It sends no account, key or capture data, only a `Pinpoint/<version> (Windows)` user agent. A newer version shows one notice per version and an **Update Available** item in the taskbar-corner menu, linking to the release page; nothing is downloaded or installed. Turn it off with Settings > Windows > Check for updates once a day. **Check for Updates…** in the taskbar-corner menu checks on demand.

Changing these paths orphans users' data, so a change needs a migration.

## Differences from the macOS app

- Highlights are a translucent wash; WPF has no multiply blend.
- Built-in dictation uses Windows speech recognition, which needs Online speech recognition turned on in Windows privacy settings and always uses the default microphone. Windows voice typing (Win+H) and other dictation apps type into the note box too.
- Captures and recordings need no screen permission prompt on Windows. The microphone follows Windows privacy settings (Settings → Privacy & security → Microphone); if Pinpoint can't use it, the recording continues without it and a notice says so.
- Saved keys use DPAPI files, which never prompt, so the macOS keychain changes in 0.3.0 and 0.4.0 don't apply.
- Transcripts use an on-device Whisper model that's downloaded once after you agree, instead of the system speech recognizer.
- Windows draws its own yellow border around what's being captured on some versions, alongside Pinpoint's red frame. Neither appears in the video.

## Checks

Install the .NET 8 SDK, then run `windows/scripts/check.sh`. On Windows it runs every test, including the UI smoke tests (`dotnet test windows/Pinpoint.Windows.sln`). On macOS and Linux it builds everything, so warnings in the UI tests still fail it, and runs only the Core tests, because WPF can't run there. The repository's `scripts/check.sh` runs it too when .NET is installed.

GitHub Actions (`.github/workflows/windows.yml`) runs `windows/scripts/check.sh` on a Windows machine for every push to `dev` or `main` and every pull request, with a read-only token and no secrets.

## Release build

`windows/scripts/release.sh` builds `dist/Pinpoint-Windows-<version>-x64.zip` and `-arm64.zip`, each with a `.sha256` checksum. They're self-contained, so nothing else needs installing. The version comes from `CFBundleShortVersionString` in `Resources/Info.plist`, so both apps share one number. The zips aren't code-signed yet, so SmartScreen warns on first launch; the `READ ME FIRST.txt` inside explains "More info > Run anyway". Each zip carries only its own architecture's Whisper runtime under `runtimes\`.
