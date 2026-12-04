---
type: entity
title: "AppDelegate"
entity: AppDelegate
kind: class
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/AppDelegate.swift"
lines: "1-569"
language: swift
status: developing
partial_scan: false
last_commit_hash: "b9a035d"
created: 2026-11-27
updated: 2026-12-04
depends_on:
  - "[[LibraryStore]]"
  - "[[Workspace]]"
  - "[[MainWindowController]]"
  - "[[SelectionOverlay]]"
  - "[[CaptureService]]"
  - "[[HotKeyCenter]]"
  - "[[AppSettings]]"
  - "[[EditorModel]]"
  - "[[Analyzer]]"
  - "[[Assistants]]"
  - "[[ImageFiles]]"
  - "[[Renderer]]"
  - "[[SettingsView]]"
  - "[[ScrollCaptureSession]]"
  - "[[ScreenRecorder]]"
  - "[[Countdown]]"
  - "[[RecordingGeometry]]"
  - "[[RecordingHandoffBuilder]]"
used_by:
  - "[[MainView]]"
  - "[[MainWindowController]]"
  - "[[AssistantPanel]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - app
  - capture
related:
  - "[[Workspace]]"
  - "[[CaptureService]]"
  - "[[SelectionOverlay]]"
  - "[[ScrollCaptureSession]]"
  - "[[ScreenRecorder]]"
  - "[[Countdown]]"
  - "[[RecordingHandoffBuilder]]"
---

# AppDelegate (and CaptureMode, main.swift)

