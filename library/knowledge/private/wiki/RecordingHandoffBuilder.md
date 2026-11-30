---
type: entity
title: "RecordingHandoffBuilder"
entity: RecordingHandoffBuilder
kind: class
entity_type: service
target: Pinpoint
path: "Sources/Pinpoint/RecordingHandoffBuilder.swift"
lines: "1-203"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-30
updated: 2026-11-30
depends_on:
  - "[[RecordingHandoff]]"
  - "[[LibraryStore]]"
  - "[[ImageFiles]]"
  - "[[PinpointLog]]"
used_by:
  - "[[AppDelegate]]"
  - "[[LibraryModel]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - handoff
  - recording
related:
  - "[[RecordingHandoff]]"
  - "[[ScreenRecorder]]"
  - "[[LibraryModel]]"
---

# RecordingHandoffBuilder (and WordCollector)

## Purpose

Builds a **screen recording**'s **handoff** for coding agents entirely on this Mac: an on-device transcript, key frames saved as JPEGs, and `handoff.md` interleaving both by time (`Sources/Pinpoint/RecordingHandoffBuilder.swift:6-7`). Needs macOS 15. The pure parts (lines, frame picking, Markdown) live in [[RecordingHandoff]]. The app target has no tests (project AGENTS.md).

## API (internal)

```swift
@available(macOS 15, *)
@MainActor
final class RecordingHandoffBuilder {
    static let shared: RecordingHandoffBuilder
    func isBuilding(_ id: UUID) -> Bool
    @discardableResult
    func build(_ id: UUID, store: LibraryStore) -> Task<URL, Error>   // value: handoff.md
    func markdownURL(_ id: UUID, store: LibraryStore) async throws -> URL
}
```

Private: `running: [UUID: Task<URL, Error>]` (`RecordingHandoffBuilder.swift:12`); the static `run`, `transcribe`, `speechAllowed`, `mixAudio` and `saveKeyFrames` (`:41-165`); and `WordCollector`, an `SFSpeechRecognitionTaskDelegate` that gathers the words of every final result until recognition ends (`:168-203`).

## Behaviour

- `build` runs one build per capture at a time: a second call for the same capture joins the running task. The build is a detached task at utility priority. When it ends, a failure is logged to `PinpointLog.storage`, the entry is cleared and `pinpointLibraryChanged` is posted (`RecordingHandoffBuilder.swift:16-30`).
- `markdownURL` returns `handoff.md` at once when it exists and no build is running; otherwise it starts or joins a build and waits for it (`RecordingHandoffBuilder.swift:32-37`).
- `run` throws a `LibraryError` when the meta or video is missing ("The recording's video is missing.") or the video has no length (`RecordingHandoffBuilder.swift:43-46`).
- It works in a staging folder `<capture>/handoff.tmp-<uuid>` with a `frames/` subfolder: transcribe, make lines with `RecordingHandoff.segments`, save key frames, then write `transcript.json` (the lines) and `handoff.json` (the `HandoffRecord`) as sorted, pretty-printed JSON, and `handoff.md` with absolute paths to the final `frames/` folder and the video. It then replaces any old `<capture>/handoff/` by renaming the staging folder. On any error the staging folder is deleted and the error rethrown, so no half-written handoff is left (`RecordingHandoffBuilder.swift:48-71`).
- Transcript: with no audio track, speech recognition not allowed (asked once when undetermined), or no on-device recognizer for the current locale (falling back to en-US), it returns no words and a note saying why; that note is shown in `handoff.md` (`RecordingHandoffBuilder.swift:77-86`, `:105-112`). Otherwise it mixes every audio track (system audio and microphone may be separate) into a temp `pinpoint-handoff-<uuid>.m4a`, deleted afterwards (`:87-92`, `:114-126`). A failed mix gives the note "the recording's audio couldn't be read."
- Recognition uses `SFSpeechURLRecognitionRequest` with on-device recognition required, punctuation on and no partial results. A recognition error with no words is logged, and the handoff then has no lines and no note (`RecordingHandoffBuilder.swift:93-102`).
- Frames: it samples about once a second (step `max(1, duration / 600)`, so at most about 600 samples, plus one near the end) at 64 px, turns each into a `RecordingHandoff.signature`, and calls `pickKeyFrames` with the line start times. Each picked time is grabbed again with 0.1 s tolerance at a long edge of at most 1568 px and written with [[ImageFiles]] as a JPEG at quality 0.8, named by `frameFileName`. Frames that fail to decode are skipped (`RecordingHandoffBuilder.swift:130-165`).

> [!note] Stored data
> The handoff lives inside the capture folder (`<capture>/handoff/`, see [[LibraryStore]] `handoffFolder`), so it moves to the Trash with the capture. Nothing leaves the Mac.

## Called by

- [[AppDelegate]] `recordingImported` starts a build for each new recording (`Sources/Pinpoint/AppDelegate.swift:349`).
- [[LibraryModel]] `copyForAgent` uses `isBuilding` and `markdownURL`; `exportHandoff` uses `markdownURL` (`Sources/Pinpoint/LibraryView.swift:62-67`, `:88-91`).

## Windows

No Windows counterpart; the Windows preview has no screen recording.

## Related

[[RecordingHandoff]] · [[ScreenRecorder]] · [[LibraryStore]] · [[LibraryModel]] · [[AppDelegate]] · [[ImageFiles]] · [[SpeechDictation]]

## Sources

- `Sources/Pinpoint/RecordingHandoffBuilder.swift` (lines 1-203)
