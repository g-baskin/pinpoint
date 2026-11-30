---
type: entity
title: "RecordingOutline"
entity: RecordingOutline
kind: class
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/RecordingOutline.swift"
lines: "4-200"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-30
updated: 2026-11-30
depends_on:
  - "[[CaptureService]]"
  - "[[RecordingGeometry]]"
  - "[[RecordingHandoff]]"
used_by:
  - "[[ScreenRecorder]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - capture
  - recording
related:
  - "[[ScreenRecorder]]"
  - "[[RecordingGeometry]]"
  - "[[ScrollCaptureSession]]"
---

# RecordingOutline (and RecordingControls, OutlineView, FirstClickButton)

## Purpose

What you see on screen while a **screen recording** runs: a red frame around what is being recorded, plus a floating panel with a red dot, the elapsed time and a Stop button just outside it. Both are Pinpoint windows, so recordings and screenshots leave them out (`Sources/Pinpoint/RecordingOutline.swift:4-5`). [[ScreenRecorder]]'s `RecordingController` creates one when recording starts and closes it on reset.

## API (internal)

```swift
@MainActor
final class RecordingOutline {
    init(_ target: CaptureService.RecordTarget, startedAt: Date, onStop: @escaping () -> Void)
    func close()
}
```

Private helpers in the same file: `OutlineView` draws the red border (`RecordingOutline.swift:92-108`); `RecordingControls` is the Stop panel (`:110-183`); `FirstClickButton` is an `NSButton` that acts on the first click (`:185-200`).

## Behaviour

### The outline

- A borderless, non-activating `NSPanel` at `.statusBar` level on all Spaces, clear, click-through (`ignoresMouseEvents`) and with `sharingType = .none` (`RecordingOutline.swift:16-25`).
- An area target is converted with `RecordingGeometry.screenRect`; a screen target uses the screen frame; a window target is followed (`RecordingOutline.swift:27-35`).
- `place(_:within:)` draws a 3-point border just outside the rect, clipped to the screen for area and screen targets; an empty result hides it. Each placement also places the controls against the visible frame of the screen the frame touches, else the main screen (`RecordingOutline.swift:8`, `:53-62`).
- A recorded window is polled every 0.2 s with `CGWindowListCopyWindowInfo`; the outline hides when the window is off screen and moves when its frame changes, using `RecordingGeometry.appKitRect` (`RecordingOutline.swift:64-89`).

### The controls

- `RecordingControls` is a second non-activating `.statusBar` panel with a shadow and `sharingType = .none`, so it never appears in the recording. It doesn't hide when Pinpoint deactivates and becomes key only if needed (`RecordingOutline.swift:118-130`).
- Its content is a HUD-material `NSVisualEffectView` with rounded corners holding a red `record.circle.fill` symbol, the elapsed time in monospaced digits and a red Stop button with a `stop.fill` image. The time and button have accessibility labels ("Elapsed recording time", "Stop Recording") and the button a tooltip (`RecordingOutline.swift:132-167`).
- `tick()` sets the time from `startedAt` with `RecordingHandoff.timestamp`, so it reads `m:ss` (or `h:mm:ss` from an hour on). The outline runs a 0.5 s timer in `.common` run-loop mode that calls it (`RecordingOutline.swift:36-40`, `:170`).
- `place(around:in:)` puts the panel at `RecordingGeometry.controlOrigin`: below the outline, else above it, else inside its bottom edge. It ticks once and shows the panel the first time (`RecordingOutline.swift:172-177`).
- The Stop button is a `FirstClickButton`: `acceptsFirstMouse` returns true, so one click stops the recording even though Pinpoint isn't the active app. It calls the `onStop` closure (`RecordingOutline.swift:145-154`, `:185-200`).
- `close()` stops both timers and closes the outline and the controls (`RecordingOutline.swift:43-51`).

## Called by

- [[ScreenRecorder]] `RecordingController` creates it once the stream starts, with `startedAt` and `{ [weak self] in self?.stop() }`, and closes it in `reset` (`Sources/Pinpoint/ScreenRecorder.swift:77`, `:128-130`, `:242-243`).

## Windows

`RecordingOutline` in `windows/src/Pinpoint.App/RecordingOutline.cs:16-140`, created by [[RecordingController]]. Same look and placement rules, built from two WPF windows:

- The frame is a transparent, topmost window with a 3 DIP red border, not in the taskbar and click-through. `Native.MakeOverlay` sets no-activate and tool-window styles and `WDA_EXCLUDEFROMCAPTURE`, so recordings and screenshots leave it out (`RecordingOutline.cs:35-42`; `windows/src/Pinpoint.App/Native.cs:107-113`).
- The controls window holds a red dot, the elapsed time ("Elapsed recording time") and a Stop button ("Stop Recording", tooltip "Stop recording") on a dark rounded panel. It uses the same overlay styles without click-through, and the button isn't focusable, so a click stops the recording without activating Pinpoint (`RecordingOutline.cs:44-79`).
- `Place` draws the frame just outside the recorded rect, clipped to the monitor for area and screen targets, and puts the controls at `RecordingGeometry.ControlOrigin` in the monitor's work area, scaled by the window's DPI. It reruns on DPI changes (`RecordingOutline.cs:109-129`).
- A 0.5 s timer sets the time with `RecordingHandoff.Timestamp`. A window target is polled every 0.2 s: the frame hides when the window is hidden or minimised and moves when its frame changes (`RecordingOutline.cs:84-107`).
- `Close` stops both timers and closes both windows once (`RecordingOutline.cs:131-139`).

## Related

[[ScreenRecorder]] · [[RecordingGeometry]] · [[RecordingHandoff]] · [[CaptureService]] · [[ScrollCaptureSession]] (which has its own outline and controls)

## Sources

- `Sources/Pinpoint/RecordingOutline.swift` (lines 1-200)
