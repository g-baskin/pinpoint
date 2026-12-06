# Changelog

All notable changes to Pinpoint are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions go up by the size of the release: small changes add 1 to the last number (0.2.1 → 0.2.2), medium ones jump it to 5 or on to the next 0.x.0 (0.2.3 → 0.2.5 → 0.3.0), and big ones go to the next 0.x.0 (0.3.0 → 0.4.0).

## [Unreleased]

## [0.5.0] - 2026-12-06

Automatic copies of screenshots are now checked for sensitive details on your device first, and only a redacted image is copied. On macOS, the recent-captures strip at the bottom of the editor now opens and copies the capture you click, not an older one next to it.

### Security

- On macOS and Windows, when auto-redact is on, Pinpoint checks screenshots for sensitive details on your device before copying them automatically. It copies only an image with solid black boxes that are part of the image, never the original. If it finds no match or can't prepare a redacted copy, it leaves the clipboard unchanged and opens the editor for review. On Windows, if face scanning is unavailable, Pinpoint does not copy the screenshot automatically, opens the editor for review, and keeps the original on your device. Pinpoint keeps the originals on your device and skips automatic AI naming for screenshots and imported images protected by this setting. Imported images are never copied automatically. The text scan can miss sensitive details even when it finds others, so review the image before sharing.

### Fixed

- On macOS, clicking or right-clicking a recent capture in the strip along the bottom of the editor now opens or copies that capture. Before, a neighbouring older capture could take the click, so the wrong image was opened or copied.

## [0.4.5] - 2026-12-01

