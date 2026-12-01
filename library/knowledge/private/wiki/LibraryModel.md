---
type: entity
title: "LibraryModel"
entity: LibraryModel
kind: class
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/LibraryView.swift"
lines: "5-181"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[LibraryStore]]"
  - "[[CaptureMeta]]"
  - "[[ImageFiles]]"
  - "[[AppSettings]]"
  - "[[LLMClient]]"
  - "[[Assistants]]"
  - "[[GuideBuilder]]"
  - "[[RecordingHandoff]]"
  - "[[RecordingHandoffBuilder]]"
used_by:
  - "[[Workspace]]"
  - "[[LibraryView]]"
  - "[[TrayView]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - library
related:
  - "[[LibraryStore]]"
  - "[[LibraryView]]"
  - "[[GuideBuilder]]"
---

# LibraryModel

## Purpose

The observable state behind the **library** grid: every **capture**'s meta, the search query, the ordered selection (which becomes the **step** order of a **guide**), a status line and a thumbnail cache. It also runs the library-level actions: copy, move to Trash, AI name and tag, make a guide, and copy or export a recording's handoff for a coding agent.

## API (internal)

```swift
@MainActor
final class LibraryModel: ObservableObject {
    let store: LibraryStore
    @Published var all: [CaptureMeta] = []
    @Published var query = ""
    @Published var selection: [UUID] = []
    @Published var status = ""
    @Published var busy = false
    let thumbs = NSCache<NSUUID, NSImage>()

    init(store: LibraryStore)

    var filtered: [CaptureMeta]
    func reload()
    func thumb(_ id: UUID) -> NSImage?
    func toggle(_ id: UUID, extend: Bool)
    func copy(_ id: UUID)
    func copyPath(_ id: UUID)
    func copyForAgent(_ id: UUID)
    func exportHandoff(_ id: UUID)
    func delete(_ ids: [UUID])
    func autoTag()
    func makeGuide()
}
```

## Behaviour

- `init` loads the library and observes `pinpointLibraryChanged`, clearing the thumbnail cache and reloading on each post (`LibraryView.swift:16-22`).
- `filtered` is `LibraryStore.search(all, query: query)` (`LibraryView.swift:24`).
- `reload()` calls `store.loadAll()` off the main actor, then drops selected IDs that no longer exist (`LibraryView.swift:26-32`).
- `thumb(_:)` reads `thumbURL` once and caches the `NSImage` (`LibraryView.swift:34-39`).
- `toggle(_:extend:)` appends or removes an ID when extending (Command or Shift click), otherwise selects only that capture or clears it (`LibraryView.swift:41-44`).
- `copy(_:)` writes `bestImage` with `Clipboard.writeImage`, adding the `bestURL` file so a terminal or Finder paste gets the file and an image app gets the pixels. The status reads "Copied the image. In a terminal it pastes as the file path.", or "Couldn't copy that capture: its image is missing or unreadable." (`LibraryView.swift:48-55`). `copyPath(_:)` copies `LibraryStore.shareURL`'s path as text (the video for a recording, else the best image), for pasting into a coding CLI in the terminal (`:57-61`).
- `copyForAgent(_:)` (recordings, macOS 15+) copies the text of the recording's `handoff.md` to the clipboard, so a coding agent gets the transcript and the key frames by absolute path. Below macOS 15 the status reads "Recording handoffs need macOS 15 or later." When a build is running or `handoff.md` is missing the status shows "Preparing handoff…" while `RecordingHandoffBuilder.markdownURL` builds it; then "Copied the handoff. Paste it into your coding agent.", or "Couldn't prepare the handoff: <reason>" (`LibraryView.swift:59-74`).
- `exportHandoff(_:)` (recordings, macOS 15+) asks for a destination with an `NSSavePanel` titled "Export Handoff Folder", suggesting "<name> handoff" with `/` and `:` replaced by `-`. It makes sure the handoff exists, reads `handoff.json` as a [[RecordingHandoff]] `HandoffRecord`, then writes a self-contained folder: `frames/`, `transcript.json`, the video under its own file name, and a fresh `handoff.md` from `RecordingHandoff.markdown` with relative paths (`frames`, the video name), so the folder still works when moved. If the destination already exists (the save panel has already asked to replace it) the old folder goes to the Trash rather than being deleted. Finder then selects `handoff.md`; the status reads "Exported the handoff: <folder>" or "Couldn't export the handoff: <reason>" (`LibraryView.swift:76-113`).
- `delete(_:)` moves each capture to the Trash through `store.delete`, counting failures instead of ignoring them, updates the selection and posts `pinpointLibraryChanged`. The status reads "Moved N to Trash.", or "Moved N to Trash; M couldn't be moved: <reason>" with the first failure's message when any move fails (`LibraryView.swift:115-125`).
- `autoTag()` names and tags the selection, or every capture with `aiNamed == false` when nothing is selected, using `AppSettings.shared.makeClient(fast: true)` and `Assistants.nameAndTags`, then writes each meta and reloads (`LibraryView.swift:121-143`). An AI or `writeMeta` error on one capture is caught and skipped; the final status "Named X of Y." gets " Last error: <message>" appended when any item failed (`:134-140`).
- `makeGuide()` builds one `GuideStep` per selected capture in selection order. With AI configured it asks `Assistants.writeGuide`; otherwise, or if AI fails, it uses `GuideBuilder.fallbackMarkdown`. `GuideBuilder.write` saves under `<library root>/Guides`, then the guide opens as `guide.html` and `guide.md` is revealed in Finder (`LibraryView.swift:145-173`).

