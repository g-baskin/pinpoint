---
type: entity
title: "WhisperModel"
entity: WhisperModel
kind: class
entity_type: service
target: Pinpoint.App
path: "windows/src/Pinpoint.App/WhisperModel.cs"
lines: "9-107"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "35c0a7a"
created: 2026-11-30
updated: 2026-11-30
depends_on:
  - "[[ModelDownload]]"
  - "[[AppSettings]]"
  - "[[KeyValueStore]]"
  - "[[AppController]]"
  - "[[PinpointLog]]"
used_by:
  - "[[RecordingHandoffBuilder]]"
  - "[[SettingsView]]"
tested_by: []
tags:
  - entity
  - windows
  - recording
  - transcript
related:
  - "[[ModelDownload]]"
  - "[[RecordingHandoffBuilder]]"
  - "[[SettingsView]]"
---

# WhisperModel

## Purpose

Windows only. The transcript model on this PC: it asks before downloading it, downloads with progress and a checksum, checks it before first use, and removes it (`windows/src/Pinpoint.App/WhisperModel.cs:8-9`). It is the UI side of [[ModelDownload]], which does the download and checks.

## API (internal)

```csharp
internal static class WhisperModel
{
    public enum Availability { Installed, Declined, Failed }
    public static TranscriptModelInfo Info { get; }    // TranscriptModelInfo.Base
    public static string ModelPath { get; }            // <data dir>\Models\ggml-base.bin
    public static bool IsInstalled { get; }
    public static bool IsDownloading { get; }
    public static event Action? Changed;
    public static bool VerifyOnce();
    public static Task<Availability> EnsureAsync(Window? owner, bool userAsked);
    public static void Remove();
}
```

## Behaviour

- `Info` is `TranscriptModelInfo.Base`; `ModelPath` is `Models\<file name>` under `AppPaths.DataDir`; `IsInstalled` is the size check `ModelDownload.IsInstalled`; `IsDownloading` is true while a download task runs (`WhisperModel.cs:13-16`).
- `VerifyOnce` runs the full SHA-256 check `ModelDownload.Verify` the first time it is called in a run and remembers a pass, so the hash is checked once before native code first loads the model. A failed check isn't remembered, so the next call checks again (`WhisperModel.cs:21-27`).
- `EnsureAsync` returns `Installed` when the model is already there, and joins a download already running. When called after a recording (`userAsked` false) and the user said no before (`AppSettings.DeclinedTranscriptModel`), it returns `Declined` without showing anything (`WhisperModel.cs:29-37`).
- Otherwise it asks "Add transcripts to recordings?", explaining that speech is transcribed on this PC with a one-time `<size>` download from Hugging Face (huggingface.co), that recordings and voice never leave the PC, and that it can be done later in Settings → Recording. No is the default button. No stores the decline and returns `Declined`; Yes clears it and starts the download (`WhisperModel.cs:38-51`).
- When the download ends, either way, it clears the running task and fires `Changed` (`WhisperModel.cs:52-57`). UI thread only.
- `Download` shows a small window with "Downloading the transcript model (`<size>`)…", a progress bar named "Download progress" for screen readers, and Cancel. Cancel or closing the window cancels the download (`WhisperModel.cs:60-77`). Success logs and returns `Installed`; cancelling returns `Failed` silently; a download, access or IO error logs, shows "Couldn't download the transcript model" with the message and returns `Failed`. The window always closes (`WhisperModel.cs:78-94`).
- `Remove` forgets the passed check, deletes the model file (an error shows "Couldn't remove the transcript model") and fires `Changed` (`WhisperModel.cs:97-106`).

## Called by

- [[RecordingHandoffBuilder]] (Windows) calls `EnsureAsync(null, userAsked: false)` after reading speech audio: `Installed` transcribes, `Failed` adds the "model couldn't be downloaded" note and `Declined` the declined note. Before loading the model it calls `VerifyOnce` and fails the transcript when the file doesn't match its checksum, then loads `ModelPath` (`windows/src/Pinpoint.App/RecordingHandoffBuilder.cs:57-68`, `:96-97`).
- [[SettingsView]] (Windows, `SettingsWindow`) rebuilds its transcript row on `Changed`, shows the state from `IsDownloading`, `IsInstalled` and `Info.SizeLabel`, and offers Remove model (which also sets the decline) or Download model (`EnsureAsync(this, userAsked: true)`, disabled while downloading) (`windows/src/Pinpoint.App/SettingsWindow.cs:44-49`, `:318-345`).

## Related

[[ModelDownload]] · [[RecordingHandoffBuilder]] · [[RecordingHandoff]] · [[SettingsView]] · [[AppSettings]]

## Sources

- `windows/src/Pinpoint.App/WhisperModel.cs` (lines 1-107)
