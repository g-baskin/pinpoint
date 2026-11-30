---
type: entity
title: "LibraryStore"
entity: LibraryStore
kind: class
entity_type: service
target: PinpointCore
path: "Sources/PinpointCore/Library.swift"
lines: "35-186"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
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
  - "[[RecordingHandoffBuilder]]"
tested_by:
  - "Tests/PinpointCoreTests/CoreTests.swift:109 LibraryTests"
  - "Tests/PinpointCoreTests/CoreTests.swift:310 RecordingTests"
  - "Tests/PinpointCoreTests/CoreTests.swift:598 RecordingHandoffTests.testRecordRoundTripsAndPaths"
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

The **library** on disk: one folder per capture, `<root>/<uuid>/{original.png, rendered.png, thumb.jpg, meta.json[, recording.mp4, handoff/]}` (`Sources/PinpointCore/Library.swift:41`). The three images are the **original**, **rendered** and **thumbnail**; a **screen recording** adds its video and uses a poster frame as the original, and later gets a `handoff/` folder for coding agents (see [[RecordingHandoffBuilder]]).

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
    public func handoffFolder(_ id: UUID) -> URL
    public func handoffMarkdownURL(_ id: UUID) -> URL
    public func handoffRecordURL(_ id: UUID) -> URL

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

Internal: `func writeThumb(_ image: CGImage, id: UUID) throws` and `static func writeThumb(_:to:)` (480 px JPEG at quality 0.8, `Library.swift:99-104`), `static let recordingFile = "recording.mp4"` (`:61`) and shared ISO-8601 `encoder`/`decoder` (`:67-70`).

## Behaviour

- `defaultRoot` is `~/Pictures/Pinpoint` (`Library.swift:47-49`).
- `create` writes the original, a thumbnail and `meta.json` (`Library.swift:72-80`). `save` bumps `modified` and, if given, writes the rendered image and refreshes the thumbnail (`:82-92`).
- `writeMeta` is serialised with a lock and written atomically (`Library.swift:94-97`).
- `createRecording` throws a `LibraryError` when the source file is missing ("The recording file is missing.") or empty, and uses `RecordingGeometry.placeholderPoster` when `poster` is nil; the meta takes the poster's size and `video = "recording.mp4"` (`Library.swift:110-118`).
- It builds the capture in a hidden `<root>/.staging-<uuid>` folder: moves the video in, writes `original.png`, `thumb.jpg` and `meta.json`, then renames the folder to `<root>/<uuid>`. On any failure it moves the video back to `source`, deletes the staging folder and rethrows, so no half-made capture is left; `loadAll` skips the staging folder because its name is not a UUID (`Library.swift:119-136`, `:144-148`).
- `loadAll` reads every UUID-named folder, newest first (`Library.swift:144-148`). `bestURL` returns `rendered.png` when it exists, else `original.png`, and `bestImage` loads it (`:152-157`). `delete` moves the folder to the Trash and returns where it went (`:169-174`).
- `videoURL` returns the recording file only when `meta.video` is a plain file name (non-empty, no `/`) and the file exists. `shareURL`, the file handed to other apps for drag-out and copied paths, is `videoURL` for recordings, else `bestURL` (`Library.swift:159-167`).
- `handoffFolder` is `<capture>/handoff/`, holding a recording's `frames/`, `transcript.json`, `handoff.json` and `handoff.md`; `handoffMarkdownURL` and `handoffRecordURL` point at `handoff.md` and `handoff.json` inside it. They only build paths and never check that the files exist (`Library.swift:62-65`). `delete` removes the handoff with the rest of the capture folder.
- `search` requires every query word to appear in name, tags (also as `#tag`), app, summary or OCR text (`Library.swift:176-185`).

> [!warning] Stored-data identifier
> Changing `defaultRoot` orphans users' captures without a launch-time migration (project AGENTS.md; `library/knowledge/private/architecture/ADR-2-stored-data-identifiers.md`). The folder-per-capture layout is `ADR-1-library-folder-per-capture.md`.

## Called by

