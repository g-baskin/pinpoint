---
type: entity
title: "CaptureMeta"
entity: CaptureMeta
kind: struct
entity_type: data-model
target: PinpointCore
path: "Sources/PinpointCore/Library.swift"
lines: "5-33"
language: swift
status: developing
partial_scan: false
last_commit_hash: "cfaed51"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[Annotation]]"
used_by:
  - "[[LibraryStore]]"
  - "[[Handoff]]"
  - "[[EditorModel]]"
  - "[[Workspace]]"
  - "[[LibraryModel]]"
  - "[[AppDelegate]]"
  - "[[ScreenRecorder]]"
  - "[[LibraryView]]"
  - "[[TrayView]]"
tested_by:
  - "Tests/PinpointCoreTests/CoreTests.swift:109 LibraryTests"
  - "Tests/PinpointCoreTests/ProviderTests.swift:196 HandoffTests.testNotesRenderAndDecodeOldMeta"
  - "Tests/PinpointCoreTests/CoreTests.swift:349 RecordingTests.testOldMetaWithoutVideoStillDecodes"
tags:
  - entity
  - pinpointcore
  - library
related:
  - "[[LibraryStore]]"
  - "[[Annotation]]"
---

# CaptureMeta

## Purpose

Everything Pinpoint knows about one **capture**, stored as `meta.json` next to the images (`Sources/PinpointCore/Library.swift:5`): name, tags, OCR text, summary, source app, size, markup items, crop, whether AI named it and, for a **screen recording**, the video file name.

## API

```swift
public struct CaptureMeta: Codable, Identifiable, Equatable, Sendable {
    public var id: UUID
    public var created: Date
    public var modified: Date
    public var name: String
    public var tags: [String]
    public var ocrText: String
    public var summary: String?
    public var sourceApp: String?
    public var width: Int
    public var height: Int
    public var annotations: [Annotation]
    public var crop: CGRect?
    public var aiNamed: Bool
    public var video: String?   // recording file name in the capture folder; nil for screenshots

    public init(id: UUID = UUID(), created: Date = Date(), name: String, tags: [String] = [], ocrText: String = "",
                summary: String? = nil, sourceApp: String? = nil, width: Int, height: Int,
                annotations: [Annotation] = [], crop: CGRect? = nil, aiNamed: Bool = false, video: String? = nil)

    public var isRecording: Bool
}
```

## Behaviour

- `init` sets `modified` equal to `created` (`Library.swift:26`).
- `video` holds the recording's file name (`recording.mp4`) inside the capture folder; it is nil for screenshots (`Library.swift:20-21`). `isRecording` is `video != nil` (`:32`).
- `video` is optional, so `meta.json` files written before recordings existed still decode, with `isRecording` false (`Tests/PinpointCoreTests/CoreTests.swift:349-356`).

## Called by

- [[LibraryStore]] creates, saves, loads and searches it; `createRecording` sets `video` and `videoURL` reads it (`Library.swift:69-163`).
- [[Handoff]] `markdown(meta:...)` reads name, size, app and summary (`Handoff.swift:45-64`).
- [[EditorModel]] `meta`; [[Workspace]] `open(meta:image:)`; [[LibraryModel]] `all`; [[AppDelegate]] `finishCapture` and `postProcess` (which prefixes OCR-based names of recordings with "Recording: ", `Sources/Pinpoint/AppDelegate.swift:438-441`).
- [[LibraryView]] and [[TrayView]] read `isRecording` for the play badge and menu labels (`Sources/Pinpoint/LibraryView.swift:180`, `:197-198`; `Sources/Pinpoint/MainWindow.swift:386-392`).

## Windows

`CaptureMeta` record in `windows/src/Pinpoint.Core/Library.cs:7-39`. It writes the same `meta.json` format as the macOS app (`windows/README.md`).

- `Video` (`string?`) holds the recording's file name, null for screenshots and older `meta.json` files; `IsRecording` is `Video is not null` and is marked `[JsonIgnore]`, so it isn't written (`Library.cs:22-26`).
- [[LibraryStore]] `CreateRecording` sets `Video`; [[AppController]] `PostProcess` prefixes OCR-based names of recordings with "Recording: " and keeps the given name when OCR finds nothing better (`windows/src/Pinpoint.App/AppController.Publishing.cs:63-67`); the library grid, tray strip and context menu read `IsRecording` (`windows/src/Pinpoint.App/MainWindow.cs:485-486`, `:502`, `:593`).
- Tested by `RecordingLibraryTests.ReadsRecordingMetaWrittenByTheMacApp` and `OldMetaWithoutVideoStillDecodes` (`windows/tests/Pinpoint.Core.Tests/RecordingTests.cs:225`, `:237`).

## Related

[[LibraryStore]] · [[Annotation]] · [[EditorModel]] · [[LibraryModel]] · [[Handoff]] · [[ScreenRecorder]]

## Sources

- `Sources/PinpointCore/Library.swift` (lines 5-33)
