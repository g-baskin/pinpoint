<p align="center"><img src="assets/readme-banner.png" alt="Pinpoint: screenshot, mark up and redact on your Mac, with a built-in AI agent" width="800"></p>

# Pinpoint

A native macOS screenshot and markup tool with a built-in AI agent. Capture, annotate, redact and hand off screenshots, and ask the agent to do the markup for you in plain English. Written in Swift: fast, small, no subscription.

**Free and open source.** No account, no subscription and no paywalled features. Your captures stay on your computer unless you choose to send them somewhere.

## Features

- **Capture** an area, a window (including parts hidden behind other windows), one screen or all screens, with an optional 3, 5 or 10 second delay.
- **Record** an area, a window or a screen to an MP4 with system audio and your microphone (macOS 15 or later).
- **Hand a recording to your coding agent:** a transcript of what you said and key frames, in one time-ordered markdown file, made on this Mac.
- **Mark up** with arrows, lines, shapes, text, callouts, highlights, numbered steps, voice-note pins, blur and black-box redaction.
- **Auto-redact** emails, API keys, phone and card numbers, IP addresses, SSNs, faces and your own words. This runs on your Mac, with no AI or internet needed.
- **AI agent**: type "point an arrow at the Save button" or "blur the faces", and it edits the image. Each run undoes in one step.
- **Library** of every capture, searchable by name, tag and the text inside the screenshot. Turn several captures into a step-by-step guide.
- **Handoff**: copy or export a capture with its notes, ready for a coding agent or a teammate.

## Install

### Download

Requires macOS 14 or later, on Apple silicon or Intel.

