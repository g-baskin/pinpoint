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

- [[AppDelegate]] creates one lazily in `recorder` (stored as `AnyObject` because stored properties can't be availability-gated), wires its callbacks, starts it from `startRecording`, stops it from the record shortcut or the Stop Recording item, and calls `stopForQuit` from `applicationShouldTerminate` (`Sources/Pinpoint/AppDelegate.swift:24-41`, `:64-69`, `:186-188`, `:210-216`, `:371-376`).

## Windows

`ScreenRecorder` in `windows/src/Pinpoint.App/ScreenRecorder.cs:41-312`, with its helpers in the same file: `RecordTarget` and `RecordingOptions` (`:19-34`, on macOS part of [[CaptureService]]), `AudioInput` (`:314-391`), `Gpu` (`:393-426`), `VideoScaler` (`:428-494`), `Mp4Writer` (`:496-689`), `CaptureInterop` (`:691-753`) and `PointerShot` (`:755-804`). The state machine is a separate class, [[RecordingController]]. The macOS recorder hands the whole file to the system; the Windows one builds the file itself:

- `RecordTarget` is `Area` (a rect in physical pixels relative to its monitor), `Window` or `Screen`; `ScreenRect` gives the on-screen rect for the outline, following a window's current frame (`ScreenRecorder.cs:18-32`). `RecordingOptions` holds pointer, system audio and microphone (`:34`).
- `Start` needs Windows 10 version 2004 or later. It creates a hardware D3D11 device (`Gpu`), a capture item for the window or monitor, an output size from `RecordingGeometry.CappedPixelSize` of the cropped area, the audio inputs, an `Mp4Writer`, and a free-threaded frame pool and capture session with pointer capture set from the options (`ScreenRecorder.cs:82-127`).
- Frames: each arriving frame is cropped to the area, fitted with `RecordingGeometry.FitRect` and converted to NV12 on the GPU by `VideoScaler`. A window that changes size recreates the pool and keeps the original output size, letterboxed (`ScreenRecorder.cs:157-196`). At most 30 frames a second are written; a 100 ms idle timer writes a held-back frame and repeats the last frame each second while the screen is still (`:198-229`).
- Audio: `AudioInput` wraps a WASAPI loopback (system audio) or microphone capture, converts each chunk to 48 kHz stereo floats with `AudioMath` and `LinearResampler`, and writes it into an [[AudioMixer]] at the shared clock (`ScreenRecorder.cs:314-391`). A pump thread reads the mix every 20 ms, 0.25 s behind the clock, and writes 16-bit PCM to the file as AAC (`:231-254`).
- A microphone that can't be opened or started (Windows privacy settings, or none) doesn't stop the recording: it sets `MicrophoneNote` to "Recording without the microphone: …", which the controller shows as a notice (`ScreenRecorder.cs:93-99`, `:111-118`, `:129-146`).
- `Mp4Writer` uses Media Foundation's sink writer with hardware transforms on, H.264 from GPU textures at a bitrate of width x height x 3, clamped to 2 to 12 Mbit/s, plus optional AAC. If the GPU path can't be set up it logs, deletes the partial file and copies frames to system memory instead (`ScreenRecorder.cs:496-594`).
- Failures on capture, timer or audio threads go to `Fail`, which raises `Failed` once; a closed window or disconnected display also fails ("The window being recorded was closed") (`ScreenRecorder.cs:101-102`, `:256-265`).
- `Stop` never throws: it stops the session and inputs, writes the last audio and repeats the last frame up to the moment Stop was pressed, then finishes the file. `Dispose` stops and frees the GPU objects and shuts Media Foundation down (`ScreenRecorder.cs:267-311`).
- `PointerShot.Capture(monitor)` takes one screenshot through Windows.Graphics.Capture with the pointer in it, because GDI leaves the pointer out; it waits up to 2 s for a frame (`ScreenRecorder.cs:755-788`). `ScreenCapture.Screenshot` and `ScreenshotAll` use it when "Show the pointer in screenshots" is on, falling back to GDI if it fails (`windows/src/Pinpoint.App/ScreenCapture.cs:54-81`).

## Related

[[AppDelegate]] · [[CaptureService]] · [[Countdown]] · [[RecordingGeometry]] · [[RecordingOutline]] · [[LibraryStore]] · [[CaptureMeta]] · [[AppSettings]]

## Sources

- `Sources/Pinpoint/ScreenRecorder.swift` (lines 1-277)
