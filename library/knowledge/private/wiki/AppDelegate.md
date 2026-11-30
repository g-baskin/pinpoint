---
type: entity
title: "AppDelegate"
entity: AppDelegate
kind: class
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/AppDelegate.swift"
lines: "1-526"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-27
updated: 2026-11-30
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

Private recording members: `recordingBox: AnyObject?` holds the [[ScreenRecorder]] `RecordingController`, because it needs macOS 15 and stored properties can't be availability-gated; the computed `recorder` creates it on first use and wires `onChange`, `onImported`, `onNotice` and `onError` (`AppDelegate.swift:23-40`). `microphoneItem` holds the status menu's Record Microphone item (`:27`).

`main.swift` (whole file):

```swift
let app = NSApplication.shared
let delegate = MainActor.assumeIsolated { AppDelegate() }
app.delegate = delegate
app.run()
```

## Behaviour

- Launch: accessory activation policy, menus, then hotkeys via [[HotKeyCenter]]: Control-Shift-1 area (id 1), -2 window (id 2), -3 screen (id 3), -4 all screens (id 5), -5 scrolling capture (id 6), -6 record area or window (id 7), -7 record full screen (id 8), -L library (id 4) (`AppDelegate.swift:47-55`). It does not prompt for Screen Recording at launch; it only asks after a capture fails (`:56-57`, `:263-264`).
- Menus: the menu bar item has a hidden Stop Recording item and separator at the top, the five capture items, Record Area or Window (Control-Shift-6), Record Full Screen (Control-Shift-7), a Record Microphone checkmark item, and a Capture Delay submenu (None, 3, 5, 10 seconds) (`AppDelegate.swift:98-132`). Below macOS 15 the record items and Record Microphone are disabled, and the two record items are titled "(Needs macOS 15)" (`:117-120`). The File menu also lists both record items (`:161-162`).
- Record Microphone: the item starts checked from [[AppSettings]] `recordMicrophone` (on by default) and `toggleRecordMicrophone` flips that setting, the same one as the Settings toggle. The status menu's delegate is the app delegate (`AppDelegate.swift:89`), so `menuNeedsUpdate` refreshes the checkmark each time the status menu opens, then returns without touching the delay items (`:114-116`, `:189-195`).
- Capture Delay: each item's tag is its seconds; choosing one stores `CaptureDelay.normalized(tag)` in [[AppSettings]] `captureDelay`, and `menuNeedsUpdate` checks the current value for the delay submenu (`AppDelegate.swift:188-198`).
- `capture(_:)` re-entrancy rules, in order (`AppDelegate.swift:206-224`):
  - Any capture or record shortcut while a [[Countdown]] runs cancels it and starts nothing.
  - A record mode below macOS 15 shows "Screen recording needs macOS 15 or later." A record mode while recording stops the recording (so the record shortcut toggles); while counting down, starting or finishing it does nothing.
  - During a scrolling capture, the scrolling shortcut finishes the session and every other mode is ignored.
  - Nothing starts while another capture is `capturing`.
  - `.recordScreen` skips the picker and records the screen under the mouse, with the frontmost app as the source.
