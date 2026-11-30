---
type: entity
title: "LibraryView"
entity: LibraryView
kind: struct
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/LibraryView.swift"
lines: "183-268"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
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

Private: `func card(_ m: CaptureMeta) -> some View` (`LibraryView.swift:226`). The shared `PlayBadge` view lives in `Sources/Pinpoint/MainWindow.swift:410-421` (see [[TrayView]]).

## Behaviour

- The search field binds to `model.query`; Auto-name calls `model.autoTag()`, Make Guide calls `model.makeGuide()` and is disabled with no selection; the folder button opens `model.store.root` (`LibraryView.swift:189-199`).
- The grid is a `LazyVGrid` of adaptive 190 pt columns over `model.filtered`, with an empty-state message for no captures or no matches (`LibraryView.swift:203-216`).
- The status line shows `model.status`, or the capture and selection counts when it is empty (`LibraryView.swift:218-222`).
- Each card shows the cached thumbnail, the capture name, its created date and up to three `#tags`. A selected card gets an accent border and its selection number, which is its step order in a guide (`LibraryView.swift:226-246`). A recording's thumbnail (its poster frame) carries a 30 pt `PlayBadge` (`:236`).
- Double-click calls `open(id)`; a single click calls `model.toggle` with `extend` true when Command or Shift is held (`LibraryView.swift:250-251`). For a recording, `open` plays the video, because [[Workspace]] `open(id:)` hands recordings to the default player.
- The context menu offers Open in Editor (Play Recording for a recording), Copy Image (Copy Preview Image for a recording), Copy File Path, Copy for AI agent and Export Handoff Folder… (recordings only), Show in Finder and Move to Trash (the whole selection when the card is selected) (`LibraryView.swift:252-263`). Copy File Path copies `LibraryStore.shareURL`, so a recording gives the video's path. Copy for AI agent calls `model.copyForAgent` and Export Handoff Folder… calls `model.exportHandoff` (`:256-259`); see [[RecordingHandoffBuilder]].
- Dragging a card provides `LibraryStore.shareURL`: the video for a recording, else the rendered image if it exists, else the original (`LibraryView.swift:264-266`).

## Called by

- [[MainView]] shows it when the library tab is active, opening captures through `ws.open(id:)` (`Sources/Pinpoint/MainWindow.swift:64`).

## Windows

The library section of `MainWindow` in `windows/src/Pinpoint.App/MainWindow.cs:515-613`.

## Related

[[LibraryModel]] · [[LibraryStore]] · [[MainView]] · [[Workspace]] · [[RecordingHandoffBuilder]]

## Sources

- `Sources/Pinpoint/LibraryView.swift` (lines 183-268)
