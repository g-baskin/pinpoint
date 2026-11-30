---
type: entity
title: "LibraryView"
entity: LibraryView
kind: struct
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/LibraryView.swift"
lines: "127-208"
language: swift
status: developing
partial_scan: false
last_commit_hash: "cfaed51"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[LibraryModel]]"
  - "[[LibraryStore]]"
  - "[[CaptureMeta]]"
used_by:
  - "[[MainView]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - library
  - view
related:
  - "[[LibraryModel]]"
  - "[[MainView]]"
---

# LibraryView

## Purpose

The SwiftUI **library** grid in the main window: a search bar with Auto-name, Make Guide and open-folder buttons, a grid of capture cards, and a status line. **Screen recordings** get a play badge and play in the default video player.

## API (internal)

```swift
struct LibraryView: View {
    @ObservedObject var model: LibraryModel
    let open: (UUID) -> Void
}
```

Private: `func card(_ m: CaptureMeta) -> some View` (`LibraryView.swift:170`). The shared `PlayBadge` view lives in `Sources/Pinpoint/MainWindow.swift:410-421` (see [[TrayView]]).

## Behaviour

- The search field binds to `model.query`; Auto-name calls `model.autoTag()`, Make Guide calls `model.makeGuide()` and is disabled with no selection; the folder button opens `model.store.root` (`LibraryView.swift:133-143`).
- The grid is a `LazyVGrid` of adaptive 190 pt columns over `model.filtered`, with an empty-state message for no captures or no matches (`LibraryView.swift:147-160`).
- The status line shows `model.status`, or the capture and selection counts when it is empty (`LibraryView.swift:162-166`).
- Each card shows the cached thumbnail, the capture name, its created date and up to three `#tags`. A selected card gets an accent border and its selection number, which is its step order in a guide (`LibraryView.swift:170-190`). A recording's thumbnail (its poster frame) carries a 30 pt `PlayBadge` (`:180`).
- Double-click calls `open(id)`; a single click calls `model.toggle` with `extend` true when Command or Shift is held (`LibraryView.swift:194-195`). For a recording, `open` plays the video, because [[Workspace]] `open(id:)` hands recordings to the default player.
- The context menu offers Open in Editor (Play Recording for a recording), Copy Image (Copy Preview Image for a recording), Copy File Path, Show in Finder and Move to Trash (the whole selection when the card is selected) (`LibraryView.swift:196-203`). Copy File Path copies `LibraryStore.shareURL`, so a recording gives the video's path.
- Dragging a card provides `LibraryStore.shareURL`: the video for a recording, else the rendered image if it exists, else the original (`LibraryView.swift:204-206`).

## Called by

- [[MainView]] shows it when the library tab is active, opening captures through `ws.open(id:)` (`Sources/Pinpoint/MainWindow.swift:64`).

## Windows

The library section of `MainWindow` in `windows/src/Pinpoint.App/MainWindow.cs:515-613`.

## Related

[[LibraryModel]] · [[LibraryStore]] · [[MainView]] · [[Workspace]]

## Sources

- `Sources/Pinpoint/LibraryView.swift` (lines 127-208)
