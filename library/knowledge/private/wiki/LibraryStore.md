---
type: entity
title: "LibraryStore"
entity: LibraryStore
kind: class
entity_type: service
target: PinpointCore
path: "Sources/PinpointCore/Library.swift"
lines: "35-182"
language: swift
status: developing
partial_scan: false
last_commit_hash: "cfaed51"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[CaptureMeta]]"
  - "[[ImageFiles]]"
  - "[[RecordingGeometry]]"
used_by:
  - "[[AppDelegate]]"
  - "[[Workspace]]"
  - "[[LibraryModel]]"
  - "[[EditorModel]]"
  - "[[SettingsView]]"
  - "[[ScreenRecorder]]"
tested_by:
  - "Tests/PinpointCoreTests/CoreTests.swift:109 LibraryTests"
  - "Tests/PinpointCoreTests/CoreTests.swift:310 RecordingTests"
tags:
  - entity
  - pinpointcore
  - library
  - storage
related:
  - "[[CaptureMeta]]"
  - "[[LibraryModel]]"
  - "[[Workspace]]"
---

# LibraryStore (and LibraryError)

## Purpose

The **library** on disk: one folder per capture, `<root>/<uuid>/{original.png, rendered.png, thumb.jpg, meta.json[, recording.mp4]}` (`Sources/PinpointCore/Library.swift:41`). The three images are the **original**, **rendered** and **thumbnail**; a **screen recording** adds its video and uses a poster frame as the original.

## API

```swift
public struct LibraryError: LocalizedError, Sendable {
    public let message: String
    public init(_ message: String)
    public var errorDescription: String?   // message
}

public final class LibraryStore: @unchecked Sendable {
    public let root: URL
    public static var defaultRoot: URL
    public init(root: URL = LibraryStore.defaultRoot)

    public func folder(_ id: UUID) -> URL
    public func originalURL(_ id: UUID) -> URL
    public func renderedURL(_ id: UUID) -> URL
    public func thumbURL(_ id: UUID) -> URL
    public func metaURL(_ id: UUID) -> URL

    @discardableResult
    public func create(image: CGImage, name: String = "Capture", sourceApp: String? = nil) throws -> CaptureMeta
    @discardableResult
    public func createRecording(movingVideoAt source: URL, poster: CGImage?, width: Int, height: Int,
                                name: String = "Recording", sourceApp: String? = nil) throws -> CaptureMeta
    public func save(_ meta: CaptureMeta, rendered: CGImage? = nil) throws
    public func writeMeta(_ meta: CaptureMeta) throws
    public func meta(_ id: UUID) -> CaptureMeta?
    public func loadAll() -> [CaptureMeta]
    public func original(_ id: UUID) -> CGImage?
    public func bestURL(_ id: UUID) -> URL
    public func bestImage(_ id: UUID) -> CGImage?
    public func videoURL(_ id: UUID) -> URL?
    public func shareURL(_ id: UUID) -> URL
    @discardableResult public func delete(_ id: UUID) throws -> URL?
    public static func search(_ metas: [CaptureMeta], query: String) -> [CaptureMeta]
}
```

Internal: `func writeThumb(_ image: CGImage, id: UUID) throws` and `static func writeThumb(_:to:)` (480 px JPEG at quality 0.8, `Library.swift:95-100`), `static let recordingFile = "recording.mp4"` (`:61`) and shared ISO-8601 `encoder`/`decoder` (`:63-66`).

## Behaviour