Scrolling captures now open readable: a long page opens at its full width at the top, and you scroll down through it, instead of being shrunk to a sliver. On Windows, Pinpoint adds itself to the Start menu, can open when you sign in, and tells you when a new version is out (a once-a-day check of GitHub's latest version number that never downloads or installs anything; turn it off in Settings > Windows). Download `Pinpoint-0.4.5.zip` and install it over 0.4.2; your permission, settings, keys and captures carry over. The Windows preview is `Pinpoint-Windows-0.4.5-x64.zip` or `-arm64.zip`: quit Pinpoint and replace the folder. It isn't code-signed yet, so the first launch shows "Windows protected your PC": click **More info**, then **Run anyway**.

### Added

- Windows: Pinpoint adds itself to the Start menu. Turn it off in Settings > Windows > Add Pinpoint to the Start menu.
- Windows: Settings > Windows > Open Pinpoint when you sign in to Windows (off by default). The Start menu entry and the sign-in entry follow Pinpoint if you move its folder.
- Windows: an update notice. Once a day Pinpoint asks GitHub for the latest version number and, if there's a newer one, shows a notice and an Update Available item in the taskbar-corner menu that open the download page. It never downloads or installs anything. Turn it off in Settings > Windows > Check for updates once a day, or check any time with Check for Updates… in the taskbar-corner menu.
- Windows: automatic tests that open the editor, the capture picker, Settings and the main window now run on a real Windows machine for every change, so errors like the one fixed in 0.4.2 are caught before a release.

### Fixed

- Scrolling captures no longer open shrunk to a sliver. A long capture now opens at its full width (never above actual size) at the top of the page, and you scroll down through it, so the text stays readable. Ordinary screenshots still fit whole. Fit does the same.

### Changed

- Windows: clicking a notice opens what it's about. Update notices open the download page; capture notices still open the capture.

## [0.4.2] - 2026-12-01

Two fixes. Copy Image now also copies the image's file, so pasting into a terminal or Finder works, and the recent captures strip says whether the copy worked. On Windows, the editor now opens after a capture instead of failing with "Specified index is already in use". Download `Pinpoint-0.4.2.zip` and install it over 0.4.1; your permission, settings, keys and captures carry over. The Windows preview is `Pinpoint-Windows-0.4.2-x64.zip` or `-arm64.zip`. It isn't code-signed yet, so the first launch shows "Windows protected your PC": click **More info**, then **Run anyway**.

### Fixed

- Copy Image in the recent captures strip and the library now also copies the image's file, so pasting into a terminal or Finder works (a terminal gets the file path), not just pasting into image apps. The strip also says when a copy worked or why it didn't.
- Windows: capturing no longer fails with "Couldn't capture the screen. Specified index is already in use" when the editor opens. The capture was saved to the library, but the editor couldn't show it.

## [0.4.1] - 2026-11-30

Pinpoint is now licensed under the GNU AGPL-3.0: it stays free, with no account and no subscription, and anyone can build on it as long as changed versions they share or run as a service stay open under the same licence. The library also gets clearer: opening a capture whose files are missing now says so, long status messages can be read in full, and a spinner shows while a recording handoff is prepared. Download `Pinpoint-0.4.1.zip` and install it over 0.4.0; your permission, settings, keys and captures carry over. The Windows preview is `Pinpoint-Windows-0.4.1-x64.zip` or `-arm64.zip`, and it still hasn't been tested on Windows.

### Changed

- Pinpoint is now under the GNU AGPL-3.0 instead of Apache 2.0. It stays free, with no account and no subscription. You can build on it; if you distribute your changes or run them as a network service, you share their source under the same licence.

### Fixed

- Opening a capture whose files are missing or unreadable, or a recording whose video is gone, now says so in the library instead of doing nothing (Mac).
- Long messages in the library's status line can be read in full by pointing at them.
- The library shows a spinner while a recording handoff is being prepared.

## [0.4.0] - 2026-11-30

Recordings can now be handed straight to your coding agent. After each recording, Pinpoint builds a time-ordered handoff on this Mac with a transcript of what you said and the key frames; right-click it in the library and choose Copy for AI agent or Export Handoff Folder…. The microphone is on by default with a Record Microphone item in the menu bar menu, a Stop button with the elapsed time sits next to the recording, and you can resize or move a dragged area before recording starts. Recording also uses much less processing, and Pinpoint no longer asks for keychain access at launch after an update. Download `Pinpoint-0.4.0.zip` from the release page and install it over 0.3.0; your permission, settings, keys and captures carry over. Recording needs macOS 15 or later. The Windows preview catches up with 0.3.0 and 0.4.0: download `Pinpoint-Windows-0.4.0-x64.zip` or `-arm64.zip`. It still hasn't been tested on Windows.

### Added

- **Windows preview: screen recording and recording handoff.** The Windows version now has the recording features from 0.3.0 and this release:
  - Ctrl+Shift+6 records an area or window, and Ctrl+Shift+7 records the display under the mouse.
  - Recordings are MP4 files with system audio and the microphone (on by default, with Record Microphone in the taskbar-corner menu).
  - A red frame marks what's being recorded, with a Stop button and the elapsed time next to it. You can resize or move a dragged area before you start.
  - There's a capture delay countdown and separate pointer settings for screenshots and recordings.
  - Each recording gets a handoff for your coding agent: key frames and a transcript of what you said, transcribed on your PC. The 148 MB speech model downloads once, only after you agree.
  - It's still a preview that hasn't been tested on Windows, and the downloads are larger now because they include the video and speech libraries.
- **Recording handoff for coding agents.** After each recording, Pinpoint builds a handoff in the background, entirely on this Mac: a timestamped transcript of what you said (on-device speech recognition), key frames saved as images, and a handoff.md that puts both in time order. In the library, right-click a recording and choose Copy for AI agent to paste it into your coding agent, or Export Handoff Folder… for a self-contained folder with the frames, transcript and video. Older recordings get their handoff the first time you copy or export it. If there's no transcript (no audio, speech recognition turned off, or on-device recognition not available for your language), the handoff says why and still has the frames.
- **Record Microphone in the menu bar menu.** A checkmark item turns the microphone on or off for recordings without opening Settings.
- **Stop button next to the recording.** While you record, a small control with the elapsed time and a Stop button sits just outside the red frame (inside it for a full-screen recording). It never appears in the video.
- **Adjust the recording area before you start.** After you drag an area (or click a panel) to record, drag its edges or corners to resize it, or its middle to move it, then click Record or press Return. Drag outside it to start over.

### Changed

- **Recording uses less processing.** Pinpoint now captures the screen in the format the video encoder uses, so it no longer converts every frame first. Recordings stay smooth with less work for your Mac. Large recordings are also scaled to at most 1920 pixels on the long side, which cuts the encoding work and file size by about two thirds on a Retina screen while keeping text readable.
- **The microphone is on by default for recordings,** so your voice is recorded and transcribed. If you turned it off before, it stays off. If Pinpoint isn't allowed to use the microphone, the recording continues without it and a notice says so.

### Fixed

- **No keychain password prompt when Pinpoint starts.** After an update, macOS asks once before Pinpoint can read your saved AI keys. That request now comes the first time you actually use AI instead of at every launch after an update. Pinpoint keeps a note of which keys are saved (never the keys themselves) to show whether AI is set up.

## [0.3.0] - 2026-11-30

Screen recording comes to the Mac app. Record an area, a window or the full screen to an MP4 with system audio and, if you want, the microphone, with a red outline showing what's being recorded. This release also adds a capture delay countdown and a setting to include the pointer in screenshots, and macOS now asks for keychain access once after an update instead of once for each saved key. Download `Pinpoint-0.3.0.zip` from the release page and install it over 0.2.4; your permission, settings, keys and captures carry over. Recording needs macOS 15 or later. The Windows preview is unchanged and stays at 0.2.4.

### Added

- **Screen recording (macOS 15 or later).** ⌃⇧6 records an area or a window and ⌃⇧7 records the screen under the mouse, as an MP4 with system audio and, if you turn it on, the microphone. While recording, the menu bar icon turns red and shows the time; choose Stop Recording or press the shortcut again to stop. Recordings are saved in the library with a play badge and open in your video player. If a recording stops on its own (for example, the window closes or a display is unplugged), what was recorded is still saved, and quitting Pinpoint saves the recording first. On macOS 14 the record items are shown but disabled.
- **Recording outline.** A red frame shows what is being recorded: around the chosen area, around the screen, or around the window (it follows the window if you move it). The frame doesn't appear in the recording and goes away when you stop.
- **Capture delay.** Choose None, 3, 5 or 10 seconds in Settings or the menu bar's Capture Delay menu. A countdown appears before a screenshot is taken, so you can open a menu first, and before a recording starts. Esc, a click on the countdown or any capture shortcut cancels it.
- **Pointer setting.** Settings can now include the pointer in screenshots (off by default). Recordings have their own pointer setting, on by default.

### Fixed

- **Fewer keychain prompts after updates.** Pinpoint now keeps all your saved keys and sign-in in a single keychain item, so macOS asks for access once after an update instead of once for each key. Keys saved by earlier versions are moved over the first time they're used. A failed save never removes keys that are already saved.

## [0.2.4] - 2026-11-30

Small security fix for exported guides: a link written by the AI can no longer hide a script behind invisible characters. Download `Pinpoint-0.2.4.zip` from the release page and install it over 0.2.3; your permission, settings, keys and captures carry over. This release also includes the first Windows preview.

### Added

- **Windows preview.** Pinpoint for Windows 10 and 11, with the same features as the macOS app. It captures an area, window, panel, full screen, all screens or a scrolling area (Ctrl+Shift+1 to 5). Captures open in the editor, with every markup tool, typed or spoken notes, the AI assistant and handoff. The library has search, auto-naming and guides, and Settings covers every AI provider, including Sign in with ChatGPT. Download `Pinpoint-Windows-0.2.4-x64.zip` (most PCs) or `Pinpoint-Windows-0.2.4-arm64.zip` (Arm PCs), unzip it and run `Pinpoint.exe`; nothing else needs installing. It hasn't been tested on Windows yet and isn't code-signed, so Windows shows a SmartScreen warning on first launch (choose More info > Run anyway).

### Fixed

- **Guide links are safer.** A guide link written by the AI could hide a script link behind invisible control characters and run it when the exported guide was opened in a browser. Those characters are now removed, so only web, email and relative links work.

## [0.2.3] - 2026-11-27

Small update that makes problems easier to report: the README explains how to send a bug report with Pinpoint's log and a crash report, and Pinpoint's log messages are tagged so they're easy to find. Download `Pinpoint-0.2.3.zip` from the release page and install it over 0.2.2; your permission, settings, keys and captures carry over.

### Added

- **Reporting a problem.** The README explains how to report a bug, copy Pinpoint's log and attach a crash report, and new GitHub issues get a bug-report form asking for those.

### Changed

- Pinpoint's log messages are now tagged `app.pinpoint.Pinpoint` with a category (app, capture, ai, storage, account), so you can filter for them in Console or with `log show`.

### Tests

- A test checks that the log tag matches the app's bundle id, so the README's log command keeps working.

## [0.2.2] - 2026-11-27

Small wording update: Pinpoint's messages use broad terms such as "your coding CLI" instead of naming other apps. Download `Pinpoint-0.2.2.zip` from the release page and install it over 0.2.1; your permission, settings, keys and captures carry over.

### Changed

- Pinpoint's messages no longer name other apps. Copy File Path now says "Paste it into your coding CLI", its Handoff menu item reads **Copy file path (for a coding CLI)**, and the "port 1455 is busy" sign-in error says another app may have a sign-in open.

## [0.2.1] - 2026-11-27

Adds **Copy File Path**, so a coding CLI in the terminal can open a capture. Download `Pinpoint-0.2.1.zip` from the release page and install it over 0.2.0; your permission, settings, keys and captures carry over.

### Added

- **Copy File Path.** Right-click a capture in the Library or the recent-captures strip, or open the editor's **Handoff** menu, and choose **Copy File Path** to copy where the image is saved as text. Paste it into your coding CLI so it can open the image. The editor saves your markup first, so the path points at the marked-up version.

### Tests

- The library test now checks which file is shared: the marked-up image once saved, otherwise the original.

## [0.2.0] - 2026-11-27

Adds scrolling capture: grab a whole sidebar or long page in one image by scrolling through it. Errors that used to fail silently now tell you what went wrong. Requires macOS 14 or later; download `Pinpoint-0.2.0.zip` from the release page (Apple silicon and Intel). It is still not notarized, so the first launch needs **Open Anyway** in System Settings → Privacy & Security; installing over 0.1.0 keeps your Screen Recording permission, settings, keys and captures.

### Added

- **Scrolling capture.** Press ⌃⇧5 (or choose **Scrolling Capture** from the menu bar icon or the File menu, **Scrolling** from the Capture button's menu in the Pinpoint window, or press S or click **Scrolling (S)** in the capture overlay), pick the part that scrolls by clicking a panel such as a web page's sidebar or dragging an area, then scroll down through it from the top at your own pace. Pinpoint follows along and stitches it into one tall image, and headers and footers that stay put appear only once. Click **Done** (or press ⌃⇧5 again) to open it in the editor. No extra macOS permission is needed. If you scroll too fast, Pinpoint tells you; scroll back a little to carry on.

### Fixed

- **Errors no longer fail silently.** Deleting captures, saving an API key, signing in with ChatGPT, opening image files, sharing, saving name and tag changes, Auto-name and Restart Pinpoint now say when something goes wrong instead of carrying on or reporting success. Background naming and OCR failures are written to the system log.
- **Guides can't carry script links.** `guide.html` now escapes quotes and only turns relative, web and mailto addresses into links or images, so text from the AI can't add `javascript:` links or extra HTML attributes.

### Changed

- **Text in tall images is read in strips.** Very tall images, such as scrolling captures, are now read for text in overlapping strips, so search, naming and auto-redact still find small text near the bottom.
- The empty editor and the canvas now share one background colour constant, so their dark grey always matches.

### Removed

- Two unused properties: `JSONValue.objectValue` and `SpeechDictation.isAuthorized`.

### Tests

- Added tests for provider network calls and HTTP error messages, deleting a capture, the agent's step limit and error exits, and safe guide HTML.
- Added tests for stitching scrolled frames with a sticky header and footer, scrolling back, losing and regaining track, a single frame, the size limit and narrow regions, plus reading text in tall images without duplicates.

## [0.1.0] - 2026-11-27

The first public release of Pinpoint: a native macOS screenshot and markup app with a built-in AI agent. Requires macOS 14 or later. Download `Pinpoint-0.1.0.zip` from the release page (it runs on Apple silicon and Intel Macs). It is not notarized by Apple yet, so the first launch needs **Open Anyway** in System Settings → Privacy & Security; the README has the steps.

### Added

- **Four ways to capture:** an area or a clicked window (⌃⇧1), a clean window capture that includes parts hidden behind other windows (⌃⇧2), the screen under the mouse (⌃⇧3) or all screens at once (⌃⇧4).
- **Markup tools,** each on a single key: arrows, lines, rectangles, ellipses, text, callouts, highlights, numbered steps, voice-note pins, blur, black-box redaction and crop. Hold Shift for squares and 45° lines.
- **Auto-redact** finds emails, API keys and secrets, account IDs, phone numbers, card numbers, IP addresses, SSNs, faces and words you choose, then covers them for you. It runs entirely on your Mac, with no AI or internet needed.
- **AI agent:** type a request such as "point an arrow at the Save button" or "blur the faces" and the agent edits the image. It can add and remove markup, mark text, redact, crop, and name and tag the capture. Each agent run undoes in a single step.
- **Assistant panel** with auto-redact, copy text from the screenshot (on-device OCR), summarize, and name and tag.
- **Choice of AI provider:** ChatGPT (sign in with your plan, no API key), ChatGPT through the Codex CLI, Anthropic (Claude), OpenAI API, OpenRouter, Google Gemini, Ollama (local, no key) or any OpenAI-compatible server such as LM Studio. Keys are stored in the macOS Keychain, and **Fetch models** and **Test connection** help you pick a working model.
- **Library** of every capture in `~/Pictures/Pinpoint/`, searchable by name, tag and the text inside the screenshot.
- **Guides:** ⌘-click captures in order and choose **Make Guide** to get a step-by-step `guide.md` and `guide.html` with images.
- **Handoff:** copy or export a capture together with its notes, ready to paste to a coding agent or a teammate. Export as PNG, JPEG or HEIC.
- **One-window layout** with tools along the top, a Properties and Assistant sidebar, and recent captures along the bottom. Pinpoint keeps running in the menu bar when the window is closed.
- `scripts/setup-signing.sh` creates a local signing certificate so macOS keeps the Screen Recording permission across rebuilds.
- A project glossary and decision records explaining key choices, such as where your data is stored and why the licence is Apache 2.0.
- A bullseye app icon, plus a README banner and a social preview image in `assets/`, all drawn by `scripts/make-icon.swift`.
- A downloadable universal app: `scripts/release.sh` builds it, zips it and writes a SHA-256 checksum for each release.
- `scripts/check.sh` runs every check in one go: a build that treats warnings as errors, the tests, shellcheck and a swift-format style report.

### Changed

- The app is named Pinpoint everywhere.
- Where your data lives is fixed so future updates find it: settings under the bundle id `app.pinpoint.Pinpoint`, saved keys and ChatGPT sign-in under the Keychain service `app.pinpoint.apikeys`, and captures in `~/Pictures/Pinpoint`.
- Pinpoint is licensed under the Apache License 2.0. If you redistribute or build on it, keep the `NOTICE` file and mark the files you changed.
- The README is rewritten around what Pinpoint does, how to install it, shortcuts, AI providers and how to contribute.
- Project docs live in one place, the [`library/`](library/) folder, including the glossary and the decision records.

### Fixed

- ChatGPT sign-in no longer shares state unsafely between threads while it waits for the browser callback or refreshes a token.
- Reading microphone names for built-in dictation no longer passes an unsafe pointer to CoreAudio.

[Unreleased]: https://github.com/g-baskin/pinpoint/compare/v0.5.0...dev
[0.5.0]: https://github.com/g-baskin/pinpoint/compare/v0.4.5...v0.5.0
[0.4.5]: https://github.com/g-baskin/pinpoint/compare/v0.4.2...v0.4.5
[0.4.2]: https://github.com/g-baskin/pinpoint/compare/v0.4.1...v0.4.2
[0.4.1]: https://github.com/g-baskin/pinpoint/compare/v0.4.0...v0.4.1
[0.4.0]: https://github.com/g-baskin/pinpoint/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/g-baskin/pinpoint/compare/v0.2.4...v0.3.0
[0.2.4]: https://github.com/g-baskin/pinpoint/compare/v0.2.3...v0.2.4
[0.2.3]: https://github.com/g-baskin/pinpoint/compare/v0.2.2...v0.2.3
[0.2.2]: https://github.com/g-baskin/pinpoint/compare/v0.2.1...v0.2.2
[0.2.1]: https://github.com/g-baskin/pinpoint/compare/v0.2.0...v0.2.1
[0.2.0]: https://github.com/g-baskin/pinpoint/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/g-baskin/pinpoint/releases/tag/v0.1.0
