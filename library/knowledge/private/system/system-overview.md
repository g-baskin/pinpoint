# System Overview

> Category: System | Version: 1.0 | Date: November 2026 | Status: Active

For contributors new to Pinpoint: how the two Swift targets divide the work, how the app starts and lives in the menu bar, and how the single main window, menus and global hotkeys connect to the rest of the system. The last section covers the same ground for the Windows app in `windows/`.

**Related:**
- [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md)
- [`../editor/markup-and-rendering.md`](../editor/markup-and-rendering.md)
- [`../storage/library-and-handoff.md`](../storage/library-and-handoff.md)
- [`../ai/agent-and-providers.md`](../ai/agent-and-providers.md)
- [`../glossary/glossary.md`](../glossary/glossary.md)
- [`../../../../windows/README.md`](../../../../windows/README.md) (Windows app summary)
- [`../code-graph/windows-graph.md`](../code-graph/windows-graph.md)
- [`../architecture/ADR-2-stored-data-identifiers.md`](../architecture/ADR-2-stored-data-identifiers.md)

---

## Why the code is split in two

Pinpoint is a native macOS app built with Swift Package Manager for macOS 14 and later (`Package.swift`). The package declares three targets: `PinpointCore`, a library with no app UI, `Pinpoint`, the executable app that depends on it, and `PinpointCoreTests`, which tests only the core. Logic that can run without windows (markup model, rendering, on-device analysis, sensitive-text detection, AI clients, the agent, the library on disk, handoff text) lives in `PinpointCore` so it can be unit-tested. The app target holds everything that needs AppKit windows, ScreenCaptureKit, SwiftUI views or user settings, and it has no tests.

```mermaid
flowchart TD
    subgraph appTarget [Pinpoint app target]
        mainSwift[main.swift] --> appDelegate[AppDelegate]
        appDelegate --> hotKeys[HotKeyCenter]
        appDelegate --> captureService[CaptureService]
        appDelegate --> selectionOverlay[SelectionOverlay]
        appDelegate --> workspace[Workspace]
        workspace --> mainWindow[MainWindowController and MainView]
        workspace --> editorModel[EditorModel]
        workspace --> libraryModel[LibraryModel]
        appSettings[AppSettings]
    end
    subgraph coreTarget [PinpointCore library]
        annotation[Annotation]
        renderer[Renderer]
        analyzer[Analyzer and SensitiveDetector]
        regionDetector[UIRegionDetector]
        llm[LLMClient and providers]
        agent[EditAgent and AgentToolbox]
        assistants[Assistants and GuideBuilder]
        libraryStore[LibraryStore]
        handoff[Handoff]
    end
    editorModel --> renderer
    editorModel --> analyzer
    editorModel --> agent
    editorModel --> handoff
    selectionOverlay --> regionDetector
    libraryModel --> libraryStore
    appSettings --> llm
```

| Target | Key files | Role |
|---|---|---|
| `PinpointCore` | `Annotation.swift`, `Renderer.swift`, `Analyzer.swift`, `StillCapturePublication.swift`, `Sensitive.swift`, `UIRegionDetector.swift`, `LLM.swift`, `ChatGPTPlan.swift`, `CodexClient.swift`, `Agent.swift`, `Assistants.swift`, `Library.swift`, `Handoff.swift`, `ImageIO.swift`, `JSONValue.swift` | Pure logic and I/O, testable |
| `Pinpoint` | `main.swift`, `AppDelegate.swift`, `HotKeys.swift`, `CaptureService.swift`, `SelectionOverlay.swift`, `MainWindow.swift`, `EditorModel.swift`, `CanvasView.swift`, `EditorView.swift`, `LibraryView.swift`, `AppSettings.swift`, `SettingsView.swift`, dictation and note prompt files | Windows, capture, user input, settings |

---

## App lifecycle

`Sources/Pinpoint/main.swift` is six lines: it takes `NSApplication.shared`, creates an `AppDelegate` on the main actor, assigns it as the delegate and calls `app.run()`. There is no storyboard or SwiftUI `App` struct.

