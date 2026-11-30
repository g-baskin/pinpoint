---
type: entity
title: "VideoFile"
entity: VideoFile
kind: class
entity_type: service
target: Pinpoint.App
path: "windows/src/Pinpoint.App/VideoFile.cs"
lines: "9-281"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "35c0a7a"
created: 2026-11-30
updated: 2026-11-30
depends_on:
  - "[[AudioMixer]]"
  - "[[PinpointLog]]"
used_by:
  - "[[RecordingController]]"
  - "[[RecordingHandoffBuilder]]"
  - "[[ScreenRecorder]]"
tested_by: []
tags:
  - entity
  - windows
  - recording
  - video
related:
  - "[[RecordingController]]"
  - "[[RecordingHandoffBuilder]]"
  - "[[AudioMixer]]"
---

# VideoFile (and Bgrx)

## Purpose

Windows only. Reads a recording with the Media Foundation source reader: its length, frames as images, and its audio for speech recognition (`windows/src/Pinpoint.App/VideoFile.cs:8-9`). It decides whether a finished recording is worth keeping and gives its poster frame, and it feeds the key frames and transcript audio of a recording's handoff. `Bgrx` in the same file turns 32-bit BGRX rows into a `PixelImage`; the Windows recorder uses it too. On macOS AVFoundation does this work inside [[ScreenRecorder]] and [[RecordingHandoffBuilder]].

## API (internal)

```csharp
internal sealed class VideoFile : IDisposable
{
    public double Duration { get; }          // seconds
    public int Width { get; }                // visible picture, after the display aperture
    public int Height { get; }
    public static VideoFile Open(string path);
    public static (bool Playable, PixelImage? Poster) Probe(string path);
    public PixelImage? FrameAt(double seconds, int maxEdge = 0);
    public List<(double Time, PixelImage Image)> Sample(IReadOnlyList<double> times, int maxEdge);
    public static float[]? ReadSpeechAudio(string path);   // 16 kHz mono, null without audio
    public void Dispose();
}

internal static class Bgrx
{
    public static PixelImage ToPixelImage(IntPtr scan0, int pitch, int width, int height, int maxEdge);
}
```

## Behaviour

### Opening and the frame layout

- `Open` starts Media Foundation, creates a source reader with video processing turned on, reads the duration, selects only the first video stream and asks for RGB32 (BGRX) frames. On any error it disposes the reader, shuts Media Foundation down and rethrows (`VideoFile.cs:59-88`). The duration comes from the presentation descriptor in 100 ns units, or 0 when missing (`:90-94`).
- `ReadLayout` reads the decoded frame size, row stride and visible area from the reader's current media type. A zero size throws "The recording has no video frames."; a missing or zero stride falls back to `width × 4`. A negative stride means rows are stored bottom-up (`VideoFile.cs:25-36`).
- The decoder may change the output type mid-stream. Every `ReadSample` result passes its flags to `Refresh`, which reads the layout again when `CurrentMediaTypeChanged` is set, so later frames use the new size and stride (`VideoFile.cs:38-41`, `:124`, `:150`).
- H.264 codes whole 16-pixel blocks, so a 1240-row video decodes as 1248 rows. `VisibleArea` reads the minimum display aperture (offset and size) and crops to it. A blob shorter than 16 bytes, an aperture outside the frame, or a read error falls back to the full frame (`VideoFile.cs:43-57`). `Width` and `Height` are the visible size.

### Probe

- `Probe` says whether a file is worth keeping as a library recording: false for a missing or empty file or one with no length; otherwise true with the first frame as the poster, or the frame at 0.5 s if the first can't be read. COM, Media Foundation, invalid-operation and IO errors are logged as "couldn't read recording" and give false (`VideoFile.cs:96-111`).

### Frames

- `FrameAt` seeks to a time. Seeking lands on the key frame before it, so it decodes forward until a frame is within 40 ms of the target, at most 600 samples, then returns the last frame it saw if it ran out (`VideoFile.cs:113-137`).
- `Sample` reads one image per requested time (sorted) in a single pass from the start, giving each time the first frame at or just before it (within 0.5 s). Times past the last decoded frame get the last frame. It stops at the end, on an error flag or after 1000 empty reads (`VideoFile.cs:139-165`).
- `ToImage` locks the sample's buffer, as a 2D buffer when possible (which gives its own pitch) or as a plain buffer using the stored stride and the reported buffer length, starting from the last row when the stride is negative (`VideoFile.cs:167-182`).
- Before copying it checks the buffer is big enough: the pitch must cover the crop's right edge, the buffer must hold `pitch × frame height` bytes, and the crop must fit in the frame. Otherwise it throws "The video frame is smaller than its format says.", so a file that misreports its frames never makes it read past the buffer. It then converts the visible area with `Bgrx` and unlocks the buffer whatever happens (`VideoFile.cs:183-193`).

### Speech audio

- `ReadSpeechAudio` opens the file again, selects only the first audio stream and asks for float samples. With no audio stream (selection fails, or Media Foundation's "invalid stream number" error `0xC00D36B3`) or zero channels or rate it returns null. Otherwise it mixes each chunk to mono with `AudioMath.ToMono` and resamples it to 16 kHz with a `LinearResampler`, until the end, an error flag or 1000 empty reads (`VideoFile.cs:196-248`).
- `Dispose` releases the reader and shuts Media Foundation down once (`VideoFile.cs:250-256`).

### Bgrx

- `ToPixelImage` copies 32-bit BGRX rows into an opaque RGBA `PixelImage`, swapping blue and red and setting alpha to 255. With `maxEdge` above 0 and a larger long side it point-samples down to fit; 0 means full size (`VideoFile.cs:259-280`).

## Called by

- [[RecordingController]] calls `Probe` when a recording finishes and in `SaveForSessionEnd` (`windows/src/Pinpoint.App/RecordingController.cs:132`, `:205`).
- [[RecordingHandoffBuilder]] (Windows) calls `ReadSpeechAudio` for the transcript, and `Open`, `Sample` (64-pixel signatures) and `FrameAt` for key frames (`windows/src/Pinpoint.App/RecordingHandoffBuilder.cs:79`, `:126`, `:136`, `:139`).
- [[ScreenRecorder]] (Windows) uses `Bgrx.ToPixelImage` to read a captured frame from a mapped GPU texture (`windows/src/Pinpoint.App/ScreenRecorder.cs:801`).

## Related

[[RecordingController]] · [[RecordingHandoffBuilder]] · [[ScreenRecorder]] · [[AudioMixer]] · [[LibraryStore]]

## Sources

- `windows/src/Pinpoint.App/VideoFile.cs` (lines 1-281)