- [[AppDelegate]] owns the single instance (`library`) and calls `create`, `meta`, `writeMeta`, `videoURL` (`Sources/Pinpoint/AppDelegate.swift:15`, `:323`, `:347`, `:406-431`, `:475`).
- [[ScreenRecorder]] `RecordingController.finish` calls `createRecording` (`Sources/Pinpoint/ScreenRecorder.swift:182-183`) and uses `LibraryError` for its own messages (`:196`, `:198`).
- [[RecordingHandoffBuilder]] calls `meta`, `videoURL`, `folder`, `handoffFolder` and `handoffMarkdownURL` (`Sources/Pinpoint/RecordingHandoffBuilder.swift:34`, `:43`, `:48-49`, `:71`).
- [[Workspace]] `open(id:)` (including `videoURL`), `saveCurrent()`, `closeIfDeleted()` (`Sources/Pinpoint/MainWindow.swift:32-51`).
- [[LibraryModel]] `loadAll`, `search`, `thumbURL`, `bestImage`, `shareURL`, `delete`, `meta`, `original`, `writeMeta`, plus `handoffMarkdownURL`, `handoffFolder`, `handoffRecordURL` and `videoURL` for recording handoffs (`Sources/Pinpoint/LibraryView.swift:24-166`); [[LibraryView]] drag-out uses `shareURL` (`:265`).
- [[EditorModel]] `save`, `writeMeta`, `renderedURL` (`Sources/Pinpoint/EditorModel.swift:93`, `:251`, `:280`).
- [[SettingsView]] shows `defaultRoot.path` (`Sources/Pinpoint/SettingsView.swift:127`).

## Windows

`LibraryStore` in `windows/src/Pinpoint.Core/Library.cs:44-197`. Default root is `%USERPROFILE%\Pictures\Pinpoint` (`Library.cs:52-61`). `Delete` sends the folder to the Recycle Bin through [[RecycleBin]]. Writes are atomic (`AtomicFile`). The thumbnail is `thumb.png` rather than `thumb.jpg`.

- Recordings: `RecordingFile` is `recording.mp4`; `HandoffFolder`, `HandoffMarkdownPath` and `HandoffRecordPath` build the same `handoff/` paths as macOS (`Library.cs:76-80`).
- `CreateRecording(movingVideoAt, poster, width, height, name, sourceApp)` throws `LibraryException` ("The recording file is missing." or "… is empty."), falls back to `RecordingGeometry.PlaceholderPoster`, and builds the capture in a hidden `.staging-<guid>` folder before renaming it into place. On failure it moves the video back and deletes the staging folder (`Library.cs:112-146`). `LibraryException` is the `LibraryError` counterpart (`:41`).
- `VideoPath` returns the video only when `meta.Video` is exactly `recording.mp4` (the only name Pinpoint writes, since `meta.json` may come from a synced folder) and the file exists; `SharePath` is `VideoPath`, else `BestPath` (`Library.cs:171-181`).
- Callers: [[RecordingController]] (`CreateRecording`), [[RecordingHandoffBuilder]] (Windows; `VideoPath` and the handoff paths), [[LibraryModel]] (Windows; `SharePath`, `HandoffMarkdownPath`), [[AppController]] (`VideoPath`).
- Tested by `RecordingLibraryTests` in `windows/tests/Pinpoint.Core.Tests/RecordingTests.cs:213-319`: `CreateRecordingMovesVideoAndWritesPoster` (`:247`), `CreateRecordingWithoutPosterWritesPlaceholder` (`:266`), `CreateRecordingRejectsMissingOrEmptySource` (`:277`), `SharePathPicksVideoForRecordingsAndHandoffPaths` (`:289`) and `VideoPathRejectsNamesOutsideTheFolder` (`:306`).

## Related

[[CaptureMeta]] · [[ImageFiles]] · [[LibraryModel]] · [[Workspace]] · [[EditorModel]] · [[AppDelegate]] · [[ScreenRecorder]] · [[RecordingGeometry]] · [[RecordingHandoff]] · [[RecordingHandoffBuilder]]

## Tested by

- `LibraryTests.testCreateSaveLoadSearch` (`Tests/PinpointCoreTests/CoreTests.swift:110`).
- `RecordingTests` (`Tests/PinpointCoreTests/CoreTests.swift:310-400`): `testCreateRecordingMovesVideoAndWritesPoster` (`:358`), `testCreateRecordingWithoutPosterWritesPlaceholder` (`:374`), `testCreateRecordingRejectsMissingOrEmptySource` (`:383`), `testShareURLPicksVideoForRecordings` (`:392`).
- `RecordingHandoffTests.testRecordRoundTripsAndPaths` checks the handoff folder and `handoff.md` paths (`Tests/PinpointCoreTests/CoreTests.swift:598-608`).

## Sources

- `Sources/PinpointCore/Library.swift` (lines 35-186)
