---
type: entity
title: "WicCodec"
entity: WicCodec
kind: class
entity_type: service
target: Pinpoint.App
path: "windows/src/Pinpoint.App/Imaging.cs"
lines: "16-106"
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
tested_by: []
tags:
  - entity
  - windows
  - images
related:
  - "[[ImageFiles]]"
  - "[[WindowsVision]]"
---

# WicCodec

## Purpose

Windows only. The Windows Imaging Component codec the app plugs into the core's `IImageCodec`, so it reads PNG, JPEG, BMP, GIF, TIFF, HEIC (with the extension) and more (`windows/src/Pinpoint.App/Imaging.cs:66-67`). Also covers `WpfTextMeasurer` (WPF text layout for `ITextMeasurer`) and `Bitmaps` (pixel and clipboard helpers) in the same file.

## API (internal)

```csharp
internal sealed class WicCodec : IImageCodec
{
    public byte[] EncodePng(PixelImage image);
    public PixelImage? Decode(byte[] data);   // null when unreadable
}

internal sealed class WpfTextMeasurer : ITextMeasurer { }
internal static class Bitmaps
{
    public static BitmapSource ToBitmapSource(PixelImage img);
    public static PixelImage FromBitmapSource(BitmapSource src);
    public static void CopyToClipboard(PixelImage img);
    public static void CopyText(string text);
}
```

## Behaviour

- `Decode` takes the first frame, ignores colour profiles and returns null on any decode error (`Imaging.cs:78-91`).
- `WpfTextMeasurer` measures with Segoe UI so the agent places labels where the editor draws them (`Imaging.cs:94-105`).
- `CopyToClipboard` puts both a bitmap and a PNG on the clipboard (the PNG keeps transparency) and retries up to four times when the clipboard is busy (`Imaging.cs:43-54`).

## Called by

- `Program.Main` sets `ImageFiles.Codec = new WicCodec()` and `TextMetrics.Current = new WpfTextMeasurer()` at startup (`windows/src/Pinpoint.App/Program.cs:24-25`). Without it the core falls back to its own PNG-only codec (`windows/src/Pinpoint.Core/Images.cs:330`).

## Related

[[ImageFiles]] · [[WindowsVision]] · [[AppController]]

## Sources

- `windows/src/Pinpoint.App/Imaging.cs` (lines 16-106)