- `defaultRoot` is `~/Pictures/Pinpoint` (`Library.swift:47-49`).
- `create` writes the original, a thumbnail and `meta.json` (`Library.swift:68-76`). `save` bumps `modified` and, if given, writes the rendered image and refreshes the thumbnail (`:78-88`).
- `writeMeta` is serialised with a lock and written atomically (`Library.swift:90-93`).
- `createRecording` throws a `LibraryError` when the source file is missing ("The recording file is missing.") or empty, and uses `RecordingGeometry.placeholderPoster` when `poster` is nil; the meta takes the poster's size and `video = "recording.mp4"` (`Library.swift:106-114`).
- It builds the capture in a hidden `<root>/.staging-<uuid>` folder: moves the video in, writes `original.png`, `thumb.jpg` and `meta.json`, then renames the folder to `<root>/<uuid>`. On any failure it moves the video back to `source`, deletes the staging folder and rethrows, so no half-made capture is left; `loadAll` skips the staging folder because its name is not a UUID (`Library.swift:115-132`, `:140-144`).
- `loadAll` reads every UUID-named folder, newest first (`Library.swift:140-144`). `bestURL` returns `rendered.png` when it exists, else `original.png`, and `bestImage` loads it (`:148-153`). `delete` moves the folder to the Trash and returns where it went (`:165-170`).
- `videoURL` returns the recording file only when `meta.video` is a plain file name (non-empty, no `/`) and the file exists. `shareURL`, the file handed to other apps for drag-out and copied paths, is `videoURL` for recordings, else `bestURL` (`Library.swift:155-163`).
- `search` requires every query word to appear in name, tags (also as `#tag`), app, summary or OCR text (`Library.swift:172-181`).

> [!warning] Stored-data identifier
> Changing `defaultRoot` orphans users' captures without a launch-time migration (project AGENTS.md; `library/knowledge/private/architecture/ADR-2-stored-data-identifiers.md`). The folder-per-capture layout is `ADR-1-library-folder-per-capture.md`.

## Called by

- [[AppDelegate]] owns the single instance (`library`) and calls `create`, `meta`, `writeMeta`, `videoURL` (`Sources/Pinpoint/AppDelegate.swift:15`, `:312`, `:336`, `:394-419`, `:463`).
- [[ScreenRecorder]] `RecordingController.finish` calls `createRecording` (`Sources/Pinpoint/ScreenRecorder.swift:182-183`) and uses `LibraryError` for its own messages (`:196`, `:198`).
- [[Workspace]] `open(id:)` (including `videoURL`), `saveCurrent()`, `closeIfDeleted()` (`Sources/Pinpoint/MainWindow.swift:32-51`).
- [[LibraryModel]] `loadAll`, `search`, `thumbURL`, `bestImage`, `shareURL`, `delete`, `meta`, `original`, `writeMeta` (`Sources/Pinpoint/LibraryView.swift:24-110`); [[LibraryView]] drag-out uses `shareURL` (`:205`).
- [[EditorModel]] `save`, `writeMeta`, `renderedURL` (`Sources/Pinpoint/EditorModel.swift:93`, `:251`, `:280`).
- [[SettingsView]] shows `defaultRoot.path` (`Sources/Pinpoint/SettingsView.swift:127`).

## Windows

`LibraryStore` in `windows/src/Pinpoint.Core/Library.cs:37-137`. Default root is `%USERPROFILE%\Pictures\Pinpoint` (`Library.cs:45-54`). `Delete` sends the folder to the Recycle Bin through [[RecycleBin]] (`Library.cs:60`, `:123`). Writes are atomic (`AtomicFile`).

## Related

[[CaptureMeta]] · [[ImageFiles]] · [[LibraryModel]] · [[Workspace]] · [[EditorModel]] · [[AppDelegate]] · [[ScreenRecorder]] · [[RecordingGeometry]]

## Tested by

- `LibraryTests.testCreateSaveLoadSearch` (`Tests/PinpointCoreTests/CoreTests.swift:110`).
- `RecordingTests` (`Tests/PinpointCoreTests/CoreTests.swift:310-400`): `testCreateRecordingMovesVideoAndWritesPoster` (`:358`), `testCreateRecordingWithoutPosterWritesPlaceholder` (`:374`), `testCreateRecordingRejectsMissingOrEmptySource` (`:383`), `testShareURLPicksVideoForRecordings` (`:392`).

## Sources

- `Sources/PinpointCore/Library.swift` (lines 35-182)
