---
type: entity
title: "RecordingGeometry"
entity: RecordingGeometry
kind: enum
entity_type: utility
target: PinpointCore
path: "Sources/PinpointCore/Recording.swift"
lines: "4-85"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-30
updated: 2026-11-30
depends_on: []
used_by:
  - "[[CaptureService]]"
  - "[[ScreenRecorder]]"
  - "[[LibraryStore]]"
  - "[[AppDelegate]]"
  - "[[AppSettings]]"
  - "[[SettingsView]]"
  - "[[RecordingOutline]]"
tested_by:
  - "Tests/PinpointCoreTests/CoreTests.swift:310 RecordingTests"
  - "Tests/PinpointCoreTests/CoreTests.swift:649 SelectionAdjustTests.testControlOriginPrefersBelowThenAboveThenInside"
tags:
  - entity
  - pinpointcore
  - recording
related:
  - "[[ScreenRecorder]]"
  - "[[CaptureService]]"
  - "[[LibraryStore]]"
  - "[[RecordingOutline]]"
---

# RecordingGeometry (and CaptureDelay)

## Purpose

Pure helpers for **screen recordings**: geometry, the output size cap, file names, where the recording controls go and the fallback poster (`Sources/PinpointCore/Recording.swift:4-5`), plus `CaptureDelay`, the countdown choices before a screenshot or recording (`:77-78`). They live in `PinpointCore` so they can be tested.

## API

```swift
public enum RecordingGeometry {
    public static func sourceRect(pixelRect: CGRect, scale: CGFloat) -> CGRect
    public static func evenPixelSize(width: CGFloat, height: CGFloat) -> (width: Int, height: Int)
    public static let maxRecordingEdge: CGFloat = 1920
    public static func cappedPixelSize(width: CGFloat, height: CGFloat, maxEdge: CGFloat = maxRecordingEdge) -> (width: Int, height: Int)
    public static func fileName(date: Date, timeZone: TimeZone = .current) -> String
    public static func screenRect(pixelRect: CGRect, scale: CGFloat, screenFrame: CGRect) -> CGRect
    public static func appKitRect(cgRect: CGRect, mainScreenHeight: CGFloat) -> CGRect
    public static func controlOrigin(around r: CGRect, size: CGSize, in screen: CGRect, gap: CGFloat = 10) -> CGPoint
    public static func placeholderPoster(width: Int, height: Int) -> CGImage?
}

public enum CaptureDelay {
    public static let options = [0, 3, 5, 10]
    public static func normalized(_ seconds: Int) -> Int
    public static func label(_ seconds: Int) -> String
}
```

## Behaviour

- `sourceRect` divides a display-pixel rect (top-left origin) by the scale to get the points ScreenCaptureKit's `sourceRect` expects; a scale of 0 or less counts as 1 (`Recording.swift:6-10`).
- `evenPixelSize` rounds each side down to an even number, at least 2, because H.264 needs even dimensions; NaN, infinite or sub-2 values become 2 (`Recording.swift:12-20`).
- `maxRecordingEdge` is 1920 px, the longest edge a recording is encoded at, to save encoding work (`Recording.swift:22-23`).
- `cappedPixelSize` scales a size down so its long edge fits `maxEdge` (default `maxRecordingEdge`), keeping the aspect ratio, then passes it through `evenPixelSize`. Sizes already within the cap, or with a non-finite long edge, go straight to `evenPixelSize` unscaled (`Recording.swift:25-31`). For example 3456 x 2234 becomes 1920 x 1240 and 1200 x 3000 becomes 768 x 1920.
- `fileName` gives "Recording yyyy-MM-dd at HH.mm.ss.mp4" in the given time zone with a POSIX locale (`Recording.swift:33-40`).
- `screenRect` turns a pixel rect (top-left origin) on a screen into AppKit global points (bottom-left origin) using `sourceRect` and the screen frame; `appKitRect` flips a global CG rect into AppKit points against the main screen height (`Recording.swift:42-51`).
- `controlOrigin(around:size:in:gap:)` places the recording controls in AppKit coordinates, centred on the recorded rect and clamped 4 points inside `screen` (the visible frame, clear of the menu bar and Dock) horizontally. It goes `gap` (default 10) points below the rect if that fits, else `gap` points above it, else 24 points up from the rect's bottom edge (or the screen's, if lower), which is inside a full-screen recording (`Recording.swift:53-64`). For example a 160 x 36 panel around a 400 x 300 rect at (400, 300) on a 1440 x 875 screen lands at (520, 254).
- `placeholderPoster` draws a dark sRGB frame at the recorded size, clamped to 2...8192 px, for when no real frame can be read (`Recording.swift:66-74`).
- `CaptureDelay.normalized` maps any value outside `options` to 0; `label` gives "None" or "N seconds" (`Recording.swift:79-84`).

