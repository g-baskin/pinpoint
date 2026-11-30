---
type: entity
title: "SelectionOverlay"
entity: SelectionOverlay
kind: class
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/SelectionOverlay.swift"
lines: "4-452"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[CaptureService]]"
  - "[[UIRegionDetector]]"
  - "[[SelectionAdjust]]"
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
  - "[[SelectionAdjust]]"
---

# SelectionOverlay (and SelectionResult, SelectionView)

## Purpose

The full-screen picker shown over a frozen screenshot for area, window, scrolling and record-area **capture modes**. Drag selects a region; click selects a window or panel; the screen edge, F or Return selects the whole screen; A selects all screens; S makes the next pick a scrolling capture; Esc or right-click cancels. In recording mode the pick becomes the recorded area and scrolling and all screens are hidden; a dragged area or a clicked panel can then be resized or moved before Record or Return starts the recording (`Sources/Pinpoint/SelectionOverlay.swift:12-14`).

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

Grouped private view: `private final class SelectionView: NSView` (`SelectionOverlay.swift:59-452`) does all drawing and input.

## Behaviour

- The window sits at screen-saver level on all Spaces (`SelectionOverlay.swift:22-29`). `present(makeKey:)` gives focus to one overlay; `dismiss()` closes without reporting, used when the selection finished on another screen (`:39-49`).
- Smart selection: unless `preferWindow`, hovering a window runs `UIRegionDetector.detect` on it (cached per window id) and highlights the smallest panel under the mouse; scroll or arrow keys step out to bigger or in to smaller parts (`SelectionOverlay.swift:92`, `:157-199`, `:447-448`).
- Within 10 points of a screen edge the whole screen is targeted (`SelectionOverlay.swift:90-91`, `:153-155`).
- A bottom toolbar offers Full Screen (F), All Screens (A), Scrolling (S) and Cancel; in recording mode it can also offer Record (Return) (`SelectionOverlay.swift:71-82`, `:217-221`, `:229-240`).
- Recording mode: the `recording` init flag (true for `CaptureMode.recordArea`) forces `scrollMode` off, cuts the toolbar to Full Screen and Cancel, makes the A and S keys do nothing, shows the hint "Record: drag an area · Click a window to record it · Edge = whole screen · …", and labels the whole-screen hover "Click to record" (`SelectionOverlay.swift:65`, `:106`, `:218-219`, `:272`, `:288-291`, `:445-446`).
- Adjusting the recorded area: in recording mode a drag of 4+ points, or a click on a smart-selected panel, does not record at once. It sets `adjusting` to that rect through `setAdjusting`, which also resets the cursor rects (`SelectionOverlay.swift:98-101`, `:223-227`, `:430`, `:435`). While adjusting:
  - The area stays highlighted with a white, blue-edged 8-point box at each [[SelectionAdjust]] handle, its size label adds "Drag the edges to resize or the middle to move · Return to record · Esc to cancel", the bottom hint reads "Adjust the area, then click Record or press Return · Drag outside it to start over · …", the crosshair is hidden and the toolbar shows a highlighted Record (Return) button before Full Screen and Cancel (`SelectionOverlay.swift:250`, `:266-267`, `:278`, `:284-287`, `:297`, `:307-314`, `:318`, `:219`).
  - Cursor rects show an open hand inside the area (inset 8 points) and up-down or left-right resize cursors along its edges (`SelectionOverlay.swift:117-128`).
  - Mouse down on a handle or edge (`SelectionAdjust.handle(at:in:)`) starts a resize; inside the area starts a move; anywhere else clears the area and starts a new drag (`SelectionOverlay.swift:392-396`). Dragging calls `SelectionAdjust.resize` or `SelectionAdjust.move` against the view bounds (`:404-415`), and mouse up ends the adjust drag (`:427`).
  - The Record button, Return or Enter picks the adjusted area as `.region` (`SelectionOverlay.swift:362`, `:441`). F and the Full Screen button still pick the whole screen; Esc and right-click cancel.
- In recording mode a click on a whole window, the screen edge or bare desktop, F and the Full Screen button still record at once, through `pick` (`SelectionOverlay.swift:363`, `:433-437`, `:444`). A pick reports `.region` or `.window`, which [[AppDelegate]] turns into a recording.
- Scroll mode: the `scrolling` init flag (true for `CaptureMode.scrolling`) sets `scrollMode`; the Scrolling button or the S key toggles it. While on, the Scrolling button stays highlighted and the hint reads "Scrolling capture: click the part that scrolls… · S to turn off" (`SelectionOverlay.swift:96-97`, `:106`, `:280-283`, `:318`, `:365`, `:370`, `:446`).
- `pick(_:window:)` reports every pick: `.scrolling(rect)` in scroll mode, otherwise `.window` when a window is given, else `.region` (`SelectionOverlay.swift:372-375`).
- Every drawn rect passes `isUsable` because null or NaN rects crash NSBezierPath, and labels pass `safeLabel` to strip emoji that crashed CoreText (`SelectionOverlay.swift:201-204`, `:329-356`).
- On mouse up, outside recording mode, through `pick`: a drag of 4+ points gives the dragged rect, a window hover the window, a panel its rect, otherwise the full screen; F, Return and the Full Screen button also go through `pick` (`SelectionOverlay.swift:363`, `:424-438`, `:444`).

## Called by

- [[AppDelegate]] `capture(_:)` creates one per screen and handles the result in `handleSelection` (`Sources/Pinpoint/AppDelegate.swift:245-260`, `:269-300`); `.scrolling` goes to `startScrolling` and a [[ScrollCaptureSession]]; in record-area mode `.region` and `.window` go to `startRecording` and [[ScreenRecorder]].

## Windows

`SelectionOverlay`, `SelectionView` and `SelectionResult` in `windows/src/Pinpoint.App/SelectionOverlay.cs:11-535`, one overlay per display over a frozen screenshot. Keys: drag for an area, click for a window or panel, F or Enter for the display, A for all displays, S for scrolling, Esc or right-click to cancel (`SelectionOverlay.cs:21-26`).

- Recording mode: the `recording` constructor flag (set by [[AppController]] for `CaptureMode.RecordArea`) turns scrolling off, cuts the toolbar to Full Screen and Cancel, makes A and S do nothing, shows "Record: drag an area · Click a window to record it · Edge = whole screen · …" and labels the whole-screen hover "Click to record" (`SelectionOverlay.cs:35`, `:50`, `:151-154`, `:243-245`, `:332`, `:341-345`, `:527-528`).
- A drag of 4+ pixels or a click on a panel doesn't record at once: `SetAdjusting` keeps the area, drawn with white, accent-edged 8 px handles from [[SelectionAdjust]], the size label hint "Drag the edges to resize or the middle to move · Enter to record · Esc to cancel", and a highlighted "Record (Enter)" button first in the toolbar (`SelectionOverlay.cs:236`, `:251-257`, `:270-277`, `:324-325`, `:337`, `:363`, `:497-506`).
- While adjusting, the cursor shows resize arrows over handles and edges and a move cursor inside. Mouse down on a handle resizes, inside moves, and outside clears the area for a new drag; the Record button or Enter picks the adjusted area (`SelectionOverlay.cs:267-268`, `:393`, `:422-435`, `:463-470`, `:488-494`, `:522`).

## Related

[[AppDelegate]] · [[UIRegionDetector]] · [[SelectionAdjust]] · [[CaptureService]] · [[ScrollCaptureSession]] · [[ScreenRecorder]]

## Sources

- `Sources/Pinpoint/SelectionOverlay.swift` (lines 4-452)
