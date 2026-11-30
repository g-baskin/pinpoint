---
type: entity
title: "RecordingGeometry"
entity: RecordingGeometry
kind: enum
entity_type: utility
target: PinpointCore
path: "Sources/PinpointCore/Recording.swift"
lines: "4-51"
language: swift
status: developing
partial_scan: false
last_commit_hash: "cfaed51"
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
tested_by:
  - "Tests/PinpointCoreTests/CoreTests.swift:310 RecordingTests"
tags:
  - entity
  - pinpointcore
  - recording
related:
  - "[[ScreenRecorder]]"
  - "[[CaptureService]]"
  - "[[LibraryStore]]"
---

# RecordingGeometry (and CaptureDelay)

## Purpose

Pure helpers for **screen recordings**: geometry, file names and the fallback poster (`Sources/PinpointCore/Recording.swift:4-5`), plus `CaptureDelay`, the countdown choices before a screenshot or recording (`:43-44`). They live in `PinpointCore` so they can be tested.

## API

```swift
public enum RecordingGeometry {
    public static func sourceRect(pixelRect: CGRect, scale: CGFloat) -> CGRect
    public static func evenPixelSize(width: CGFloat, height: CGFloat) -> (width: Int, height: Int)
    public static func fileName(date: Date, timeZone: TimeZone = .current) -> String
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
- `fileName` gives "Recording yyyy-MM-dd at HH.mm.ss.mp4" in the given time zone with a POSIX locale (`Recording.swift:22-29`).
- `placeholderPoster` draws a dark sRGB frame at the recorded size, clamped to 2...8192 px, for when no real frame can be read (`Recording.swift:31-40`).
- `CaptureDelay.normalized` maps any value outside `options` to 0; `label` gives "None" or "N seconds" (`Recording.swift:45-50`).

## Called by

- [[CaptureService]] `recordingSetup` uses `sourceRect` and `evenPixelSize` (`Sources/Pinpoint/CaptureService.swift:178`, `:185-188`).
- [[ScreenRecorder]] names the temp file with `fileName` (`Sources/Pinpoint/ScreenRecorder.swift:110`).
- [[LibraryStore]] `createRecording` falls back to `placeholderPoster` (`Sources/PinpointCore/Library.swift:111`).
- [[AppSettings]] normalises `captureDelay`; [[AppDelegate]] builds the Capture Delay submenu; [[SettingsView]] builds the delay picker (`Sources/Pinpoint/AppSettings.swift:63`, `Sources/Pinpoint/AppDelegate.swift:115-126`, `:182`, `Sources/Pinpoint/SettingsView.swift:71-73`).

## Windows

No Windows counterpart.

## Related

[[ScreenRecorder]] · [[CaptureService]] · [[LibraryStore]] · [[Countdown]]

## Tested by

- `RecordingTests` (`Tests/PinpointCoreTests/CoreTests.swift:310-400`): `testSourceRectConvertsPixelsToPoints` (`:328`), `testEvenPixelSize` (`:335`), `testFileNameAndDelayOptions` (`:341`), and `testCreateRecordingWithoutPosterWritesPlaceholder` (`:374`) through `LibraryStore`.

## Sources

- `Sources/PinpointCore/Recording.swift` (lines 1-51)
