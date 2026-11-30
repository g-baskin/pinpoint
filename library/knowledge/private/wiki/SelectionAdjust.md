---
type: entity
title: "SelectionAdjust"
entity: SelectionAdjust
kind: enum
entity_type: utility
target: PinpointCore
path: "Sources/PinpointCore/SelectionAdjust.swift"
lines: "3-66"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-30
updated: 2026-11-30
depends_on: []
used_by:
  - "[[SelectionOverlay]]"
tested_by:
  - "Tests/PinpointCoreTests/CoreTests.swift:615 SelectionAdjustTests"
tags:
  - entity
  - pinpointcore
  - capture
  - recording
related:
  - "[[SelectionOverlay]]"
  - "[[RecordingGeometry]]"
---

# SelectionAdjust (and SelectionHandle)

## Purpose

Pure geometry for resizing and moving a selected area before a **screen recording** starts (`Sources/PinpointCore/SelectionAdjust.swift:8-9`). `SelectionHandle` names the eight grab points on the area, in a top-left-origin (flipped) view (`:3-6`). It lives in `PinpointCore`, with no AppKit, so it is unit tested; [[SelectionOverlay]] draws the handles and feeds it mouse positions.

## API

```swift
public enum SelectionHandle: CaseIterable, Sendable {
    case topLeft, top, topRight, right, bottomRight, bottom, bottomLeft, left
}

public enum SelectionAdjust {
    public static let minSide: CGFloat = 16
    public static func point(_ h: SelectionHandle, of r: CGRect) -> CGPoint
    public static func handle(at p: CGPoint, in r: CGRect, tolerance: CGFloat = 8) -> SelectionHandle?
    public static func resize(_ r: CGRect, handle: SelectionHandle, to p: CGPoint, bounds: CGRect, minSide: CGFloat = minSide) -> CGRect
    public static func move(_ r: CGRect, by d: CGSize, within bounds: CGRect) -> CGRect
}
```

## Behaviour

- `minSide` is 16 points, the smallest side a resized area can have (`SelectionAdjust.swift:10-11`).
- `point(_:of:)` gives a handle's position: the corners, and the middle of each edge. "Top" is `minY` because the view is flipped (`SelectionAdjust.swift:13-24`).
- `handle(at:in:tolerance:)` checks the four corners first, each within `tolerance` (default 8 points) on both axes. Then it checks the edges anywhere along their length, extended by the tolerance, in the order top, bottom, left, right. A point well inside or outside the area gives nil (`SelectionAdjust.swift:26-40`).
- `resize(_:handle:to:bounds:minSide:)` clamps `p` to `bounds`, then moves only the edges the handle controls; the opposite edges stay put. A dragged edge stops `minSide` short of its opposite edge, so the area never flips or collapses. The result is intersected with `bounds` (`SelectionAdjust.swift:42-58`).
- `move(_:by:within:)` shifts the area by `d` and clamps its origin so it stays inside `bounds`, keeping its size (`SelectionAdjust.swift:60-65`).

## Called by

- [[SelectionOverlay]] (private `SelectionView`) in recording mode: `drawHandles` draws a box at each `point` (`Sources/Pinpoint/SelectionOverlay.swift:307-314`); `mouseDown` uses `handle(at:in:)` to choose a resize or a move (`:392-396`); `mouseDragged` calls `resize` or `move` with the view's bounds (`:405-415`).

## Windows

`SelectionHandle` and `SelectionAdjust` in `windows/src/Pinpoint.Core/Recording.cs:80-145`, with the same rules. Differences:

- `MinSide` is 16 device-independent pixels (`Recording.cs:85-86`); the overlay divides it by the display scale because it works in physical pixels (`windows/src/Pinpoint.App/SelectionOverlay.cs:424`).
- `AllHandles` lists the eight handles for drawing (`Recording.cs:88`). `HandleAt` is the `handle(at:in:)` counterpart and `Move` takes `dx` and `dy` rather than a size (`:103-117`, `:139-144`).
- The Windows [[SelectionOverlay]] (`SelectionView`) draws a handle box at each `Point`, picks the cursor with `HandleAt` (diagonal, vertical or horizontal resize arrows, a move cursor inside), and calls `Resize` or `Move` while dragging (`SelectionOverlay.cs:259-277`, `:422-426`, `:463-468`).
- Tested by `SelectionAdjustTests` in `windows/tests/Pinpoint.Core.Tests/RecordingTests.cs:61-99`: `HandleHitTesting` (`:67`), `ResizeMovesOnlyDraggedEdges` (`:79`), `ResizeKeepsMinimumSideAndBounds` (`:87`) and `MoveStaysInsideBounds` (`:94`).

## Related

[[SelectionOverlay]] · [[RecordingGeometry]]

## Tested by

- `SelectionAdjustTests` (`Tests/PinpointCoreTests/CoreTests.swift:615-660`): `testHandleHitTesting` (`:619`, corners, edges, the middle and outside), `testResizeMovesOnlyDraggedEdges` (`:628`), `testResizeKeepsMinimumSideAndBounds` (`:637`, the 16-point minimum and clamping to bounds) and `testMoveStaysInsideBounds` (`:644`). The same class also tests [[RecordingGeometry]] `controlOrigin` (`:649`).

## Sources

- `Sources/PinpointCore/SelectionAdjust.swift` (lines 1-66)