## Called by

- [[CaptureService]] `recordingSetup` uses `sourceRect` and `cappedPixelSize` for window, area and screen targets (`Sources/Pinpoint/CaptureService.swift:178`, `:185-188`).
- [[RecordingOutline]] places its outline with `screenRect` and `appKitRect`, and its Stop and elapsed-time controls with `controlOrigin` (`Sources/Pinpoint/RecordingOutline.swift:29`, `:87`, `:174`).
- [[ScreenRecorder]] names the temp file with `fileName` (`Sources/Pinpoint/ScreenRecorder.swift:111`).
- [[LibraryStore]] `createRecording` falls back to `placeholderPoster` (`Sources/PinpointCore/Library.swift:115`).
- [[AppSettings]] normalises `captureDelay`; [[AppDelegate]] builds the Capture Delay submenu; [[SettingsView]] builds the delay picker (`Sources/Pinpoint/AppSettings.swift:63`, `Sources/Pinpoint/AppDelegate.swift:122-133`, `:189`, `Sources/Pinpoint/SettingsView.swift:71-73`).

## Windows

`RecordingGeometry` and `CaptureDelay` in `windows/src/Pinpoint.Core/Recording.cs:6-77`, ported with the same rules (`:5`).

- Kept: `MaxRecordingEdge` (1920), `EvenPixelSize`, `CappedPixelSize` (which mirrors the Swift `max` NaN behaviour, `Recording.cs:24-25`), `FileName`, `ControlOrigin` and `PlaceholderPoster` (`Recording.cs:9-65`). `CaptureDelay.Options`, `Normalized` and `Label` match (`:69-77`).
- `FileName` takes a UTC `DateTime` and an optional `TimeZoneInfo` and formats with the invariant culture (`Recording.cs:32-36`).
- `ControlOrigin` works in screen coordinates with a top-left origin, so "below" is `MaxY + gap` and the fallback sits 24 px up from the bottom edge; `screen` is the work area (`Recording.cs:38-51`).
- Not ported: `sourceRect`, `screenRect` and `appKitRect`, which convert between pixels and AppKit points. Windows works in physical pixels throughout.
- Windows only: `FitRect` places a source inside the output size as large as fits, centred, keeping the aspect ratio and even pixel offsets for NV12; zero or invalid sizes give the whole output (`Recording.cs:53-61`). The recorder uses it to letterbox a window that changes size.
- `PlaceholderPoster` is a `PixelImage.Solid` of RGB 28, 28, 33, clamped to 2...8192 px (`Recording.cs:64-65`).
- Callers: [[ScreenRecorder]] (`CappedPixelSize`, `FitRect`), `RecordingController` (`FileName`, see [[RecordingController]]), [[RecordingOutline]] (`ControlOrigin`), [[LibraryStore]] `CreateRecording` (`PlaceholderPoster`), [[AppController]] and [[AppSettings]] (`CaptureDelay`).
- Tested by `RecordingGeometryTests` in `windows/tests/Pinpoint.Core.Tests/RecordingTests.cs:6-59`: `EvenAndCappedPixelSizes` (`:9`), `FileNameAndDelayOptions` (`:21`), `ControlOriginPrefersBelowThenAboveThenInside` (`:32`), `FitRectLetterboxesAndKeepsEvenPixels` (`:44`) and `PlaceholderPosterIsClampedAndDark` (`:53`).

## Related

[[ScreenRecorder]] · [[RecordingOutline]] · [[CaptureService]] · [[LibraryStore]] · [[Countdown]] · [[SelectionAdjust]]

## Tested by

- `RecordingTests` (`Tests/PinpointCoreTests/CoreTests.swift:310-413`): `testSourceRectConvertsPixelsToPoints` (`:328`), `testOutlineRectsConvertToAppKitPoints` (`:335`), `testEvenPixelSize` (`:344`, which also covers `cappedPixelSize` landscape, portrait, under-cap and NaN cases at `:348-351`), `testFileNameAndDelayOptions` (`:354`), and `testCreateRecordingWithoutPosterWritesPlaceholder` (`:387`) through `LibraryStore`.
- `SelectionAdjustTests.testControlOriginPrefersBelowThenAboveThenInside` (`Tests/PinpointCoreTests/CoreTests.swift:649-659`): below, above for a rect near the bottom, inside for a full-screen rect, and clamped to the left screen margin.

## Sources

- `Sources/PinpointCore/Recording.swift` (lines 1-85)
