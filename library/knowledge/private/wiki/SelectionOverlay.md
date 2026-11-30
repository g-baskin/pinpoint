---
type: entity
title: "SelectionOverlay"
entity: SelectionOverlay
kind: class
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/SelectionOverlay.swift"
lines: "4-397"
language: swift
status: developing
partial_scan: false
last_commit_hash: "cfaed51"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[CaptureService]]"
  - "[[UIRegionDetector]]"
used_by:
  - "[[AppDelegate]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - capture
related:
  - "[[AppDelegate]]"
  - "[[UIRegionDetector]]"
  - "[[CaptureService]]"
  - "[[ScrollCaptureSession]]"
  - "[[ScreenRecorder]]"
---

# SelectionOverlay (and SelectionResult, SelectionView)

## Purpose

The full-screen picker shown over a frozen screenshot for area, window, scrolling and record-area **capture modes**. Drag selects a region; click selects a window or panel; the screen edge, F or Return selects the whole screen; A selects all screens; S makes the next pick a scrolling capture; Esc or right-click cancels. In recording mode the pick becomes the recorded area and scrolling and all screens are hidden (`Sources/Pinpoint/SelectionOverlay.swift:12-14`).

## API (internal)

```swift
enum SelectionResult {
    case region(CGRect)          // pixels in the frozen screen image
    case window(WindowInfo, CGRect) // the window + its rect in frozen-image pixels
    case allScreens                 // every display stitched together
    case scrolling(CGRect)          // pixels in the frozen screen image, for a scrolling capture
    case cancelled
}

final class SelectionOverlay: NSWindow {
    let targetScreen: NSScreen
    init(screen: NSScreen, frozen: CGImage, windows: [WindowInfo], preferWindow: Bool, scrolling: Bool = false, recording: Bool = false, completion: @escaping (SelectionResult) -> Void)
    func present(makeKey: Bool)
    func dismiss()
}
```

Grouped private view: `private final class SelectionView: NSView` (`SelectionOverlay.swift:59-397`) does all drawing and input.

## Behaviour

- The window sits at screen-saver level on all Spaces (`SelectionOverlay.swift:22-28`). `present(makeKey:)` gives focus to one overlay; `dismiss()` closes without reporting, used when the selection finished on another screen (`:39-49`).
- Smart selection: unless `preferWindow`, hovering a window runs `UIRegionDetector.detect` on it (cached per window id) and highlights the smallest panel under the mouse; scroll or arrow keys step out to bigger or in to smaller parts (`SelectionOverlay.swift:149`, `:157-186`, `:392-393`).
- Within 10 points of a screen edge the whole screen is targeted (`SelectionOverlay.swift:89-90`, `:140-142`).
- A bottom toolbar offers Full Screen (F), All Screens (A), Scrolling (S) and Cancel (`SelectionOverlay.swift:71-81`, `:209-221`).
- Recording mode: the `recording` init flag (true for `CaptureMode.recordArea`) forces `scrollMode` off, cuts the toolbar to Full Screen and Cancel, makes the A and S keys do nothing, shows the hint "Record: drag an area · Click a window to record it · Edge = whole screen · …", and labels the whole-screen hover "Click to record" (`SelectionOverlay.swift:65`, `:100-101`, `:204-207`, `:250`, `:261-264`, `:390-391`). A pick still reports `.region` or `.window`, which [[AppDelegate]] turns into a recording.
- Scroll mode: the `scrolling` init flag (true for `CaptureMode.scrolling`) sets `scrollMode`; the Scrolling button or the S key toggles it. While on, the Scrolling button stays highlighted and the hint reads "Scrolling capture: click the part that scrolls… · S to turn off" (`SelectionOverlay.swift:96`, `:98-101`, `:257-260`, `:282`, `:328`, `:333`, `:391`).
- `pick(_:window:)` reports every pick: `.scrolling(rect)` in scroll mode, otherwise `.window` when a window is given, else `.region` (`SelectionOverlay.swift:335-338`).
- Every drawn rect passes `isUsable` because null or NaN rects crash NSBezierPath, and labels pass `safeLabel` to strip emoji that crashed CoreText (`SelectionOverlay.swift:188-191`, `:295-310`).
- On mouse up, through `pick`: a drag of 4+ px gives the dragged rect, a window hover the window, a panel its rect, otherwise the full screen; F, Return and the Full Screen button also go through `pick` (`SelectionOverlay.swift:326`, `:371-384`, `:389`).

## Called by

- [[AppDelegate]] `capture(_:)` creates one per screen and handles the result in `handleSelection` (`Sources/Pinpoint/AppDelegate.swift:234-249`, `:258-289`); `.scrolling` goes to `startScrolling` and a [[ScrollCaptureSession]]; in record-area mode `.region` and `.window` go to `startRecording` and [[ScreenRecorder]].

## Windows

`SelectionOverlay`, `SelectionView` and `SelectionResult` in `windows/src/Pinpoint.App/SelectionOverlay.cs:11-440`, one overlay per display over a frozen screenshot. Keys: drag for an area, click for a window or panel, F or Enter for the display, A for all displays, S for scrolling, Esc or right-click to cancel (`SelectionOverlay.cs:21-24`).

## Related

[[AppDelegate]] · [[UIRegionDetector]] · [[CaptureService]] · [[ScrollCaptureSession]] · [[ScreenRecorder]]

## Sources

- `Sources/Pinpoint/SelectionOverlay.swift` (lines 4-397)