1. Download `Pinpoint-<version>.zip` from the [latest release](https://github.com/g-baskin/pinpoint/releases/latest) and double-click it to unzip.
2. Drag `Pinpoint.app` into your Applications folder and open it.
3. Pinpoint isn't notarized by Apple yet, so macOS blocks the first launch. Open **System Settings → Privacy & Security**, scroll down and click **Open Anyway** next to the Pinpoint message, then confirm. You only need to do this once.

Each release lists a SHA-256 checksum. To check your download, run `shasum -a 256 Pinpoint-<version>.zip` and compare.

### Windows preview

Requires Windows 10 or 11.

1. Download `Pinpoint-Windows-<version>-x64.zip` (most PCs) or `-arm64.zip` (Arm PCs) from the [latest release](https://github.com/g-baskin/pinpoint/releases/latest) and unzip it.
2. Open `Pinpoint.exe`. Nothing else needs installing.
3. Pinpoint isn't code-signed yet, so the first time you open it Windows warns that it's from an unknown publisher ("Windows protected your PC"). Click **More info**, then **Run anyway**. If a box says the publisher couldn't be verified, click **Run**. You only need to do this once per version.

Pinpoint adds itself to the Start menu. In Settings > Windows you can also have it open when you sign in. Once a day it asks GitHub whether a newer version exists and, if so, shows a notice with a link to the download page; it never downloads or installs anything. Untick **Check for updates once a day** to turn that off, or use **Check for Updates…** in the taskbar-corner menu any time.

To update, quit Pinpoint and replace the folder. To uninstall, untick **Open Pinpoint when you sign in** and **Add Pinpoint to the Start menu** in Settings, quit, then delete the folder (or just delete the folder and the Start menu entry).

To check your download, run `Get-FileHash Pinpoint-Windows-<version>-x64.zip` in PowerShell and compare it with the `.sha256` file. See [`windows/README.md`](windows/README.md) for how the Windows app differs and how to build it.

### Build from source

Requires macOS 14 or later and Swift 5.10 or later (Xcode, or Apple's Command Line Tools: `xcode-select --install`).

```bash
git clone https://github.com/g-baskin/pinpoint.git
cd pinpoint
scripts/build-app.sh            # builds build/Pinpoint.app
open build/Pinpoint.app
scripts/build-app.sh --install  # optional: copies it to ~/Applications
```

On first launch, macOS asks for **Screen Recording** permission (System Settings → Privacy & Security → Screen & System Audio Recording). Turn on Pinpoint, then quit and reopen it.

If captures stop working after a rebuild, macOS has dropped that permission: toggle Pinpoint off and on again in the same pane. To stop it happening, run `scripts/setup-signing.sh` once. It creates a local signing certificate that every later build uses.

## Usage

Pinpoint opens one window: tools along the top, a **Properties** / **Assistant** sidebar on the right and recent captures along the bottom. The **Editor / Library** switch swaps the canvas for the full library. Close the window and Pinpoint stays in the menu bar.

| Shortcut | Action |
|---|---|
| ⌃⇧1 | Capture an area, or click a window (Return = whole screen, Esc = cancel) |
| ⌃⇧2 | Capture a window cleanly |
| ⌃⇧3 | Capture the screen under the mouse |
| ⌃⇧4 | Capture all screens |
| ⌃⇧5 | Scrolling capture (press again when done) |
| ⌃⇧6 | Record an area or a window (press again to stop) |
| ⌃⇧7 | Record the screen under the mouse (press again to stop) |
| ⌃⇧L | Open the library |

**Tools** (press the letter): V select, A arrow, L line, R rectangle, E ellipse, T text, O callout, H highlight, N numbered step, M voice note, B blur, X black-box redact, C crop. Hold Shift for squares and 45° lines.

**Editing:** ⌘Z / ⇧⌘Z undo and redo, ⌘C copy, ⌘S save to the library, ⇧⌘E export as PNG, JPEG or HEIC.

**Assistant panel:** auto-redact, copy text (on-device OCR), summarize, name and tag, and a prompt box for the agent.

**Recording:** after you drag an area, drag its edges or corners to resize it (or its middle to move it), then click Record or press Return. While a recording runs, a Stop button with the elapsed time sits just outside the red frame and never shows in the video; the menu bar icon also turns red with the elapsed time, and its menu starts with Stop Recording. Settings → Recording turns the pointer, system audio and microphone on or off; the microphone is on by default and the menu bar menu has a Record Microphone item. Recordings are saved in the library and play in your video player.

**Recording handoff:** after a recording, Pinpoint transcribes what you said with on-device speech recognition and saves key frames. Right-click the recording in the library and choose **Copy for AI agent** to paste a markdown timeline (image paths plus quotes) into your coding agent, or **Export Handoff Folder…** for a folder with the frames, `transcript.json`, the video and `handoff.md`.

**Library:** captures are saved in `~/Pictures/Pinpoint/`. ⌘-click captures in order, then choose **Make Guide** to write `guide.md` and `guide.html` with images to `~/Pictures/Pinpoint/Guides/`.

## AI providers

Choose one in **Settings → AI provider**: ChatGPT (sign in with your plan, no API key), ChatGPT via the Codex CLI, Anthropic (Claude), OpenAI API, OpenRouter, Google Gemini, Ollama (local, no key) or any OpenAI-compatible server such as LM Studio.

Keys are stored in the macOS Keychain. Use **Fetch models** to pick a model and **Test connection** to check it. For agent edits, pick a model that supports both images and tool calling.

## Reporting a problem

Pinpoint doesn't send crash reports or usage data anywhere, so please tell us when something breaks: [open an issue](https://github.com/g-baskin/pinpoint/issues/new?template=bug_report.md) and include:

- **Logs.** Right after the problem, run this in Terminal and paste the output, after checking it for anything private:

  ```
  log show --last 15m --info --predicate 'subsystem == "app.pinpoint.Pinpoint"'
  ```

  To watch the log as it happens, run `log stream --info --predicate 'subsystem == "app.pinpoint.Pinpoint"'`, or open Console and search for `subsystem:app.pinpoint.Pinpoint`.
- **Crash report**, if Pinpoint quit unexpectedly: open Console, choose **Crash Reports** and attach the newest `Pinpoint` entry.

## Contributing

Contributions are welcome. Work happens on the `dev` branch, so open pull requests against `dev`.

- Run every check with `scripts/check.sh`, or just the tests with `swift test`. `scripts/check.sh` needs [ShellCheck](https://www.shellcheck.net/) (`brew install shellcheck`). It also runs the Windows checks when the .NET 8 SDK is installed, and skips them otherwise; on macOS that builds the Windows UI tests without running them. Every push to `dev` or `main` and every pull request runs the full Windows checks, UI tests included, on a Windows machine in GitHub Actions (`.github/workflows/windows.yml`). `scripts/release.sh` builds the universal download zip into `dist/`. App logic lives in `Sources/PinpointCore` (unit-tested), and the AppKit/SwiftUI app in `Sources/Pinpoint`.
- Project docs live in [`library/`](library/): the [glossary](library/knowledge/private/glossary/glossary.md), [decision records](library/knowledge/private/architecture/) and in-depth guides.
- **Adding an agent tool:** add a `ToolSpec` to `AgentToolbox.tools`, handle it in `execute`, and add a test in `Tests/PinpointCoreTests`.
- **Adding a markup kind:** add a case to `AnnotationKind`, draw it in `Renderer.draw`, and add a `Tool` case in `EditorModel.swift`.

## Releasing

For maintainers cutting a new version:

1. On `dev`, bump `CFBundleShortVersionString` (for example `0.1.0` to `0.2.0`) and increase `CFBundleVersion` (an integer) in `Resources/Info.plist`. `scripts/release.sh` reads the version from there for the zip name.
2. In `CHANGELOG.md`, move the `## [Unreleased]` entries under a new `## [x.y.z] - YYYY-MM-DD` heading, leaving an empty Unreleased section.
3. Run `scripts/check.sh`, commit, and push `dev`. Then fast-forward merge `dev` into `main` and push `main`.
4. On `main`, run `scripts/release.sh`. It builds a universal (Apple silicon and Intel) app, ad-hoc signs it, and writes `dist/Pinpoint-x.y.z.zip` and `dist/Pinpoint-x.y.z.zip.sha256`.
5. Then run `windows/scripts/release.sh` (needs the .NET 8 SDK). It writes `dist/Pinpoint-Windows-x.y.z-x64.zip` and `-arm64.zip`, each with a `.sha256`. Run it second, because `scripts/release.sh` clears `dist/`.
6. Tag and publish all six files, using that version's CHANGELOG section as the notes:

   ```sh
   gh release create vx.y.z \
     dist/Pinpoint-x.y.z.zip dist/Pinpoint-x.y.z.zip.sha256 \
     dist/Pinpoint-Windows-x.y.z-x64.zip dist/Pinpoint-Windows-x.y.z-x64.zip.sha256 \
     dist/Pinpoint-Windows-x.y.z-arm64.zip dist/Pinpoint-Windows-x.y.z-arm64.zip.sha256 \
     --target main --title "Pinpoint x.y.z" --notes-file <file with the version's CHANGELOG section>
   ```

7. Check that the release is marked Latest with all six files attached.

Don't change the bundle id or switch `scripts/release.sh` to per-build signing: the fixed designated requirement is what keeps users' Screen Recording permission across updates. Downloads are not notarized yet.

## License

Copyright 2026 AutomationGod. Free and open source under the [GNU AGPL-3.0](LICENSE): you can use it, change it and build on it, and if you distribute your changes or run them as a network service, you share their source under the same licence. Keep the copyright and licence notices. Anything you contribute is accepted under the same licence. Third-party components are credited in [`NOTICE`](NOTICE).

Pinpoint is built from scratch on public Apple frameworks and contains no third-party screenshot-app code or assets.
