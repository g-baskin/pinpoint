---
type: entity
title: "ScreenRecorder"
entity: ScreenRecorder
kind: class
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/ScreenRecorder.swift"
lines: "6-277"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-30
updated: 2026-11-30
depends_on:
  - "[[CaptureService]]"
  - "[[Countdown]]"
  - "[[RecordingGeometry]]"
  - "[[LibraryStore]]"
  - "[[AppSettings]]"
  - "[[PinpointLog]]"
  - "[[RecordingOutline]]"
used_by:
  - "[[AppDelegate]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - capture
  - recording
related:
  - "[[AppDelegate]]"
  - "[[CaptureService]]"
  - "[[Countdown]]"
  - "[[LibraryStore]]"
  - "[[RecordingOutline]]"
---

# ScreenRecorder (and RecordingController)

## Purpose

**Screen recording** on macOS 15 and later. `ScreenRecorder` wraps one `SCStream` whose `SCRecordingOutput` writes video, system audio and the microphone to an `.mp4` (`Sources/Pinpoint/ScreenRecorder.swift:6-9`). `RecordingController` is the single source of truth for recording state; every way a recording ends goes through `finish(_:)` (`:67-70`).

## API (internal)

```swift
@available(macOS 15, *)
final class ScreenRecorder: NSObject, SCStreamDelegate, SCStreamOutput, SCRecordingOutputDelegate, @unchecked Sendable {
    let url: URL
    let width: Int
    let height: Int
    init(filter: SCContentFilter, config: SCStreamConfiguration, url: URL, width: Int, height: Int, controller: RecordingController)
    func start() async throws
    func stop() async
}

@available(macOS 15, *)
@MainActor
final class RecordingController {
    enum State { case idle, countdown, starting, recording, finishing }
    enum FinishReason { case user, quit, failed(NSError) }
    private(set) var state: State
    private(set) var startedAt: Date?
    var onChange: (() -> Void)?
    var onImported: ((CaptureMeta, CGImage?) -> Void)?
    var onNotice: ((String) -> Void)?
    var onError: ((Error) -> Void)?
    init(library: LibraryStore)
    var holdsRecording: Bool
    func record(_ target: CaptureService.RecordTarget, app: String?, delay: Int) async
    func stop()
    func stopForQuit(_ done: @escaping () -> Void)
    func recorderStopped(_ error: NSError)
    func recorderFileFinished()
    func finish(_ reason: FinishReason) async
    static func isPlayable(_ url: URL) async -> Bool
    static func posterFrame(_ url: URL) async -> CGImage?
}
```

## Behaviour

### ScreenRecorder

- `start()` builds the stream, adds no-op `.screen` outputs (plus `.audio` and `.microphone` when the config asks for them) because some setups fail to record without a stream output, then adds an `SCRecordingOutput` writing H.264 `.mp4` to `url` and starts capture (`ScreenRecorder.swift:24-37`). Sample buffers are ignored (`:46`).
- `stop()` stops the stream and logs a `stopCapture` error rather than throwing; the file is final only when `recordingOutputDidFinishRecording` arrives (`ScreenRecorder.swift:39-44`).
- Delegate callbacks arrive on ScreenCaptureKit queues and are forwarded to the controller on the main actor through a weak reference: stream stop and recording failure call `recorderStopped`, finish calls `recorderFileFinished` (`ScreenRecorder.swift:48-64`).

### RecordingController

- `onChange` fires on every `state` change (`ScreenRecorder.swift:74`). `holdsRecording` is true while starting, recording or finishing, when a file may exist that must be saved before quitting (`:91-92`).
- `record(_:app:delay:)` runs only from `.idle`. With a delay it enters `.countdown` and awaits [[Countdown]] `run(seconds:on:)` on the target's screen; a cancelled countdown returns to `.idle` (`ScreenRecorder.swift:94-101`).
- It then enters `.starting`, drops the microphone when access is denied (asking once when undetermined), builds `RecordingOptions` from [[AppSettings]], picks a temp folder `pinpoint-<uuid>` with a `RecordingGeometry.fileName` file, and starts a `ScreenRecorder` from `CaptureService.recordingSetup` (`ScreenRecorder.swift:102-118`, `:251-257`).
- A start failure resets, then shows the permission help or `onError`; if a quit arrived while starting, it calls the quit callback instead (`ScreenRecorder.swift:119-125`).
- On success it moves to `.recording`, sets `startedAt` and shows a [[RecordingOutline]] for the target, passing `startedAt` and an `onStop` closure that calls `stop()`, so the outline's Stop button ends the recording. A stop that already moved state on skips this. A pending quit finishes at once; a denied microphone posts a notice through `onNotice` (`ScreenRecorder.swift:126-139`).
- `stop()` calls `finish(.user)` (`ScreenRecorder.swift:142`). `stopForQuit(_:)`: idle calls `done` at once, countdown cancels it then calls `done`, starting stores `done` for later, recording or finishing runs `finish(.quit)`, waits up to 10 s for `.idle`, then calls `done` (`:144-152`, `:222-224`).
- `recorderStopped` turns a stream error while recording into `finish(.failed)`; during finishing it counts as the file being done (`ScreenRecorder.swift:154-161`). `recorderFileFinished` resumes the waiter (`:163-168`).
- `finish(_:)` runs once, only from `.recording`: it enters `.finishing`, closes the outline and its controls, stops the stream unless the stream already failed, and waits up to 5 s for the file (`ScreenRecorder.swift:170-176`, `:209-220`, `:241-244`).
- A playable file gets a poster frame and is imported with `LibraryStore.createRecording` under the name "`<app or Screen>` recording `<date>`"; a failed stream that still saved a file posts "Recording stopped early: …. Saved what was recorded." A save error is reported, except on quit (`ScreenRecorder.swift:181-194`).
- No playable file: on quit it only logs; on a stream failure it shows the permission help or "Recording stopped: …. Nothing was saved."; after a user stop it reports that no playable video was produced (`ScreenRecorder.swift:195-202`).
- It resets to `.idle` before calling `onImported` or any alert, so a modal dialog never holds the recorder in `.finishing`. Reset deletes the temp file and folder when nothing was imported, else just the empty temp folder, and closes the outline too (`ScreenRecorder.swift:203-206`, `:226-239`).
- `isPlayable` needs the file to exist and `AVURLAsset` to report a video track with a positive duration (`ScreenRecorder.swift:259-266`). `posterFrame` uses `AVAssetImageGenerator` at 0 s, then 0.5 s, and returns nil when neither reads (`:268-276`).

## Called by

- [[AppDelegate]] creates one lazily in `recorder` (stored as `AnyObject` because stored properties can't be availability-gated), wires its callbacks, starts it from `startRecording`, stops it from the record shortcut or the Stop Recording item, and calls `stopForQuit` from `applicationShouldTerminate` (`Sources/Pinpoint/AppDelegate.swift:23-39`, `:61-67`, `:179-181`, `:326-331`).

## Windows

No Windows counterpart; the Windows preview has no screen recording.

## Related

[[AppDelegate]] · [[CaptureService]] · [[Countdown]] · [[RecordingGeometry]] · [[RecordingOutline]] · [[LibraryStore]] · [[CaptureMeta]] · [[AppSettings]]

## Sources

- `Sources/Pinpoint/ScreenRecorder.swift` (lines 1-277)
