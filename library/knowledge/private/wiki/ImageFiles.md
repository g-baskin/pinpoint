---
type: entity
title: "ImageFiles"
entity: ImageFiles
kind: enum
entity_type: module
target: PinpointCore
path: "Sources/PinpointCore/ImageIO.swift"
lines: "7-49"
language: swift
status: developing
partial_scan: false
last_commit_hash: "66349de"
created: 2026-11-27
updated: 2026-11-29
depends_on: []
used_by:
  - "[[LibraryStore]]"
  - "[[EditAgent]]"
  - "[[Assistants]]"
  - "[[GuideBuilder]]"
  - "[[EditorModel]]"
  - "[[AppDelegate]]"
  - "[[LibraryModel]]"
  - "[[MainView]]"
tested_by: []
tags:
  - entity
  - pinpointcore
  - images
related:
  - "[[LibraryStore]]"
  - "[[EditAgent]]"
---

# ImageFiles

## Purpose

Image loading, encoding, writing and downscaling with ImageIO and CoreGraphics, including the PNG prepared for vision models.

## API

```swift
public enum ImageFiles {
    public static func load(_ url: URL) -> CGImage?
    public static func encode(_ image: CGImage, type: UTType = .png, quality: Double = 0.9) -> Data?
    public static func write(_ image: CGImage, to url: URL, type: UTType = .png, quality: Double = 0.9) throws
    public static func downscaled(_ image: CGImage, maxDimension: Int) -> (CGImage, CGFloat)
    public static func forModel(_ image: CGImage, maxDimension: Int = 1568) -> (data: Data, scale: CGFloat, size: CGSize)
}

public enum Clipboard {
    @discardableResult
    public static func writeImage(_ image: CGImage, fileURL: URL? = nil, to pasteboard: NSPasteboard = .general) -> Bool
}
```

## Behaviour

- `write` throws an `NSError` in domain "Pinpoint" when encoding fails and writes atomically (`Sources/PinpointCore/ImageIO.swift:38-43`).
- `downscaled` returns the image and scale (at most 1) so the long edge is at most `maxDimension` (`ImageIO.swift:46-58`).
- `forModel` returns PNG bytes, the scale from original to sent pixels, and the sent size (`ImageIO.swift:61-65`); [[EditAgent]] uses the scale for [[AgentToolbox]] coordinates.
- `Clipboard.writeImage` clears the pasteboard and writes one item with PNG and TIFF, plus a `public.file-url` when `fileURL` is given. Image apps paste the pixels, while terminals and Finder, which can't take image data, get the file (a terminal pastes its path). It returns false when PNG encoding or the write fails (`ImageIO.swift:7-22`).

## Called by

- [[LibraryStore]] for originals, renders and thumbnails (`Sources/PinpointCore/Library.swift:60`, `:72`, `:84-85`, `:99-103`).
- [[EditAgent]], [[Assistants]], [[GuideBuilder]] (`Agent.swift:213`, `Assistants.swift:11`, `:80`).
- [[EditorModel]] copy (through `Clipboard.writeImage`, without a file) and export; [[AppDelegate]] copy after capture and Open Image; [[LibraryModel]] copy (through `Clipboard.writeImage`, with the capture's best image file); `ShareButton` in [[MainView]].

## Windows

`ImageFiles` in `windows/src/Pinpoint.Core/Images.cs:328-349`, with `PixelImage` (RGBA buffer, `:8-149`), `IImageCodec` (`:150-155`), a dependency-free `PngCodec` (`:157-309`) and `AtomicFile` (`:351-371`). The app swaps in [[WicCodec]] to read every format.

## Related

[[LibraryStore]] · [[EditAgent]] · [[Assistants]] · [[Renderer]]

## Sources

- `Sources/PinpointCore/ImageIO.swift` (lines 7-49)
