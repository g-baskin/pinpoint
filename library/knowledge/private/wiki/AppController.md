---
type: entity
title: "AppController"
entity: AppController
kind: class
entity_type: class
target: Pinpoint.App
path: "windows/src/Pinpoint.App/AppController.cs"
lines: "10-354"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "95c1534"
created: 2026-11-29
updated: 2026-11-29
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
used_by: []
tested_by: []
tags:
  - entity
  - windows
  - app
related:
  - "[[AppDelegate]]"
  - "[[WicCodec]]"
---

# AppController

## Purpose

Windows only. The tray app's coordinator: the taskbar-corner icon and menu, shortcuts, the capture flow and background naming of new captures (`windows/src/Pinpoint.App/AppController.cs:12-13`). It plays the role [[AppDelegate]] plays on macOS. Also covers `CaptureMode` and `Program`.

## API (internal)

```csharp
internal enum CaptureMode { Area, Window, Screen, AllScreens, Scrolling }

internal sealed class AppController : IDisposable
{
    public static AppController? Shared { get; }
    public static event Action? LibraryChanged;
    public LibraryStore Library { get; }
    public WindowsVision Vision { get; }
    public Workspace Workspace { get; }

    public void Start();
    public async void Capture(CaptureMode mode);
    public void PostProcess(CaptureMeta meta, PixelImage image);
    public void ShowMain(Workspace.Mode? mode = null);
    public void ShowLibrary();
    public void ShowSettings();
    public void OpenImage();
}
```

## Behaviour

- `Program.Main` allows one running copy: a second launch signals the first to show its window and exits (`windows/src/Pinpoint.App/Program.cs:14-21`, `:40-45`). It installs [[WicCodec]] and the WPF text measurer, turns on the log file and reports unhandled errors (`Program.cs:23-35`).
- `Start` sets up the tray icon and menu and registers Ctrl+Shift+1 to 5 (area, window, screen, all screens, scrolling) and Ctrl+Shift+L (library). Shortcuts another app owns are reported in a notification, then the main window opens (`AppController.cs:37-61`).
- `Capture` grabs a full or all-screen capture directly. For other modes it freezes every display and shows a [[SelectionOverlay]] on each, giving focus to the one under the mouse (`AppController.cs:92-125`). During a scrolling capture, Ctrl+Shift+5 means Done and other captures wait (`AppController.cs:95`).
- Window mode captures the window itself, including covered parts; area mode crops the frozen screen (`AppController.cs:138-143`).
- `Finish` saves to the library, optionally copies, then opens the editor (with optional auto-redact once analysis is ready) or shows a notification (`AppController.cs:186-215`, `:267-272`).
- `PostProcess` runs OCR with [[WindowsVision]] (no faces) for search and an offline name, then the optional AI name and tags. It won't overwrite a name or tags the user changed in the open editor meanwhile (`AppController.cs:218-265`).
- `OpenImage` imports one or more image files into the library (`AppController.cs:304-327`).

## Called by

- `Program.Main` creates it and calls `Start` on app startup (`Program.cs:37-38`).
- Windows across the app use `AppController.Shared`, `LibraryChanged` and `ShowError`.

## Related

[[AppDelegate]] · [[Workspace]] · [[SelectionOverlay]] · [[ScrollCaptureSession]] · [[WindowsVision]] · [[HotKeyCenter]]

## Sources

- `windows/src/Pinpoint.App/AppController.cs` (lines 10-354)
- `windows/src/Pinpoint.App/Program.cs` (lines 7-49)
