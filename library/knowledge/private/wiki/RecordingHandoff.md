---
type: entity
title: "RecordingHandoff"
entity: RecordingHandoff
kind: enum
entity_type: module
target: PinpointCore
path: "Sources/PinpointCore/RecordingHandoff.swift"
lines: "1-177"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-30
updated: 2026-11-30
depends_on: []
used_by:
  - "[[RecordingHandoffBuilder]]"
  - "[[LibraryModel]]"
tested_by:
  - "Tests/PinpointCoreTests/CoreTests.swift:515 RecordingHandoffTests"
tags:
  - entity
  - pinpointcore
  - handoff
  - recording
related:
  - "[[RecordingHandoffBuilder]]"
  - "[[Handoff]]"
  - "[[LibraryStore]]"
---

# RecordingHandoff (and TranscriptSegment, KeyFrame, TranscriptWord, FrameSample, HandoffRecord)

## Purpose

The pure logic behind a **screen recording**'s **handoff** for coding agents: it joins recognised words into spoken lines, picks the key frames worth saving, and writes `handoff.md`, a time-ordered timeline of screen images and quotes (`Sources/PinpointCore/RecordingHandoff.swift:49-51`). It has no AVFoundation or Speech code, so it is unit tested; [[RecordingHandoffBuilder]] does the media work in the app target. The screenshot counterpart is [[Handoff]].

## API

```swift
public struct TranscriptSegment: Codable, Equatable, Sendable { var start: Double; var end: Double; var text: String }
public struct KeyFrame: Codable, Equatable, Sendable { var time: Double; var file: String }
public struct TranscriptWord: Equatable, Sendable { var text: String; var start: Double; var duration: Double }
public struct FrameSample: Equatable, Sendable { var time: Double; var signature: [UInt8] }
public struct HandoffRecord: Codable, Equatable, Sendable {
    var name: String; var app: String?; var duration: Double
    var segments: [TranscriptSegment]; var frames: [KeyFrame]
    var transcriptNote: String?
}

public enum RecordingHandoff {
    public static let maxGap = 1.2
    public static let maxLineLength = 12.0
    public static let changeThreshold = 0.06
    public static let minSpacing = 2.0
    public static let maxFrames = 24
    public static let signatureSize = 16
    public static let frameMaxDimension = 1568
    public static func segments(words: [TranscriptWord], maxGap: Double = maxGap, maxLength: Double = maxLineLength) -> [TranscriptSegment]
    public static func signature(_ image: CGImage, size: Int = signatureSize) -> [UInt8]
    public static func distance(_ a: [UInt8], _ b: [UInt8]) -> Double
    public static func pickKeyFrames(samples: [FrameSample], speechStarts: [Double], threshold: Double = changeThreshold,
                                     minSpacing: Double = minSpacing, maxCount: Int = maxFrames) -> [Double]
    public static func timestamp(_ seconds: Double) -> String
    public static func frameFileName(index: Int, time: Double) -> String
    public static func markdown(_ record: HandoffRecord, frameDirectory: String, videoPath: String) -> String
}
```

All struct fields are `public var` with memberwise public initialisers (`RecordingHandoff.swift:5-47`). Internal: `join(_:_:)` and `linkTarget(_:)` (`:169-176`).

## Behaviour