> [!contradiction]
> The still-capture path no longer copies the original before running an editor-only blur. With auto-redact enabled, it prepares and saves solid redactions before any automatic copy and skips AI naming. See the [prior behavior](#prior-still-capture-behavior) and the [contradiction report](meta/2026-12-04-contradiction-report.md) (`AppDelegate.swift:320-358`, `:425-448`).

## Purpose

The app's entry point and coordinator: menu bar item and main menu, global hotkeys, the **capture** flow for each **capture mode** (screenshots and **screen recordings**), background OCR and naming, and the single main and settings windows. `main.swift` creates it and runs the app (`Sources/Pinpoint/main.swift:3-6`). The app target has no tests (project AGENTS.md).

## API (internal)

```swift
enum CaptureMode {
    case area, window, screen, allScreens, scrolling, recordArea, recordScreen
    var isRecording: Bool   // recordArea or recordScreen
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    static weak var shared: AppDelegate?
    let library = LibraryStore()
    lazy var workspace = Workspace(store: library)

    func applicationDidFinishLaunching(_ notification: Notification)
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply
    func applicationWillTerminate(_ notification: Notification)
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool
    @objc func captureArea()
    @objc func captureWindow()
    @objc func captureScreen()
    @objc func captureAllScreens()
    @objc func captureScrolling()
    @objc func recordArea()
    @objc func recordScreen()
    @objc func stopRecordingAction()
    @objc func setCaptureDelay(_ sender: NSMenuItem)
    @objc func toggleRecordMicrophone()
    func menuNeedsUpdate(_ menu: NSMenu)
    @objc func showLibraryAction()
    @objc func showMainAction()
    @objc func showSettingsAction()
    @objc func quit()
    func capture(_ mode: CaptureMode)
    @discardableResult
    func openEditor(meta: CaptureMeta, image: CGImage) -> EditorModel?
    func openEditor(id: UUID)
    func showMain(mode: Workspace.Mode? = nil)
    func mainWindowClosed()
    @objc func openImage()
    func showLibrary()
    func showSettings()
}
```

Private recording members: `recordingBox: AnyObject?` holds the [[ScreenRecorder]] `RecordingController`, because it needs macOS 15 and stored properties can't be availability-gated; the computed `recorder` creates it on first use and wires `onChange`, `onImported`, `onNotice` and `onError` (`AppDelegate.swift:24-41`). `microphoneItem` holds the status menu's Record Microphone item (`:28`).

`main.swift` (whole file):

```swift
let app = NSApplication.shared
let delegate = MainActor.assumeIsolated { AppDelegate() }
app.delegate = delegate
app.run()
```

## Behaviour

- Launch: accessory activation policy, menus, then hotkeys via [[HotKeyCenter]]: Control-Shift-1 area (id 1), -2 window (id 2), -3 screen (id 3), -4 all screens (id 5), -5 scrolling capture (id 6), -6 record area or window (id 7), -7 record full screen (id 8), -L library (id 4) (`AppDelegate.swift:48-56`). It does not prompt for Screen Recording at launch; it only asks after a capture fails (`:57-58`, `:262-265`).
- Menus: the menu bar item has a hidden Stop Recording item and separator at the top, the five capture items, Record Area or Window (Control-Shift-6), Record Full Screen (Control-Shift-7), a Record Microphone checkmark item, and a Capture Delay submenu (None, 3, 5, 10 seconds) (`AppDelegate.swift:99-133`). Below macOS 15 the record items and Record Microphone are disabled, and the two record items are titled "(Needs macOS 15)" (`:118-120`). The File menu also lists both record items (`:162-163`).
- Record Microphone: the item starts checked from [[AppSettings]] `recordMicrophone` (on by default) and `toggleRecordMicrophone` flips that setting, the same one as the Settings toggle. The status menu's delegate is the app delegate (`AppDelegate.swift:90`), so `menuNeedsUpdate` refreshes the checkmark each time the status menu opens, then returns without touching the delay items (`:115-117`, `:190-196`).
- Capture Delay: each item's tag is its seconds; choosing one stores `CaptureDelay.normalized(tag)` in [[AppSettings]] `captureDelay`, and `menuNeedsUpdate` checks the current value for the delay submenu (`AppDelegate.swift:189`, `:197-198`).
- `capture(_:)` re-entrancy rules, in order (`AppDelegate.swift:207-225`):
  - Any capture or record shortcut while a [[Countdown]] runs cancels it and starts nothing.
  - A record mode below macOS 15 shows "Screen recording needs macOS 15 or later." A record mode while recording stops the recording (so the record shortcut toggles); while counting down, starting or finishing it does nothing.
  - During a scrolling capture, the scrolling shortcut finishes the session and every other mode is ignored.
  - Nothing starts while another capture is `capturing`.
  - `.recordScreen` skips the picker and records the screen under the mouse, with the frontmost app as the source.
- Screenshot delay: screenshots count down with [[Countdown]] before the screen is grabbed, and a cancel ends the capture; recordings pass 0 here because they count down after the area is picked (`AppDelegate.swift:226-232`).
- Screen and all-screens capture directly through [[CaptureService]]; area, window, scrolling and record-area freeze every display and show a [[SelectionOverlay]] on each (`recording: true` for `.recordArea`), with keyboard focus on the screen under the mouse (`AppDelegate.swift:233-261`). Window mode grabs the window itself; area mode crops the frozen image (`:288-296`).
- `handleSelection` for record modes clears `capturing` and starts a recording of the picked region (`.area`) or window (`.window`, named after the window's owner); other results do nothing (`AppDelegate.swift:270-281`).
- Scrolling capture: a `.scrolling` result is converted from pixels to points and passed to `startScrolling`, which creates a [[ScrollCaptureSession]] held in `scrollSession` and calls `start()`. Its completion clears `scrollSession` and runs `finishCapture` (or ends the capture on cancel); a start failure shows the permission help or an error (`AppDelegate.swift:297-318`). The user scrolls by hand, so no Accessibility permission is needed.
- `finishCapture` awaits `publishStill` and keeps the capture guard set until it finishes. It opens the editor if requested or if review is needed; on review it shows a redaction alert even when the editor preference is off (`AppDelegate.swift:320-332`, `:361-367`).
- `publishStill` keeps the original in [[LibraryStore]]. When auto-redact is on, `StillCapturePublication` uses on-device [[Analyzer]] with custom terms and [[Renderer]] to prepare solid redactions. It requires readable OCR, a sensitive match and a valid flattened image. The actor saves the annotations and flattened render before any requested PNG copy via `Clipboard.writeCapturePNG` (see [[ImageFiles]]); invalid preparation, failed render persistence or a failed requested copy routes a protected still to review, never to an original-image copy. With protection off, a requested copy uses the original. The actor then posts `pinpointLibraryChanged` and starts `postProcess` (`AppDelegate.swift:334-358`; `Sources/PinpointCore/StillCapturePublication.swift:17-53`).
- Recording: `startRecording` hands the target, app and `captureDelay` to `RecordingController.record` (`AppDelegate.swift:371-376`). `recordingImported` posts `pinpointLibraryChanged`, opens the video in the default player when "open editor after capture" is on, runs `postProcess` on the poster frame without still-image protection, and starts `RecordingHandoffBuilder.shared.build` so the coding-agent handoff (transcript and key frames) is ready before the user asks for it (`:379-384`). See [[RecordingHandoffBuilder]].
- Recording status item: while recording or finishing, the menu bar icon turns into a red `record.circle` with the elapsed time (`m:ss`, updated by a 1 s timer in `.common` mode) and the Stop Recording item shows; while finishing it reads "Saving Recording…" and is disabled. Back at idle the timer stops and the camera icon returns (`AppDelegate.swift:386-422`).
- Quit: `applicationShouldTerminate` cancels a running countdown; if the controller holds a recording (starting, recording or finishing) it calls `stopForQuit`, which saves the recording to the library and then replies `NSApp.reply(toApplicationShouldTerminate: true)`, and returns `.terminateLater`; otherwise `.terminateNow` (`AppDelegate.swift:63-69`).
- `postProcess` runs off the main actor: OCR without faces and the offline name from `Analyzer.suggestedName` still run on the original for local search and naming. Only unprotected images can use the optional AI name and tags via [[Assistants]]; protected stills skip that step even after a successful redaction. For a recording, an OCR-based name becomes "Recording: <name>", and the generic fallback keeps the recording's own name (`AppDelegate.swift:425-448`). It avoids overwriting edits made meanwhile in an open editor, merging into the editor's meta and saving the result with a single `writeMeta` (`:450-464`). `makeClient`, AI naming and `writeMeta` failures are logged with `PinpointLog` rather than ignored; the offline name still applies when AI fails (`:430`, `:448`, `:461-462`).
- `openImage` prevents overlapping imports and uses `publishStill` for each readable file, with the same protection setting and custom terms but no automatic clipboard copy. It opens each imported image, returns to the last image that needs review, and reports unreadable or failed imports together after processing the batch (`AppDelegate.swift:495-523`).
- Shows in the Dock only while a window is open (`AppDelegate.swift:545-554`). Recording notices use an alert titled "Recording" (`:556-562`).

## Called by

- `main.swift`; [[MainView]] (`TopBar`, `EmptyEditor`) and [[AssistantPanel]] through `AppDelegate.shared` (`Sources/Pinpoint/MainWindow.swift:84-94`, `:219`, `Sources/Pinpoint/EditorView.swift:71`); [[MainWindowController]] `windowWillClose` (`MainWindow.swift:456-458`).

## Windows

[[AppController]] (`windows/src/Pinpoint.App/AppController.cs`) with `Program.cs`. Pinpoint runs from the taskbar-corner icon; shortcuts are Ctrl+Shift+1 to 5, Ctrl+Shift+6 and 7 to record (area or window, full screen) and Ctrl+Shift+L, and a second launch brings the running copy forward. The recording menu items, Capture Delay submenu and save-on-quit live in [[AppController]]; the recording state machine is [[RecordingController]].

## Related

[[Workspace]] · [[CaptureService]] · [[SelectionOverlay]] · [[ScrollCaptureSession]] · [[ScreenRecorder]] · [[Countdown]] · [[HotKeyCenter]] · [[LibraryStore]] · [[AppSettings]] · [[EditorModel]] · [[MainWindowController]] · [[RecordingHandoffBuilder]]

## Sources

- `Sources/Pinpoint/AppDelegate.swift` (lines 1-569)
- `Sources/PinpointCore/StillCapturePublication.swift` (lines 17-58)
- `Sources/Pinpoint/main.swift` (lines 1-6)

## Prior still-capture behavior

> [!stale]
> Historical only. The active behavior above supersedes this path in the approved `dev` working tree; these source ranges refer to baseline commit `d25f4f9`.
>
> `finishCapture` created the capture, posted `pinpointLibraryChanged`, optionally copied the original PNG, then triggered blur only if the editor opened. `autoRedactWhenReady` polled editor analysis up to 40 times every 0.25 s (`Sources/Pinpoint/AppDelegate.swift:319-333`, `:390-394` at `d25f4f9`). `openImage` saved and opened originals directly, without this protection path, and `postProcess` could request AI naming based on settings alone (`:397-419`, `:465-482` at `d25f4f9`).