- Screenshot delay: screenshots count down with [[Countdown]] before the screen is grabbed, and a cancel ends the capture; recordings pass 0 here because they count down after the area is picked (`AppDelegate.swift:225-231`).
- Screen and all-screens capture directly through [[CaptureService]]; area, window, scrolling and record-area freeze every display and show a [[SelectionOverlay]] on each (`recording: true` for `.recordArea`), with keyboard focus on the screen under the mouse (`AppDelegate.swift:232-260`). Window mode grabs the window itself; area mode crops the frozen image (`:281-295`).
- `handleSelection` for record modes clears `capturing` and starts a recording of the picked region (`.area`) or window (`.window`, named after the window's owner); other results do nothing (`AppDelegate.swift:269-280`).
- Scrolling capture: a `.scrolling` result is converted from pixels to points and passed to `startScrolling`, which creates a [[ScrollCaptureSession]] held in `scrollSession` and calls `start()`. Its completion clears `scrollSession` and runs `finishCapture` (or ends the capture on cancel); a start failure shows the permission help or an error (`AppDelegate.swift:296-317`). The user scrolls by hand, so no Accessibility permission is needed.
- `finishCapture` creates the capture in [[LibraryStore]], posts `pinpointLibraryChanged`, optionally copies the PNG, opens the editor and triggers auto-redact once [[EditorModel]] has its analysis (polls up to 40 times every 0.25 s) (`AppDelegate.swift:319-333`, `:390-394`).
- Recording: `startRecording` hands the target, app and `captureDelay` to `RecordingController.record` (`AppDelegate.swift:337-342`). `recordingImported` posts `pinpointLibraryChanged`, opens the video in the default player when "open editor after capture" is on, runs `postProcess` on the poster frame, and starts `RecordingHandoffBuilder.shared.build` so the coding-agent handoff (transcript and key frames) is ready before the user asks for it (`:344-350`). See [[RecordingHandoffBuilder]].
- Recording status item: while recording or finishing, the menu bar icon turns into a red `record.circle` with the elapsed time (`m:ss`, updated by a 1 s timer in `.common` mode) and the Stop Recording item shows; while finishing it reads "Saving Recording…" and is disabled. Back at idle the timer stops and the camera icon returns (`AppDelegate.swift:352-388`).
- Quit: `applicationShouldTerminate` cancels a running countdown; if the controller holds a recording (starting, recording or finishing) it calls `stopForQuit`, which saves the recording to the library and then replies `NSApp.reply(toApplicationShouldTerminate: true)`, and returns `.terminateLater`; otherwise `.terminateNow` (`AppDelegate.swift:62-68`).
- `postProcess` runs off the main actor: OCR without faces, the offline name from `Analyzer.suggestedName`, then optional AI name and tags via [[Assistants]]. For a recording, an OCR-based name becomes "Recording: <name>", and the generic fallback keeps the recording's own name (`AppDelegate.swift:397-413`). It avoids overwriting edits made meanwhile in an open editor, merging into the editor's meta and saving the result with a single `writeMeta` (`:421-434`). `makeClient`, AI naming and `writeMeta` failures are logged with `PinpointLog` rather than ignored; the offline name still applies when AI fails (`:402`, `:418`, `:431-432`).
- `openImage` imports each chosen file; unreadable images and failed `library.create` calls are collected and reported in one error alert ("Couldn't open N files:" plus a line per file) after the rest open (`AppDelegate.swift:465-482`).
- Shows in the Dock only while a window is open (`AppDelegate.swift:502-511`). Recording notices use an alert titled "Recording" (`:513-519`).

## Called by

- `main.swift`; [[MainView]] (`TopBar`, `EmptyEditor`) and [[AssistantPanel]] through `AppDelegate.shared` (`Sources/Pinpoint/MainWindow.swift:84-94`, `:219`, `Sources/Pinpoint/EditorView.swift:71`); [[MainWindowController]] `windowWillClose` (`MainWindow.swift:456-458`).

## Windows

[[AppController]] (`windows/src/Pinpoint.App/AppController.cs`) with `Program.cs`. Pinpoint runs from the taskbar-corner icon; shortcuts are Ctrl+Shift+1 to 5, Ctrl+Shift+6 and 7 to record (area or window, full screen) and Ctrl+Shift+L, and a second launch brings the running copy forward. The recording menu items, Capture Delay submenu and save-on-quit live in [[AppController]]; the recording state machine is [[RecordingController]].

## Related

[[Workspace]] · [[CaptureService]] · [[SelectionOverlay]] · [[ScrollCaptureSession]] · [[ScreenRecorder]] · [[Countdown]] · [[HotKeyCenter]] · [[LibraryStore]] · [[AppSettings]] · [[EditorModel]] · [[MainWindowController]] · [[RecordingHandoffBuilder]]

## Sources

- `Sources/Pinpoint/AppDelegate.swift` (lines 1-526)
- `Sources/Pinpoint/main.swift` (lines 1-6)