- Times are seconds from the start of the recording. `TranscriptSegment` is one spoken line; `KeyFrame` is a saved still and its file name inside the handoff's `frames/` folder; `TranscriptWord` is one word as the speech recognizer reports it; `FrameSample` is a tiny grayscale sample used to spot screen changes (`RecordingHandoff.swift:4-32`).
- `HandoffRecord` holds everything needed to write or rewrite `handoff.md` and is stored as `handoff.json`. `transcriptNote` says why there is no transcript; it is nil when there is one or when nothing was said (`RecordingHandoff.swift:34-47`).
- `segments(words:)` sorts words by start, skips blank ones and starts a new line when the pause since the current line's end is longer than `maxGap` (1.2 s) or the line would run past `maxLength` (12 s) (`RecordingHandoff.swift:61-80`).
- `signature(_:)` draws the image into a 16x16 grayscale bitmap and returns its bytes, or an empty array if the context can't be made (`RecordingHandoff.swift:82-93`). `distance(_:_:)` is the mean absolute difference scaled to 0 (same) to 1 (opposite); mismatched or empty signatures count as 1 (`:95-101`).
- `pickKeyFrames` always offers the first and last sample. A sample whose distance from the last counted change is past `threshold` (0.06) is offered with that distance, and becomes the new reference, so slow scrolling still adds up to a change. The sample nearest each spoken line's start is offered at exactly `threshold`, ranking just under real changes. Candidates are ranked by score (ties by time), kept only if at least `minSpacing` (2 s) from every kept frame, capped at `maxCount` (24), and returned in time order. No samples or `maxCount <= 0` returns nothing (`RecordingHandoff.swift:103-128`).
- `timestamp` gives `m:ss`, or `h:mm:ss` from an hour on, rounding down and treating negative or non-finite values as 0 (`RecordingHandoff.swift:130-135`). `frameFileName(index:time:)` gives `NNNN-m-ss.jpg`, numbered from 1 (`:137-140`).
- `markdown` writes a `# Screen recording: <name>` header with app (if any), length, video path and counts, a line telling the reader to go in order, a `> No transcript: <note>` quote when there is a note, then a `## Timeline` of frames (`**m:ss** ![Screen at m:ss](path)`) and quotes (`**m:ss–m:ss** "text"`) sorted by time, a frame before a quote at the same time. With no lines and no note it adds "_Nothing was said in this recording._" (`RecordingHandoff.swift:142-167`).
- `frameDirectory` and `videoPath` may be absolute (the copy kept in the library) or relative (an exported folder). Paths with spaces or brackets are wrapped in `<...>` so the Markdown link still works (`RecordingHandoff.swift:169-176`).
- `frameMaxDimension` (1568) is the long edge of saved frames, a size coding agents accept without resizing (`RecordingHandoff.swift:58-59`).

## Called by

- [[RecordingHandoffBuilder]] `run` and `saveKeyFrames`: `segments`, `signature`, `pickKeyFrames`, `frameFileName`, `frameMaxDimension`, `HandoffRecord` and `markdown` with absolute paths (`Sources/Pinpoint/RecordingHandoffBuilder.swift:54-62`, `:146-160`).
- [[LibraryModel]] `exportHandoff` decodes `HandoffRecord` from `handoff.json` and calls `markdown` with relative paths (`Sources/Pinpoint/LibraryView.swift:95`, `:106`).

## Windows

`TranscriptSegment`, `KeyFrame`, `TranscriptWord`, `FrameSample`, `HandoffRecord`, `TranscriptNotes` and `RecordingHandoff` in `windows/src/Pinpoint.Core/RecordingHandoff.cs:7-177`, ported with the same rules and constants (`:44-57`). `handoff.json` uses the same keys as the macOS app, so either app reads the other's (`:18`). Differences:

- The data types are C# records; `HandoffRecord.ContentEquals` compares content including the lists, since record equality compares list references (`RecordingHandoff.cs:19-32`).
- Windows only: `TranscriptNotes` holds the five "No transcript: ..." reasons: no audio (with a pointer to Record Microphone in the taskbar-corner menu), model not downloaded, model download failed, audio unreadable, and transcription failed on this PC (`RecordingHandoff.cs:35-42`). The macOS builder writes its own notes.
- `Signature` takes a `PixelImage` and uses `Resized(size, size).Luma()` (`RecordingHandoff.cs:82`).
- `Join` turns backslashes into forward slashes, so Windows paths still work as Markdown links; `LinkTarget` wraps paths holding a space or parenthesis in `<...>` (`RecordingHandoff.cs:167-176`).
- Callers: [[RecordingHandoffBuilder]] (Windows) `Run`, `Write` and `Export`; [[RecordingOutline]] and [[AppController]] use `Timestamp` for the elapsed time.
- Tested by `RecordingHandoffTests` in `windows/tests/Pinpoint.Core.Tests/RecordingTests.cs:101-211`, including `RecordRoundTripsWithMacKeys` (`:197`).

## Related

[[RecordingHandoffBuilder]] · [[Handoff]] · [[LibraryStore]] · [[LibraryModel]]

## Tested by

- `RecordingHandoffTests` (`Tests/PinpointCoreTests/CoreTests.swift:515-609`): `testSegmentsSplitOnGapsAndLength` (`:518`), `testDistanceAndSignature` (`:531`), `testPickKeyFramesFirstLastAndChanges` (`:540`), `testPickKeyFramesSpacingCapAndSpeechAnchors` (`:548`), `testTimestampAndFrameName` (`:564`), `testMarkdownInterleavesByTime` (`:571`), `testMarkdownExplainsMissingTranscript` (`:588`), `testRecordRoundTripsAndPaths` (`:598`).

## Sources

- `Sources/PinpointCore/RecordingHandoff.swift` (lines 1-177)
