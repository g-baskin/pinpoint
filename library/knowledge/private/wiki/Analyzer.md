---
type: entity
title: "Analyzer"
entity: Analyzer
kind: enum
entity_type: service
target: PinpointCore
path: "Sources/PinpointCore/Analyzer.swift"
lines: "18-123"
language: swift
status: developing
partial_scan: false
last_commit_hash: "66349de"
created: 2026-11-27
updated: 2026-11-29
depends_on:
  - "[[Analysis]]"
  - "[[SensitiveDetector]]"
  - "[[SensitiveRegion]]"
  - "[[Annotation]]"
  - "[[AnnotationKind]]"
used_by:
  - "[[EditorModel]]"
  - "[[AppDelegate]]"
  - "[[AgentToolbox]]"
tested_by:
  - "Tests/PinpointCoreTests/CoreTests.swift:83 AnalyzerTests"
tags:
  - entity
  - pinpointcore
  - analysis
related:
  - "[[Analysis]]"
  - "[[SensitiveDetector]]"
  - "[[AgentToolbox]]"
---

# Analyzer

## Purpose

On-device **analysis** with Apple Vision: text recognition, sensitive-text boxes and faces. No network (`Sources/PinpointCore/Analyzer.swift:18`). Also turns detections into **auto-redact** markup items.

## API

```swift
public enum Analyzer {
    public static func analyze(_ image: CGImage, faces: Bool = true, customTerms: [String] = []) throws -> Analysis
    public static func analyzeForPublication(_ image: CGImage, customTerms: [String]) throws -> Analysis
    public static func find(_ query: String, in lines: [OCRLine]) -> [OCRLine]
    public static func redactions(for regions: [SensitiveRegion], style: AnnotationKind = .blur,
                                  kinds: Set<SensitiveKind>? = nil, imageSize: CGSize) -> [Annotation]
    public static func suggestedName(from lines: [OCRLine], app: String?) -> String
}
```

## Behaviour

- Images taller than `max(1200, width * 3 / 2) + 200` px are read in strips of `max(1200, width * 3 / 2)` px with 200 px of overlap. Regular `analyze` still deduplicates by keeping detections centred outside the overlap or in each strip's assigned half of it (`Analyzer.swift:20-22`, `:28-50`).
- `analyzeForPublication` always requests face detection and keeps every OCR line and sensitive region from both strips in an overlap, including duplicates. One strip may detect a hit that the other missed (`Analyzer.swift:24-26`, `:40-45`).
- `analyzeWhole` runs `VNRecognizeTextRequest` (accurate, no language correction) and, when requested, `VNDetectFaceRectanglesRequest`. It sorts lines top-to-bottom then left-to-right and converts Vision's normalised boxes to top-left pixel rects (`Analyzer.swift:52-74`). Each line goes through `SensitiveDetector.findMatches`, with a per-match bounding box when Vision provides one (`:75-78`). Face boxes are padded (`:80-83`).
- `find` is a case-insensitive substring match, falling back to word overlap (`Analyzer.swift:89-100`).
- `redactions` pads each region by `max(3, height * 0.15)`, clips to the image and returns blur or redact markup items (`Analyzer.swift:103-112`).
- `suggestedName` is the offline name: the first line with at least 4 letters, at most 80 chars and no sensitive match, else "<app> capture" or "Capture" (`Analyzer.swift:115-122`).

## Called by

- [[EditorModel]] `startAnalysis()` and `runAgent(_:)` call `analyze` with the user's redact terms; `autoRedact(style:)` calls `redactions` (`Sources/Pinpoint/EditorModel.swift:275`, `:291`, `:341`).
- [[AppDelegate]] calls `analyzeForPublication` when preparing a protected still. `postProcess` uses regular analysis with faces off and `suggestedName` (`Sources/Pinpoint/AppDelegate.swift:334-340`, `:435-437`).
- [[AgentToolbox]] uses `find` for `mark_text` and `redactions` for `redact_sensitive` (`Sources/PinpointCore/Agent.swift:145`, `:198`).

## Windows

`Analyzer` takes an `IVisionEngine`; the app supplies [[WindowsVision]] (`windows/src/Pinpoint.Core/Analyzer.cs:24-155`; `windows/src/Pinpoint.App/AppController.cs:20`; `windows/src/Pinpoint.App/AppController.Publishing.cs:16-17`). `Analyze` still deduplicates across strip overlaps. `AnalyzeForPublication` keeps all overlap hits, requires face detection, and throws if it is unavailable. Protected still preparation catches that failure and routes the capture to review without copying the original (`Analyzer.cs:27-60`; `windows/src/Pinpoint.Core/StillCapturePublication.cs:16-25`, `:47`, `:57-64`).

## Related

[[Analysis]] · [[SensitiveDetector]] · [[SensitiveRegion]] · [[AgentToolbox]] · [[EditorModel]] · [[AppDelegate]]

## Tested by

- `AnalyzerTests.testOCRFindsTextAndEmailBox` (`Tests/PinpointCoreTests/CoreTests.swift:84`).
- `AnalyzerTests.testTallImageIsReadInStripsWithoutDuplicates` (`Tests/PinpointCoreTests/CoreTests.swift:95`).

## Sources

- `Sources/PinpointCore/Analyzer.swift` (lines 18-123)
