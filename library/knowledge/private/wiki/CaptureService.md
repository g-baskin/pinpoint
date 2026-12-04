---
type: entity
title: "CaptureService"
entity: CaptureService
kind: enum
entity_type: service
target: Pinpoint
path: "Sources/Pinpoint/CaptureService.swift"
lines: "6-229"
language: swift
status: developing
partial_scan: false
last_commit_hash: "cfaed51"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[Renderer]]"
  - "[[AppSettings]]"
  - "[[RecordingGeometry]]"
used_by:
  - "[[AppDelegate]]"
  - "[[SelectionOverlay]]"
  - "[[ScreenRecorder]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - capture
related:
  - "[[AppDelegate]]"
  - "[[SelectionOverlay]]"
  - "[[ScreenRecorder]]"
---

# CaptureService (and WindowInfo, CaptureError, RecordTarget, RecordingOptions)

## Purpose

Screen and window **capture** using ScreenCaptureKit (`Sources/Pinpoint/CaptureService.swift:24`), the stream setup for **screen recordings**, the Screen Recording permission help flow and the on-screen window list used by window picking.

## API (internal)

```swift
struct WindowInfo {
    let id: CGWindowID
    let owner: String
    let title: String
    let frame: CGRect   // global CG coordinates (top-left origin of the main display)
}

enum CaptureError: LocalizedError {
    case noPermission, noDisplay, noWindow
    var errorDescription: String?
}

@MainActor
enum CaptureService {
    static func hasPermission() -> Bool
    static func isPermissionError(_ error: Error) -> Bool
    static func showPermissionHelp()
    static func relaunch()
    static func openSettings()
    static func screenUnderMouse() -> NSScreen
    static func displayID(_ screen: NSScreen) -> CGDirectDisplayID
    static func cgOrigin(_ screen: NSScreen) -> CGPoint
    static func captureScreen(_ screen: NSScreen) async throws -> CGImage
    static func captureAllScreens() async throws -> CGImage
    static func captureWindow(_ windowID: CGWindowID, scale: CGFloat) async throws -> CGImage

    enum RecordTarget {
        case area(CGRect, NSScreen)       // pixels on that screen, top-left origin
        case window(WindowInfo, NSScreen)
        case screen(NSScreen)
        var screen: NSScreen
        var isWindow: Bool                // extension
    }
    struct RecordingOptions { var pointer: Bool; var systemAudio: Bool; var microphone: Bool }
    @available(macOS 15, *)
    static func recordingSetup(_ target: RecordTarget, options: RecordingOptions) async throws
        -> (filter: SCContentFilter, config: SCStreamConfiguration, width: Int, height: Int)
    static func visibleWindows() -> [WindowInfo]
}
```

## Behaviour

- `isPermissionError` treats any `CaptureError`, code -3801 (user declined) or a failed preflight as a permission problem (`CaptureService.swift:30-33`).
- `showPermissionHelp` asks macOS once, never resets an existing grant, and offers Restart Pinpoint, Open System Settings or Cancel, since macOS applies a new grant only after a restart (`CaptureService.swift:35-56`). `relaunch` reopens the bundle after 1.5 s through a `/bin/sh` helper, then quits; if the helper can't be launched it shows a "Couldn't restart Pinpoint" alert and does not quit (`:59-72`).
- `captureScreen` captures one display at its backing scale, excluding Pinpoint's own windows; the pointer is included only when [[AppSettings]] `showPointerInCaptures` is on (off by default) (`CaptureService.swift:95-108`).
- `captureAllScreens` stitches every display into one image laid out as arranged in System Settings, at the highest backing scale (`CaptureService.swift:111-132`).
- `captureWindow` captures one window independent of what covers it, without its shadow, with the same pointer setting (`CaptureService.swift:134-145`).
- `recordingSetup` (macOS 15+) builds the content filter and stream configuration for a recording. A window target uses a desktop-independent window filter sized to the window; area and screen targets use the display minus Pinpoint's own apps, an area adding a `sourceRect` from `RecordingGeometry.sourceRect`. Every output size goes through `RecordingGeometry.cappedPixelSize`, so the long edge is at most 1920 px (`RecordingGeometry.maxRecordingEdge`) with the aspect ratio kept and both sides even (`CaptureService.swift:164-190`).
- The recording config runs at up to 30 fps with queue depth 5 at best resolution, shows the pointer per `RecordingOptions.pointer`, captures system audio (excluding Pinpoint's own sound) and the microphone as asked, and drops window shadows for window targets (`CaptureService.swift:191-207`).
- Recording frames arrive as 4:2:0 YUV (`kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange`) with the ITU-R 709-2 color matrix and the sRGB color space, the format the H.264 encoder takes, so there is no per-frame BGRA-to-YUV conversion and each pixel moves 12 bits instead of 32 (`CaptureService.swift:199-202`).
- `visibleWindows` lists normal layer-0 windows of other apps, larger than 40 px, front to back (`CaptureService.swift:210-225`).

## Called by

- [[AppDelegate]] `applicationDidFinishLaunching`, `capture(_:)`, `handleSelection`, which also builds `RecordTarget`s (`Sources/Pinpoint/AppDelegate.swift:57-58`, `:207-261`, `:270-301`).
- [[ScreenRecorder]] `RecordingController.record` builds `RecordingOptions` and calls `recordingSetup`; it reuses `isPermissionError` and `showPermissionHelp` (`Sources/Pinpoint/ScreenRecorder.swift:107`, `:113`, `:122`).
- [[SelectionOverlay]] (`SelectionView.windowRect`) uses `cgOrigin`; `WindowInfo` appears in `SelectionResult` (`Sources/Pinpoint/SelectionOverlay.swift:6`, `:125`).

## Windows

`ScreenCapture`, `MonitorInfo` and `WindowInfo` in `windows/src/Pinpoint.App/ScreenCapture.cs:9-211`. It uses GDI, so there is no permission prompt. Window capture uses `PrintWindow` and returns null when the window draws nothing off-screen, falling back to the frozen screen (`ScreenCapture.cs:126-150`).

- `Screenshot(monitor)` and `ScreenshotAll()` honour "Show the pointer in screenshots": when it is on they take each display through `PointerShot` (Windows.Graphics.Capture, which includes the pointer) and fall back to GDI if that fails; when off they are `CaptureMonitor` and `CaptureAll` (`ScreenCapture.cs:54-81`).
- Screen recording on Windows lives in [[ScreenRecorder]] (`windows/src/Pinpoint.App/ScreenRecorder.cs`), which also holds the `RecordTarget` and `RecordingOptions` types that are part of `CaptureService` on macOS. [[RecordingController]] runs the recording state.

## Related

[[AppDelegate]] · [[SelectionOverlay]] · [[ScreenRecorder]] · [[RecordingGeometry]] · [[Renderer]] · [[UIRegionDetector]]

> [!note] Build coupling
> Screen Recording permission is tied to the code signature; `scripts/build-app.sh` and `scripts/release.sh` read `CFBundleIdentifier` from `Resources/Info.plist` for the ad-hoc signature.

## Sources

- `Sources/Pinpoint/CaptureService.swift` (lines 6-229)
