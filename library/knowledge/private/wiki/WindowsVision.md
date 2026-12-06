---
type: entity
title: "WindowsVision"
entity: WindowsVision
kind: class
entity_type: service
target: Pinpoint.App
path: "windows/src/Pinpoint.App/Imaging.cs"
lines: "118-162"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "95c1534"
created: 2026-11-29
updated: 2026-11-29
depends_on:
  - "[[ImageFiles]]"
used_by:
  - "[[AppController]]"
  - "[[EditorModel]]"
tested_by: []
tags:
  - entity
  - windows
  - vision
related:
  - "[[Analyzer]]"
  - "[[WicCodec]]"
---

# WindowsVision

## Purpose

Windows only. On-device text recognition (`Windows.Media.Ocr`) and face detection (`FaceDetector`) behind the core's `IVisionEngine` interface used by [[Analyzer]] (`windows/src/Pinpoint.App/Imaging.cs:118-125`; `windows/src/Pinpoint.Core/Analyzer.cs:16-22`).

## API (internal)

```csharp
public interface IVisionEngine   // OCR and face scan methods only
{
    IReadOnlyList<RecognizedLine> RecognizeText(PixelImage image);
    IReadOnlyList<RectD> DetectFaces(PixelImage image);
}

internal sealed class WindowsVision : IVisionEngine
{
    public bool OcrAvailable { get; }
    public bool FaceDetectionAvailable { get; }
}
```

## Behaviour

- The OCR engine is created once, from the user's profile languages, falling back to `en-US`; `OcrAvailable` is false when neither exists and `RecognizeText` then returns nothing (`Imaging.cs:121-124`, `:130-133`).
- Images longer than `OcrEngine.MaxImageDimension` are read from a downscaled copy and boxes are mapped back to image pixels (`Imaging.cs:134-139`).
- Each line's box is the union of its word boxes; lines with no words are skipped (`Imaging.cs:140-148`).
- Faces are found on a copy downscaled to 2048 px, in Gray8 when supported, else Nv12 (`Imaging.cs:151-161`). `FaceDetectionAvailable` reports `FaceDetector.IsSupported`; regular face scanning still returns an empty list when unsupported (`Imaging.cs:125`, `:151-153`).
- Protected still preparation calls `Analyzer.AnalyzeForPublication`, which throws if face scanning is unavailable. The capture goes to review without automatic clipboard copy; regular OCR and editor analysis do not require face detection support (`windows/src/Pinpoint.Core/Analyzer.cs:27-34`; `windows/src/Pinpoint.Core/StillCapturePublication.cs:16-25`, `:47`, `:57-64`).
- Calls block on the async Windows APIs, so call it from a background thread (`Imaging.cs:118`).

## Called by

- [[AppController]] owns one instance and uses it for protected still preparation and background OCR (`windows/src/Pinpoint.App/AppController.cs:20`; `windows/src/Pinpoint.App/AppController.Publishing.cs:14-17`, `:57-59`).
- [[EditorModel]] (Windows) for on-device analysis and auto-redact (`windows/src/Pinpoint.App/EditorModel.cs:407-414`).

## Related

[[Analyzer]] · [[Analysis]] · [[WicCodec]] · [[AppController]]

## Sources

- `windows/src/Pinpoint.App/Imaging.cs` (lines 118-162)
- `windows/src/Pinpoint.Core/Analyzer.cs` (lines 11-22)
