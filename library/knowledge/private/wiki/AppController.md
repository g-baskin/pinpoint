---
type: entity
title: "AppController"
entity: AppController
kind: class
entity_type: class
target: Pinpoint.App
path: "windows/src/Pinpoint.App/AppController.cs"
lines: "10-207"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "401443a"
created: 2026-11-29
updated: 2026-12-04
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
  - "[[ImageFiles]]"
  - "[[RecordingController]]"
  - "[[RecordingHandoffBuilder]]"
  - "[[Countdown]]"
  - "[[RecordingGeometry]]"
  - "[[WindowsIntegration]]"
  - "[[UpdateCheck]]"
used_by: []
tested_by:
  - "windows/tests/Pinpoint.App.Tests/WindowSmokeTests.cs (icon URI only)"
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

> [!contradiction]
> Still capture now prepares and saves solid redactions before any automatic copy when protection is on, rather than blurring after the editor opens. `PostProcess` is now private and skips AI naming for protected stills. See the [prior behavior](#prior-still-capture-behavior) and the [contradiction report](meta/2026-12-04-contradiction-report.md) (`AppController.Capture.cs:149-171`; `AppController.Publishing.cs:11-42`, `:45-81`).

## Purpose

Windows only. The tray app's coordinator: the taskbar-corner icon and menu, shortcuts, the capture flow, screen recording and background naming of new captures (`windows/src/Pinpoint.App/AppController.cs:12-13`). It plays the role [[AppDelegate]] plays on macOS. Also covers `CaptureMode` and `Program`.

The class is `partial` and split across six files in `windows/src/Pinpoint.App/` (a file split with no behavior change): `AppController.cs` (shared fields, constructor, `Start`, the tray menu, `Quit`, `Notify`, `ShowError`, folder helpers and `Dispose`), `AppController.Capture.cs` (`Capture`, `OnSelection`, `StartScrolling`, `Finish`), `AppController.Publishing.cs` (`PublishStill`, `NotifyRedactionReview`, `PostProcess`, `OpenImage`), `AppController.Recording.cs` (`StartRecording`, `RecordingImported`, `OpenInDefaultApp`, the recording tray icon and tooltip), `AppController.Windows.cs` (`ShowMain`, `ShowLibrary`, `ShowSettings`) and `AppController.Updates.cs` (`StartUpdateChecks`, `CheckForUpdates`, `OpenReleasePage`).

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
    public void ShowMain(Workspace.Mode? mode = null);
    public void ShowLibrary();
    public void ShowSettings();
    public async void OpenImage();
    public void Notify(string title, string text, Action? onClick = null);
    public const string IconUri; // pack://application:,,,/Pinpoint;component/Assets/Pinpoint.ico
}
```

## Behaviour

- `Program.Main` allows one running copy: a second launch signals the first to show its window and exits (`windows/src/Pinpoint.App/Program.cs:14-21`, `:47-53`). It installs [[WicCodec]] and the WPF text measurer, turns on the log file and reports unhandled errors (`Program.cs:23-35`). When Windows signs out or shuts down, its `SessionEnding` handler saves the open capture and calls `SaveRecordingForSessionEnd` (`Program.cs:41-45`).
- `Start` sets up the tray icon and menu, creates the [[RecordingController]] (imported, notice and error callbacks) and registers Ctrl+Shift+1 to 5 (area, window, screen, all screens, scrolling), Ctrl+Shift+6 (record area or window), Ctrl+Shift+7 (record full screen) and Ctrl+Shift+L (library). Shortcuts another app owns are reported in a notification, then the main window opens. It also runs `RecordingController.CleanUpOldTempFolders` on a background thread to clear temp folders left by recordings that never finished (`AppController.cs:40-83`).
- The tray menu has a bold Stop Recording item (shown only while recording or saving, reading "Saving Recording…" while saving), Record Area or Window, Record Full Screen, a checked Record Microphone toggle and a Capture Delay submenu with one checked item per `CaptureDelay` option. The checks follow [[AppSettings]] changes, including ones made in Settings (`AppController.cs:53-58`, `:103-139`, `:142-146`).
- `Start` also hands the Start menu setting to `WindowsIntegration.Sync` on a background thread, and again whenever `StartMenuShortcut` changes, so the shortcut follows the setting and both it and the startup entry follow a moved folder (`AppController.cs:56-59`, `:85-89`). See [[WindowsIntegration]].
- Tray balloons: `Notify` stores what a click should do in `_balloonAction`, and `BalloonTipClicked` runs it. By default that opens the latest capture, as before; the update balloon passes its own action that opens the release page (`AppController.cs:63`, `:177-188`).
- Update notice: `StartUpdateChecks` starts a timer whose first tick is 30 seconds after launch and later ticks every 6 hours. Each tick calls `CheckForUpdates(userAsked: false)`, which returns unless `CheckForUpdates` is on and [[UpdateCheck]] says a day has passed since `LastUpdateCheck`. A newer release shows one balloon per version (tracked in `NotifiedUpdateVersion`) and a bold "Update Available: x.y.z…" tray item; failures are only logged. The "Check for Updates…" tray item always checks and answers in a message box: the newer version with an offer to open the download page, "You're up to date", a note that a 0.0.0 build is a development build, or the error. Release pages open only if `UpdateCheck.IsAllowedPage` accepts them, otherwise the releases page (`AppController.cs:131-134`; `AppController.Updates.cs:15-82`). Turning `CheckForUpdates` on in Settings runs a due check at once (`AppController.cs:57`).
- The tray icon and the main window icon load from `IconUri`, the `Pinpoint;component` pack form, which also resolves when another assembly (the UI tests) is the entry point.
- `Quit` (the Quit Pinpoint item) saves a recording in progress first: while a recording is held or counting down it calls `RecordingController.StopForQuit` and shuts down when that finishes; otherwise it cancels any countdown and shuts down. `StopForQuit` waits for the whole save with no time limit (`AppController.cs:151-161`).
- `SaveRecordingForSessionEnd` asks the [[RecordingController]] to save a recording in progress right away with `SaveForSessionEnd`, since the `SessionEnding` handler can't wait (`AppController.cs:148-149`).
- `Capture` first cancels a running [[Countdown]] and starts nothing when one is running. A record shortcut stops a recording in progress and is ignored while a recording is starting or finishing (`AppController.Capture.cs:14-25`). During a scrolling capture, Ctrl+Shift+5 means Done and other captures wait.
- Record Full Screen starts a recording of the display under the mouse at once. Screenshots count down `CaptureDelay` before the screen is grabbed; recordings count down after the area is picked, inside the controller (`AppController.Capture.cs:33-36`).
- Full and all-screen screenshots use `ScreenCapture.Screenshot` and `ScreenshotAll`, which add the pointer when "Show the pointer in screenshots" is on. For other modes it freezes every display and shows a [[SelectionOverlay]] on each, giving focus to the one under the mouse; the record-area picker freezes without the pointer and passes `recording: true` (`AppController.Capture.cs:37-54`).
- A record-area pick of the whole frozen display records the screen, any other region records that area, and a window records that window, named after its owning app when known (`AppController.Capture.cs:68-83`).
- `RecordingImported` notes the new capture, opens the video in the default player when "open editor after capture" is on (else notifies "Recording saved"), runs `PostProcess` on the poster without still-image protection and starts a [[RecordingHandoffBuilder]] build (`AppController.Recording.cs:16-24`).
- While recording or saving, `UpdateRecordingUI` swaps the tray icon for a drawn red dot and sets the tray tooltip to "Pinpoint is recording m:ss" each second, or "Pinpoint is saving the recording" (`AppController.Recording.cs:35-72`, `:74-88`).
- Window mode captures the window itself, including covered parts; area mode crops the frozen screen (`AppController.Capture.cs:91-96`).
- `Finish` keeps the capture guard set until it returns. It awaits `PublishStill`, opens the editor if requested or if review is needed, and uses a review balloon linked to that capture when a protected still needs review. Without review or editor opening, the standard capture balloon reports whether copying actually succeeded (`AppController.Capture.cs:149-171`; `AppController.Publishing.cs:39-42`).
- `PublishStill` keeps the original in [[LibraryStore]]. When auto-redact is on, `StillCapturePublication` uses `Analyzer.AnalyzeForPublication` with [[WindowsVision]] and custom terms. It requires available face scanning, readable OCR, a sensitive match and a valid, flattened image with solid redactions. The actor saves the annotations and render before any requested clipboard copy through `Bitmaps.CopyToClipboard`; invalid preparation, failed render persistence or a failed requested copy routes a protected still to review, never to an original-image copy. With protection off, a requested copy uses the original. It then raises `LibraryChanged` and starts `PostProcess` (`AppController.Publishing.cs:11-36`; `windows/src/Pinpoint.Core/Analyzer.cs:30-34`; `windows/src/Pinpoint.Core/StillCapturePublication.cs:13-64`).
- Private `PostProcess` still runs OCR with [[WindowsVision]] (no faces) on the original for local search and an offline name. Only unprotected images can use optional AI naming and tagging; protected stills skip it even after a successful redaction. For a recording an OCR name gets the prefix "Recording: ", and when OCR finds nothing better the given name stays. The metadata merge preserves edits made meanwhile (`AppController.Publishing.cs:45-105`).
- `OpenImage` prevents overlapping imports and uses `PublishStill` for each readable file with the same protection setting and custom terms but no automatic clipboard copy. It opens imported images, returns to the last image that needs review and shows one review balloon, and reports unreadable or failed imports together (`AppController.Publishing.cs:107-140`).

## Called by

- `Program.Main` creates it and calls `Start` on app startup (`Program.cs:37-38`).
- Windows across the app use `AppController.Shared`, `LibraryChanged` and `ShowError`.

## Related

[[AppDelegate]] · [[Workspace]] · [[SelectionOverlay]] · [[ScrollCaptureSession]] · [[WindowsVision]] · [[HotKeyCenter]] · [[RecordingController]] · [[RecordingHandoffBuilder]] · [[Countdown]]

## Sources

- `windows/src/Pinpoint.App/AppController.cs` (lines 10-207)
- `windows/src/Pinpoint.App/AppController.Capture.cs` (lines 6-172)
- `windows/src/Pinpoint.App/AppController.Publishing.cs` (lines 7-141)
- `windows/src/Pinpoint.App/AppController.Recording.cs` (lines 7-90)
- `windows/src/Pinpoint.App/AppController.Windows.cs` (lines 5-37)
- `windows/src/Pinpoint.App/AppController.Updates.cs` (lines 8-83)
- `windows/src/Pinpoint.Core/StillCapturePublication.cs` (lines 13-66)
- `windows/src/Pinpoint.App/Program.cs` (lines 7-56)

## Prior still-capture behavior

> [!stale]
> Historical only. The active behavior above supersedes this path in the approved `dev` working tree; these source ranges refer to baseline commit `d25f4f9`.
>
> `Finish` saved and optionally copied the original, then opened the editor or showed a notification. Only the editor path called `AutoRedactWhenReady`, which blurred immediately if analysis existed or subscribed to `AnalysisReady` once (`windows/src/Pinpoint.App/AppController.cs:312-341`, `:485-490` at `d25f4f9`). `PostProcess(CaptureMeta, PixelImage)` was public, and `OpenImage` saved and opened the original synchronously without still-image protection (`:425-483`, `:522-545` at `d25f4f9`).
