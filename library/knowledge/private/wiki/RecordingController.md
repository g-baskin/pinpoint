---
type: entity
title: "RecordingController"
entity: RecordingController
kind: class
entity_type: class
target: Pinpoint.App
path: "windows/src/Pinpoint.App/RecordingController.cs"
lines: "9-261"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "35c0a7a"
created: 2026-11-30
updated: 2026-11-30
depends_on:
  - "[[ScreenRecorder]]"
  - "[[RecordingOutline]]"
  - "[[Countdown]]"
  - "[[VideoFile]]"
  - "[[LibraryStore]]"
  - "[[RecordingGeometry]]"
  - "[[AppSettings]]"
  - "[[PinpointLog]]"
used_by:
  - "[[AppController]]"
tested_by: []
tags:
  - entity
  - windows
  - capture
  - recording
related:
  - "[[ScreenRecorder]]"
  - "[[AppController]]"
  - "[[RecordingOutline]]"
  - "[[VideoFile]]"
---

# RecordingController

## Purpose

Windows only. The single source of truth for **screen recording** state; every way a recording ends goes through `Finish`. UI thread only (`windows/src/Pinpoint.App/RecordingController.cs:8-9`). It is the Windows port of the `RecordingController` described on [[ScreenRecorder]], kept in its own file. The Windows `ScreenRecorder` does the capture and encoding. It also keeps a video that can't be added to the library (moving it to `Videos\Pinpoint`), saves a recording when Windows signs out, and clears temp folders left by recordings that never finished.

## API (internal)

```csharp
internal sealed class RecordingController(LibraryStore library, Dispatcher ui)
{
    public enum State { Idle, Countdown, Starting, Recording, Finishing }
    public State Current { get; }
    public DateTime? StartedAt { get; }
    public event Action? Changed;
    public Action<CaptureMeta, PixelImage?>? Imported { get; set; }
    public Action<string>? Notice { get; set; }
    public Action<string, string>? Error { get; set; }   // title, message
    public bool HoldsRecording { get; }
    public Task Record(RecordTarget target, string? app, int delay);
    public void Stop();
    public async void StopForQuit(Action done);
    public void SaveForSessionEnd();
    public static void CleanUpOldTempFolders();
}
```

Private: `Reason { User, Quit, Failed }`, the `_finishing` task, `TakeQuit`, `End`, `RecorderFailed`, `Finish`, `Rescue`, `Reset`, `HideOutline` and `Describe` (`RecordingController.cs:12`, `:20`, `:82-96`, `:114-191`, `:234-260`).

## Behaviour

### Starting

- `Changed` fires on every state change. `HoldsRecording` is true while starting, recording or finishing, when a file may exist that must be saved before quitting (`RecordingController.cs:22-35`).
- `Record` runs only from `Idle`. With a delay it enters `Countdown` and awaits [[Countdown]] `Run` on the target's monitor; a cancelled countdown returns to `Idle` (`RecordingController.cs:37-46`).
- It then enters `Starting`, builds `RecordingOptions` from [[AppSettings]] (pointer, system audio, microphone), picks a temp folder `%TEMP%\pinpoint-<32 hex>` with a `RecordingGeometry.FileName` file, subscribes to the recorder's `Failed` event through the UI dispatcher, and runs `ScreenRecorder.Start` on a background thread (`RecordingController.cs:47-60`).
- A start failure is logged, disposes the recorder and resets; then a pending quit callback runs, or it shows "Couldn't start recording" with the described error (`RecordingController.cs:61-69`).
- On success it sets `StartedAt`, enters `Recording` and shows a [[RecordingOutline]] whose Stop button calls `Stop`; an outline error is only logged. A quit that arrived while starting finishes the recording and then quits, a failure that arrived while starting finishes as failed, and a microphone note posts through `Notice` (`RecordingController.cs:70-80`).

### Ending once

- `Stop` ends with reason User (`RecordingController.cs:89`).
- `End` starts `Finish` only from `Recording` and keeps its task in `_finishing`. A second call while finishing returns that same task instead of starting another finish, so every caller can wait for the one save (`RecordingController.cs:91-96`).
- `StopForQuit`: idle calls `done` at once; countdown cancels it and calls `done`; starting stores `done` until the start settles; otherwise it awaits `End(Quit)`, which waits for the whole save however long moving a big file takes, then calls `done`. There is no time limit (`RecordingController.cs:98-112`).
- `RecorderFailed` ignores events from an older recorder. While starting it stores the error; while recording it ends as failed (`RecordingController.cs:114-122`).

### Finishing

