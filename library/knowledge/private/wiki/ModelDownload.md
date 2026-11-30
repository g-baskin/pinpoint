---
type: entity
title: "ModelDownload"
entity: ModelDownload
kind: class
entity_type: service
target: Pinpoint.Core
path: "windows/src/Pinpoint.Core/TranscriptModel.cs"
lines: "9-94"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "35c0a7a"
created: 2026-11-30
updated: 2026-11-30
depends_on: []
used_by:
  - "[[WhisperModel]]"
tested_by:
  - "windows/tests/Pinpoint.Core.Tests/RecordingTests.cs:438 TranscriptModelTests"
tags:
  - entity
  - windows
  - recording
  - transcript
  - download
related:
  - "[[WhisperModel]]"
  - "[[RecordingHandoffBuilder]]"
---

# ModelDownload (and TranscriptModelInfo, ModelDownloadException)

## Purpose

Windows only. Describes and fetches the on-device speech model that writes the transcript in a recording's handoff: Whisper "base", multilingual. The model is only downloaded after the user agrees (that prompt lives in [[WhisperModel]]), from a pinned revision, and is only kept if its size and SHA-256 match (`windows/src/Pinpoint.Core/TranscriptModel.cs:5-8`). It lives in `Pinpoint.Core` with no UI, so it is unit tested. On macOS the transcript uses the system's on-device speech recognition and needs no download (see [[RecordingHandoffBuilder]]).

## API

```csharp
public sealed record TranscriptModelInfo(string FileName, Uri Url, long Size, string Sha256)
{
    public static readonly TranscriptModelInfo Base;   // ggml-base.bin, pinned revision
    public string SizeLabel { get; }                   // "148 MB"
}

public sealed class ModelDownloadException(string message, Exception? inner = null) : Exception;

public static class ModelDownload
{
    public static HttpClient Client { get; }
    public static bool IsInstalled(string path, TranscriptModelInfo model);
    public static bool Verify(string path, TranscriptModelInfo model);
    public static Task DownloadAsync(HttpClient http, TranscriptModelInfo model, string path,
                                     IProgress<double>? progress, CancellationToken ct);
}
```

## Behaviour

### TranscriptModelInfo

- `Base` is `ggml-base.bin` from a URL pinned to one commit of the model repository on huggingface.co (`resolve/5359861c…/ggml-base.bin`), 147,951,465 bytes, with a fixed SHA-256 (`TranscriptModel.cs:11-15`).
- `SizeLabel` rounds the size to whole megabytes (10^6 bytes), giving "148 MB" for `Base`; the prompts and Settings use it (`TranscriptModel.cs:17`).

### ModelDownload

- `Client` is a shared `HttpClient` that follows up to 5 redirects (the host redirects to its download server) with no timeout, since the file is large. .NET never follows a redirect from HTTPS to HTTP (`TranscriptModel.cs:24-28`).
- `IsInstalled` is a cheap check: true when a file exists at the path with exactly the expected size, false on any IO or access error. It doesn't hash, because the hash was checked when the file was saved (`TranscriptModel.cs:30-35`).
- `Verify` is the full check: it opens the file, rejects a wrong size, and compares the lowercase hex SHA-256 with the expected one; IO or access errors give false. It is meant to run before native code first loads the model, because a file of the same size could have been swapped (`TranscriptModel.cs:37-47`).
- `DownloadAsync` (`TranscriptModel.cs:49-93`):
  - Refuses a non-HTTPS model URL before any request ("The model address must use HTTPS."), then creates the destination folder (`:55-56`).
  - Streams the response into `<path>.part` in 64 KB chunks, hashing as it goes and reporting progress from 0 to 1 (`:57-79`).
  - Fails with a `ModelDownloadException` when the server answers with a non-success status ("The download server answered `<code>`."), when the final address after redirects isn't HTTPS, when more bytes arrive than expected, when fewer arrive ("The download stopped before it finished."), or when the hash differs ("The downloaded model didn't match its checksum, so it was deleted.") (`:61-63`, `:74`, `:80-82`).
  - On success it renames the part file over `path` (`:83`). HTTP and IO errors become "The download failed: `<message>`" (`:85-88`). Whatever happens, a leftover part file is deleted, so a bad download never leaves anything at `path` (`:89-92`).
  - Cancellation through `ct` passes through as `OperationCanceledException`.

## Called by

- [[WhisperModel]] uses `TranscriptModelInfo.Base` as its model, `IsInstalled` for its state, `Verify` in `VerifyOnce`, and `DownloadAsync` with `Client` behind its progress window (`windows/src/Pinpoint.App/WhisperModel.cs:13-15`, `:25`, `:80`).

## Related

[[WhisperModel]] · [[RecordingHandoffBuilder]] · [[RecordingHandoff]] · [[SettingsView]]

## Tested by

- `TranscriptModelTests` (`windows/tests/Pinpoint.Core.Tests/RecordingTests.cs:438-513`) with a fake HTTP handler: `PinnedModelIsHttpsWithKnownChecksum` (`:454`), `DownloadsVerifiesAndRenames` (`:464`), `RejectsWrongChecksumSizeStatusOrScheme` (`:477`, including that an HTTP URL makes no request) and `VerifyChecksTheHashNotJustTheSize` (`:500`).

## Sources

- `windows/src/Pinpoint.Core/TranscriptModel.cs` (lines 1-94)