`AppDelegate` (`Sources/Pinpoint/AppDelegate.swift`) owns the long-lived objects: a `LibraryStore` created at its default root, a lazily created `Workspace`, the main window controller, the settings window and the array of selection overlays used during a capture. It also keeps a `capturing` flag so a second capture request is ignored while one is in progress. Still captures and imports use `StillCapturePublication` to gate automatic copy and AI naming when auto-redact is enabled; see [the still-capture flow](../capture/capture-pipeline.md#after-a-still-capture-or-import).

```mermaid
sequenceDiagram
    participant Main as main.swift
    participant App as NSApplication
    participant Del as AppDelegate
    participant HK as HotKeyCenter
    participant Win as MainWindowController

    Main->>App: delegate = AppDelegate()
    Main->>App: run()
    App->>Del: applicationDidFinishLaunching
    Del->>App: setActivationPolicy(.accessory)
    Del->>Del: buildMainMenu() and buildStatusItem()
    Del->>HK: register Control+Shift+1/2/3/4 and L
    Del->>Del: log CaptureService.hasPermission()
    Del->>Win: showMain() on next main-queue turn
    Note over Del,Win: Closing the window drops back to .accessory
    App->>Del: applicationShouldHandleReopen (no visible windows)
    Del->>Win: showMain()
    App->>Del: applicationWillTerminate
    Del->>Del: workspace.saveCurrent()
```

On launch the app starts with the `.accessory` activation policy, which keeps it out of the Dock and the app switcher. It then builds the menus, registers hotkeys and logs the Screen Recording preflight result without prompting: the code comment notes the preflight can report false even when access works, so Pinpoint only asks after a capture actually fails (see [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md)). Finally it opens the main window.

### Dock presence follows open windows

`activate()` switches the policy to `.regular` and activates the app whenever a real window is shown (main window, settings, an error alert). `updateActivationPolicy()` switches back to `.accessory` when neither the main window nor the settings window is visible. It runs when the main window closes (`MainWindowController.windowWillClose` calls `mainWindowClosed()`) and when the settings window posts `willCloseNotification`. The result: Pinpoint appears in the Dock only while a window is open and otherwise lives in the menu bar.

### Saving on the way out

`applicationWillTerminate` and `MainWindowController.windowWillClose` both call `Workspace.saveCurrent()`, so the open capture is written to the library when the window closes or the app quits.

---

## Main window and workspace

Pinpoint has one main window. `MainWindowController` (`Sources/Pinpoint/MainWindow.swift`) creates a 1280 by 820 titled, resizable window hosting the SwiftUI `MainView`, and persists its frame under the autosave name `PinpointMain`.

`Workspace` is the observable state behind that window. It holds the `LibraryStore`, a `LibraryModel` for the library grid, the current `EditorModel` (at most one capture is open at a time), the `mode` (`.editor` or `.library`) and the sidebar tab (Properties or Assistant). Key behaviour:

- `open(meta:image:)` does nothing but switch to editor mode if that capture is already open. Otherwise it saves the current capture and creates a fresh `EditorModel`.
- `open(id:)` loads the meta and original image from the store first.
- `saveCurrent()` calls `EditorModel.save()` (which re-renders) only when the editor is dirty or its markup or crop differ from the stored meta. Otherwise it just rewrites `meta.json`, which keeps name and tag edits. If that `writeMeta` fails, the error is shown in an alert.
- It observes the `pinpointLibraryChanged` notification and closes the editor if the open capture was deleted.

`MainView` stacks a `TopBar` over either the `LibraryView` or the editor. The top bar has a Capture menu button (primary action is area capture; the menu lists the four capture modes and Open Image), an Editor/Library segmented picker and, in editor mode, the tool strip and editor actions (undo, redo, reset crop, copy, Handoff menu, share, export, save). The editor body is a horizontal split of the canvas and a sidebar, with a tray of recent captures, search and zoom controls underneath. With no capture open, `EmptyEditor` shows a "Capture Now" button above the tray.

---

## Menu bar and main menu

Pinpoint has two menus, both built in code in `AppDelegate`.

The **status item** (`buildStatusItem`) uses the `camera.viewfinder` SF Symbol as a template image. Its menu offers Capture Area or Window, Capture Window, Capture Full Screen, Capture All Screens, Open Pinpoint, Open Image, Library, Settings and Quit.

The **main menu** (`buildMainMenu`) is the standard app menu bar visible while a Pinpoint window is active, so standard shortcuts work. It has Pinpoint (About, Settings, Quit), File (Capture Area or Window, Open Image, Library, Save to Library with Command+S, Export with Shift+Command+E, Close), Edit (Undo, Redo, Cut, Copy, Paste, Delete, Select All) and Window (Minimize). Save, Export, Undo and Redo are sent as untargeted selectors (`saveDocument:`, `exportDocument:`, `undo:`, `redo:`) through the responder chain: `CanvasView` handles undo, redo, copy and delete when it has focus, and `MainWindowController` implements save, export, undo and redo as a fallback.

---

## Global hotkeys

`HotKeyCenter` (`Sources/Pinpoint/HotKeys.swift`) registers system-wide shortcuts with Carbon's `RegisterEventHotKey`, which needs no Accessibility permission. It installs one keyboard event handler on first use, maps each hotkey id to a closure and dispatches the closure on the main queue. If registration fails (for example another app owns the shortcut), it logs that the hotkey is unavailable and carries on.

| Shortcut | Action |
|---|---|
| Control+Shift+1 | Capture area or window (`CaptureMode.area`) |
| Control+Shift+2 | Capture window (`CaptureMode.window`) |
| Control+Shift+3 | Capture the screen under the mouse (`CaptureMode.screen`) |
| Control+Shift+4 | Capture all screens (`CaptureMode.allScreens`) |
| Control+Shift+L | Open the library |

---

## Stored identifiers

The bundle id, the Keychain service and the library root name where users' data lives. Changing any of them needs a launch-time migration before `AppDelegate` creates the `LibraryStore`; see [ADR-2](../architecture/ADR-2-stored-data-identifiers.md). The capture flow is described next in [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md).

---

## Windows

A Windows version of Pinpoint lives in `windows/`, written in C# for .NET 8 with WPF. It has not been tested on Windows yet and has no installer (`windows/README.md`). It mirrors the macOS split: `windows/src/Pinpoint.Core` is a port of `PinpointCore` with no Windows-only dependencies, so it builds and is tested on any OS (`windows/tests/Pinpoint.Core.Tests`, xUnit), and `windows/src/Pinpoint.App` is the WPF app that references it (`Pinpoint.App.csproj`). The app targets `net8.0-windows10.0.19041.0`, so it runs on Windows 10 version 2004 or later, and compiles elsewhere through `EnableWindowsTargeting`.

```mermaid
flowchart TD
    subgraph winApp [Pinpoint.App WPF]
        program[Program.Main] --> controller[AppController]
        controller --> tray[NotifyIcon tray menu]
        controller --> winHotKeys[HotKeyCenter]
        controller --> screenCapture[ScreenCapture GDI]
        controller --> winOverlay[SelectionOverlay]
        controller --> winWorkspace[Workspace]
        winWorkspace --> winMain[MainWindow]
        winWorkspace --> winEditor[EditorModel]
        winWorkspace --> winLibrary[LibraryModel]
        adapters[WicCodec, WpfTextMeasurer, WindowsVision]
        winSettings[AppSettings]
    end
    subgraph winCore [Pinpoint.Core]
        coreShared[Annotation, Analyzer, SensitiveDetector, UIRegionDetector, ScrollStitcher]
        coreAi[ILLMClient providers, EditAgent, Assistants]
        coreStore[LibraryStore, KeyValueStore, DpapiSecretStore]
        corePorts[IImageCodec, ITextMeasurer, IVisionEngine]
    end
    program --> adapters
    adapters --> corePorts
    winEditor --> coreShared
    winEditor --> coreAi
    winLibrary --> coreStore
    winSettings --> coreStore
```

The main differences from the macOS layout:

| Concern | macOS | Windows |
|---|---|---|
| Entry point | `main.swift` and `AppDelegate` | `Program.Main` (`windows/src/Pinpoint.App/Program.cs`) and `AppController` (`AppController.cs` plus its `AppController.*.cs` partial files) |
| Lives in | Menu bar status item | Taskbar-corner (notification area) icon, a WinForms `NotifyIcon` |
| Second launch | Reopen event | A named mutex keeps one copy running; a second launch signals an event so the running copy shows its window, then exits (`Program.cs:14-21`, `40-45`) |
| Global hotkeys | Carbon `RegisterEventHotKey` | Win32 `RegisterHotKey` on a hidden message window (`HotKeys.cs`) |
| Rendering | `Renderer` in the core | `AnnotationRenderer` in the app (`Rendering.cs`), because it draws with WPF |
| Settings and secrets | UserDefaults and Keychain | `settings.json` and DPAPI-encrypted files under `%LOCALAPPDATA%\Pinpoint` (`windows/src/Pinpoint.Core/Storage.cs`) |

### Start-up

`Program.Main` checks the single-instance mutex, turns on file logging, plugs the Windows pieces into the core (`ImageFiles.Codec = new WicCodec()`, `TextMetrics.Current = new WpfTextMeasurer()`), routes unhandled exceptions to the log and an error box, and runs a WPF `Application` with `ShutdownMode.OnExplicitShutdown`, so closing the window does not quit. `AppController.Start` then shows the tray icon (double-click opens Pinpoint), registers the shortcuts and opens the main window. Disposing the controller at exit saves the open capture (`Workspace.SaveCurrent`), unregisters the hotkeys and removes the tray icon.

The tray menu lists the five capture modes, Open Pinpoint, Open Image, Library, Settings, Open Log Folder, Check for Updates and Quit, plus an Update Available item once a newer release is known. When a capture does not open the editor, or some shortcuts could not be registered, the tray shows a balloon notification instead of an alert; clicking the "Captured" balloon opens that capture, and clicking the update balloon opens the release page.

### Shortcuts

Windows uses Ctrl where macOS uses Control: Ctrl+Shift+1 to 5 for the capture modes and Ctrl+Shift+L for the library (`AppController.cs:66-76`). If another app already owns one, `HotKeyCenter.Register` logs it and returns false, and the user is told to use the tray icon instead.

### Main window

`MainWindow` (`MainWindow.cs`) plays the part of `MainView`: a Capture menu button, editor and library modes, the tool strip and the editor actions, with the editor's keyboard shortcuts using Ctrl (Ctrl+Z, Ctrl+Y, Ctrl+C, Ctrl+S, Ctrl+Shift+E, Ctrl+O). `Workspace` (in `LibraryModel.cs`) behaves like the macOS one: one open capture at a time, saving the previous one before opening another, and closing the editor when its capture is deleted.

### Stored locations

The library root (`%USERPROFILE%\Pictures\Pinpoint`), `%LOCALAPPDATA%\Pinpoint\settings.json`, the `Secrets` folder and the single-instance name are the Windows counterparts of the identifiers in ADR-2. Changing them orphans users' data, so a change needs a migration (`windows/README.md`, `AppPaths` in `Storage.cs`).

### Start menu, sign-in and update notice

There is no installer, so the app looks after its own place in Windows. At launch and when the setting changes, [[WindowsIntegration]] keeps `Pinpoint.lnk` in the user's Start menu Programs folder (on by default) and, if the user turned on "Open Pinpoint when you sign in", a `Pinpoint` value in the per-user Run key. Both are pointed at the running `Pinpoint.exe` again if its folder moved, and turning the shortcut off removes it only when it points at this copy. Nothing needs admin rights.

[[UpdateCheck]] in the core is Pinpoint's only network call of its own: at most once a day it reads the latest release's version number from the GitHub API, with no credentials, and the app shows one balloon per newer version and a tray item linking to the release page. It never downloads or installs anything, and Settings > Windows turns it off (`windows/src/Pinpoint.Core/UpdateCheck.cs`, `AppController.Updates.cs:16-82`).

### Tests on Windows

`windows/tests/Pinpoint.App.Tests` builds, lays out and renders the editor canvas, the capture picker, Settings and the main window on an STA thread, and exercises the shortcut and Run-key helpers against temp files and a temp registry key. It needs Windows, so `windows/scripts/check.sh` only builds it on macOS and Linux, and the `windows` GitHub Actions workflow (`.github/workflows/windows.yml`) runs every test on `windows-latest` for each push to `dev` or `main` and each pull request.