- `Finish` runs once, only from `Recording`: it enters `Finishing`, hides the outline, disposes the recorder on a background thread (which closes the file) and probes it with [[VideoFile]] `Probe` (`RecordingController.cs:124-132`).
- A playable file is imported with `LibraryStore.CreateRecording` under the name "`<app or Screen>` recording `<date>`". After a failure it also posts "Recording stopped early: `<error>`. Saved what was recorded." (`RecordingController.cs:135-147`).
- If saving to the library fails (an IO, access or library error), it logs, runs `Rescue`, and shows "Couldn't save the recording to the library" with the error and, when the file was kept, "The video was kept at `<path>`." Nothing is shown on quit (`RecordingController.cs:148-154`).
- A file that isn't playable may still hold something, so `Rescue` keeps it too. The message ends "The video file was kept at `<path>`." or "Nothing was saved.". On quit it only logs; after a failure it shows "Recording stopped" with "`<error>`. `<where>`"; after a user stop it shows "Recording failed" with "The recording didn't produce a playable video. `<where>`" (`RecordingController.cs:156-164`).
- It resets to `Idle` before calling `Imported` or any dialog, so a modal message never holds the recorder in `Finishing` (`RecordingController.cs:165-168`).

### Keeping a video: Rescue

- `Rescue` does nothing for a missing or empty file. Otherwise it moves the video to `Videos\Pinpoint` (the user's Videos folder, or `<profile>\Videos` when Windows doesn't report one), creating the folder; if a file with that name is already there it adds a random 32-hex suffix. It returns the new path, or null after logging an IO or access error (`RecordingController.cs:171-191`).

### Windows signing out: SaveForSessionEnd

- When Windows signs out or shuts down there is no time to await background work or show dialogs, so `SaveForSessionEnd` works synchronously on the calling thread. Only from `Recording`: it enters `Finishing`, hides the outline, disposes the recorder, probes the file, and either adds it to the library under the usual name or rescues it. Any exception is logged and the file rescued. Then it resets (`RecordingController.cs:193-215`).
- No `Imported` callback, dialog or handoff runs then; per the code comment those happen next time (`RecordingController.cs:195`).

### Old temp folders: CleanUpOldTempFolders

- Deletes temp folders that a recording never finished with, because Pinpoint or Windows stopped part way. It only touches folders in `%TEMP%` named exactly `pinpoint-` plus 32 hex digits (a GUID in `N` format) whose last write is more than a day old. Each failed delete, and a failed listing, is only logged (`RecordingController.cs:217-232`).

### Reset and messages

- `Reset` deletes the current temp folder (the video has already moved into the library or to `Videos\Pinpoint` when kept), hides the outline, clears the recorder, start time, app, start failure and `_finishing`, and returns to `Idle` (`RecordingController.cs:234-248`).
- `Describe` trims an error message and its trailing full stop for display, or gives the COM error code as `error 0x<hex>`, or "an unknown error" (`RecordingController.cs:256-260`).

## Called by

- [[AppController]] creates it in `Start` with the library and UI dispatcher, wires `Imported`, `Notice` and `Error`, follows `Changed` for the tray icon and Stop item, and runs `CleanUpOldTempFolders` on a background thread at launch (`windows/src/Pinpoint.App/AppController.cs:45-52`). `StartRecording` calls `Record` with `AppSettings.CaptureDelay` (`windows/src/Pinpoint.App/AppController.Recording.cs:11-14`); the record shortcuts and the Stop Recording item call `Stop` (`windows/src/Pinpoint.App/AppController.Capture.cs:18-23`; `AppController.cs:103`); `Quit` calls `StopForQuit` (`AppController.cs:151-161`); `SaveRecordingForSessionEnd` calls `SaveForSessionEnd` (`AppController.cs:148-149`).
- `Program` handles the WPF `SessionEnding` event by saving the open capture and then calling `AppController.SaveRecordingForSessionEnd` (`windows/src/Pinpoint.App/Program.cs:41-45`).

## Related

[[ScreenRecorder]] · [[AppController]] · [[RecordingOutline]] · [[Countdown]] · [[VideoFile]] · [[LibraryStore]] · [[RecordingHandoffBuilder]]

## Sources

- `windows/src/Pinpoint.App/RecordingController.cs` (lines 1-261)
- `windows/src/Pinpoint.App/AppController.cs` (lines 45-52, 103, 148-161)
- `windows/src/Pinpoint.App/AppController.Capture.cs` (lines 18-23)
- `windows/src/Pinpoint.App/AppController.Recording.cs` (lines 11-14)
- `windows/src/Pinpoint.App/Program.cs` (lines 41-45)
