---
type: entity
title: "WindowsVision"
entity: WindowsVision
kind: class
entity_type: service
target: Pinpoint.App
path: "windows/src/Pinpoint.App/Imaging.cs"
lines: "108-151"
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

Windows only. On-device text recognition (`Windows.Media.Ocr`) and face detection (`FaceDetector`) behind the core's `IVisionEngine` interface, so [[Analyzer]] runs unchanged on Windows (`windows/src/Pinpoint.App/Imaging.cs:108-109`; `windows/src/Pinpoint.Core/Analyzer.cs:16-21`).

## API (internal)

```csharp
public interface IVisionEngine   // Pinpoint.Core
{
    IReadOnlyList<RecognizedLine> RecognizeText(PixelImage image);
    IReadOnlyList<RectD> DetectFaces(PixelImage image);
}

internal sealed class WindowsVision : IVisionEngine
{
    public bool OcrAvailable { get; }
}
```

## Behaviour

- The OCR engine is created once, from the user's profile languages, falling back to `en-US`; `OcrAvailable` is false when neither exists and `RecognizeText` then returns nothing (`Imaging.cs:111-114`, `:121-122`).
- Images longer than `OcrEngine.MaxImageDimension` are read from a downscaled copy and boxes are mapped back to image pixels (`Imaging.cs:123-128`).
- Each line's box is the union of its word boxes; lines with no words are skipped (`Imaging.cs:130-136`).
- Faces are found on a copy downscaled to 2048 px, in Gray8 when supported, else Nv12; returns nothing when face detection isn't supported (`Imaging.cs:140-150`).
- Calls block on the async Windows APIs, so call it from a background thread (`Imaging.cs:108`).

## Called by

- [[AppController]] owns one instance and uses it for background OCR after each capture (`windows/src/Pinpoint.App/AppController.cs:20`, `:253`).
- [[EditorModel]] (Windows) for on-device analysis and auto-redact (`windows/src/Pinpoint.App/EditorModel.cs:407-414`).

## Related

[[Analyzer]] · [[Analysis]] · [[WicCodec]] · [[AppController]]

## Sources

- `windows/src/Pinpoint.App/Imaging.cs` (lines 108-151)
- `windows/src/Pinpoint.Core/Analyzer.cs` (lines 11-21)