## Called by

- [[Workspace]] creates it with the shared [[LibraryStore]] (`Sources/Pinpoint/MainWindow.swift:19`).
- [[LibraryView]] renders it and calls `copyForAgent` and `exportHandoff` from a recording card's context menu (`Sources/Pinpoint/LibraryView.swift:256-259`); [[TrayView]] observes it (`Sources/Pinpoint/MainWindow.swift:360`).

## Windows

`LibraryModel` in `windows/src/Pinpoint.App/LibraryModel.cs:9-227`.

- `CopyPath` copies `LibraryStore.SharePath`, so the video for a recording (`LibraryModel.cs:91-95`).
- `CopyForAgent` copies the text of `handoff.md` with the same status lines as macOS ("Preparing handoff…", "Copied the handoff. Paste it into your coding agent.", "Couldn't prepare the handoff: <reason>"), building it through [[RecordingHandoffBuilder]] `MarkdownPath` when needed (`LibraryModel.cs:98-113`).
- `ExportHandoff(id, owner)` asks for a parent folder with a folder picker ("Choose where to save the handoff folder") and names the export "<name> handoff", with characters not allowed in file names replaced by `-` and the name cut to 60 characters. If that folder already exists it asks before moving the old one to the Recycle Bin. `RecordingHandoffBuilder.Export` writes the folder, then File Explorer shows `handoff.md` (`LibraryModel.cs:115-144`).
- `Workspace.Open` plays a recording in the default video player through `AppController.OpenInDefaultApp`, or sets "Couldn't play that recording: its video is missing." (`LibraryModel.cs:261-268`).
- The library context menu for a recording offers Play Recording, Copy for AI agent, Export Handoff Folder… and Copy Preview Image, and Show in File Explorer reveals `SharePath` (`windows/src/Pinpoint.App/MainWindow.cs:502-517`).

## Related

[[LibraryStore]] · [[LibraryView]] · [[CaptureMeta]] · [[Assistants]] · [[GuideBuilder]] · [[Workspace]] · [[EditorModel]] · [[RecordingHandoff]] · [[RecordingHandoffBuilder]]

## Sources

- `Sources/Pinpoint/LibraryView.swift` (lines 5-181)
