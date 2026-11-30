---
type: entity
title: "AppController"
entity: AppController
kind: class
entity_type: class
target: Pinpoint.App
path: "windows/src/Pinpoint.App/AppController.cs"
lines: "10-557"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "35c0a7a"
created: 2026-11-29
updated: 2026-11-30
depends_on:
  - "[[LibraryStore]]"
  - "[[Workspace]]"
  - "[[WindowsVision]]"
  - "[[HotKeyCenter]]"
  - "[[SelectionOverlay]]"
  - "[[CaptureService]]"
  - "[[ScrollCaptureSession]]"
  - "[[AppSettings]]"
  - "[[Analyzer]]"
  - "[[Assistants]]"
  - "[[EditorModel]]"
  - "[[RecordingController]]"
  - "[[RecordingHandoffBuilder]]"
  - "[[Countdown]]"
  - "[[RecordingGeometry]]"
used_by: []
tested_by: []
tags:
  - entity
  - windows
  - app
related:
  - "[[AppDelegate]]"
  - "[[WicCodec]]"
  - "[[RecordingController]]"
---

# AppController

## Purpose

Windows only. The tray app's coordinator: the taskbar-corner icon and menu, shortcuts, the capture flow, screen recording and background naming of new captures (`windows/src/Pinpoint.App/AppController.cs:12-13`). It plays the role [[AppDelegate]] plays on macOS. Also covers `CaptureMode` and `Program`.

## API (internal)

```csharp
internal enum CaptureMode { Area, Window, Screen, AllScreens, Scrolling, RecordArea, RecordScreen }

internal sealed class AppController : IDisposable
{
    public static AppController? Shared { get; }
    public static event Action? LibraryChanged;
    public static void RaiseLibraryChanged();
    public static void OpenInDefaultApp(string path);
    public LibraryStore Library { get; }
    public WindowsVision Vision { get; }
    public Workspace Workspace { get; }

    public void Start();
    public void Quit();
    public void SaveRecordingForSessionEnd();
    public async void Capture(CaptureMode mode);
    public void PostProcess(CaptureMeta meta, PixelImage image);
    public void ShowMain(Workspace.Mode? mode = null);
    public void ShowLibrary();
    public void ShowSettings();
    public void OpenImage();
}
```

## Behaviour

- `Program.Main` allows one running copy: a second launch signals the first to show its window and exits (`windows/src/Pinpoint.App/Program.cs:14-21`, `:47-53`). It installs [[WicCodec]] and the WPF text measurer, turns on the log file and reports unhandled errors (`Program.cs:23-35`). When Windows signs out or shuts down, its `SessionEnding` handler saves the open capture and calls `SaveRecordingForSessionEnd` (`Program.cs:41-45`).
- `Start` sets up the tray icon and menu, creates the [[RecordingController]] (imported, notice and error callbacks) and registers Ctrl+Shift+1 to 5 (area, window, screen, all screens, scrolling), Ctrl+Shift+6 (record area or window), Ctrl+Shift+7 (record full screen) and Ctrl+Shift+L (library). Shortcuts another app owns are reported in a notification, then the main window opens. It also runs `RecordingController.CleanUpOldTempFolders` on a background thread to clear temp folders left by recordings that never finished (`AppController.cs:43-82`).
- The tray menu has a bold Stop Recording item (shown only while recording or saving, reading "Saving Recording…" while saving), Record Area or Window, Record Full Screen, a checked Record Microphone toggle and a Capture Delay submenu with one checked item per `CaptureDelay` option. The checks follow [[AppSettings]] changes, including ones made in Settings (`AppController.cs:56-59`, `:96-128`, `:131-135`).
- `Quit` (the Quit Pinpoint item) saves a recording in progress first: while a recording is held or counting down it calls `RecordingController.StopForQuit` and shuts down when that finishes; otherwise it cancels any countdown and shuts down. `StopForQuit` waits for the whole save with no time limit (`AppController.cs:140-151`).
- `SaveRecordingForSessionEnd` asks the [[RecordingController]] to save a recording in progress right away with `SaveForSessionEnd`, since the `SessionEnding` handler can't wait (`AppController.cs:137-138`).
- `Capture` first cancels a running [[Countdown]] and starts nothing when one is running. A record shortcut stops a recording in progress and is ignored while a recording is starting or finishing (`AppController.cs:156-165`). During a scrolling capture, Ctrl+Shift+5 means Done and other captures wait.
- Record Full Screen starts a recording of the display under the mouse at once. Screenshots count down `CaptureDelay` before the screen is grabbed; recordings count down after the area is picked, inside the controller (`AppController.cs:175-178`).
- Full and all-screen screenshots use `ScreenCapture.Screenshot` and `ScreenshotAll`, which add the pointer when "Show the pointer in screenshots" is on. For other modes it freezes every display and shows a [[SelectionOverlay]] on each, giving focus to the one under the mouse; the record-area picker freezes without the pointer and passes `recording: true` (`AppController.cs:179-196`).
- A record-area pick of the whole frozen display records the screen, any other region records that area, and a window records that window, named after its owning app when known (`AppController.cs:210-225`).
- `RecordingImported` notes the new capture, opens the video in the default player when "open editor after capture" is on (else notifies "Recording saved"), runs `PostProcess` on the poster and starts a [[RecordingHandoffBuilder]] build (`AppController.cs:329-337`).
- While recording or saving, `UpdateRecordingUI` swaps the tray icon for a drawn red dot and sets the tray tooltip to "Pinpoint is recording m:ss" each second, or "Pinpoint is saving the recording" (`AppController.cs:348-385`, `:387-402`).
- Window mode captures the window itself, including covered parts; area mode crops the frozen screen (`AppController.cs:234-237`).
- `Finish` saves to the library, optionally copies, then opens the editor (with optional auto-redact once analysis is ready) or shows a notification (`AppController.cs:291-320`, `:464-469`).
- `PostProcess` runs OCR with [[WindowsVision]] (no faces) for search and an offline name, then the optional AI name and tags. For a recording an OCR name gets the prefix "Recording: ", and when OCR finds nothing better the given name stays. It won't overwrite a name or tags the user changed in the open editor meanwhile (`AppController.cs:404-462`).
- `OpenImage` imports one or more image files into the library.

## Called by

- `Program.Main` creates it and calls `Start` on app startup (`Program.cs:37-38`).
- Windows across the app use `AppController.Shared`, `LibraryChanged` and `ShowError`.

## Related

[[AppDelegate]] · [[Workspace]] · [[SelectionOverlay]] · [[ScrollCaptureSession]] · [[WindowsVision]] · [[HotKeyCenter]] · [[RecordingController]] · [[RecordingHandoffBuilder]] · [[Countdown]]

## Sources

- `windows/src/Pinpoint.App/AppController.cs` (lines 10-557)
- `windows/src/Pinpoint.App/Program.cs` (lines 7-56)
