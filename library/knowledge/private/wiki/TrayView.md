---
type: entity
title: "TrayView"
entity: TrayView
kind: struct
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/MainWindow.swift"
lines: "359-436"
language: swift
status: developing
partial_scan: false
last_commit_hash: "cfaed51"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[Workspace]]"
  - "[[LibraryModel]]"
  - "[[EditorModel]]"
  - "[[ZoomController]]"
used_by:
  - "[[MainView]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - view
related:
  - "[[LibraryModel]]"
  - "[[ZoomController]]"
---

# TrayView (and PlayBadge, ZoomControls)

## Purpose

The strip along the bottom of the main window: recent captures from the **library**, a search field, and zoom controls (`Sources/Pinpoint/MainWindow.swift:378`). `PlayBadge` marks **screen recordings** here and in [[LibraryView]].

## API (internal)

```swift
struct TrayView: View {
    @ObservedObject var ws: Workspace
    @ObservedObject var library: LibraryModel
    let model: EditorModel?
}

struct PlayBadge: View {
    var size: CGFloat = 30
}

struct ZoomControls: View {
    @ObservedObject var zoom: ZoomController
}
```

## Behaviour

- Shows up to 150 filtered thumbnails, outlining the open capture; click calls `ws.open(id:)`, which plays a recording in the default video player; the context menu offers Copy Image (Copy Preview Image for a recording), Copy File Path (the video's path for a recording, through `LibraryStore.shareURL`), Show in Finder and Move to Trash (`MainWindow.swift:398-419`). Each thumbnail's hit area is its rounded 92 by 62 box (`contentShape`, `MainWindow.swift:408`): the image fills and overflows that box, and `clipShape` alone clips only the drawing, so an older capture used to take clicks and copies meant for the newer one beside it.
- Under the search field it shows [[LibraryModel]]'s status when there is one (such as a copy result), else the capture count, with the full text in a tooltip (`MainWindow.swift:392-394`).
- A recording gets a 20 pt `PlayBadge` and the tooltip "<name> (recording)" (`MainWindow.swift:405`, `:410`).
- `PlayBadge`: a white `play.fill` symbol on a 60% black circle, sized from `size`, with the accessibility label "Recording" (`MainWindow.swift:432-442`).
- `ZoomControls`: zoom out and in by 1.25, percent label, Fit and 100% (`MainWindow.swift:444-457`).

## Called by

- `EditorBody` and `EmptyEditor` in [[MainView]] (`MainWindow.swift:202`, `:228`). `PlayBadge` is also used by [[LibraryView]] (`Sources/Pinpoint/LibraryView.swift:245`).

## Windows

The recent-captures strip in `windows/src/Pinpoint.App/MainWindow.cs:443-514`.

## Related

[[LibraryModel]] · [[ZoomController]] · [[Workspace]] · [[MainView]]

## Sources

- `Sources/Pinpoint/MainWindow.swift` (lines 377-457)
