# Windows Graph: Projects, Files and Main Flows

> Category: Code Graph | Version: 1.0 | Date: November 2026 | Status: Active

For contributors working on the Windows app in `windows/`: which C# project and file leans on which, where the Windows-only pieces plug into the shared core, and how a capture travels from shortcut to editor.

**Related:**
- [`module-graph.md`](module-graph.md)
- [`flows.md`](flows.md)
- [`type-graph.md`](type-graph.md)
- [`README.md`](README.md)
- [`../system/system-overview.md`](../system/system-overview.md)
- [`../../../../windows/README.md`](../../../../windows/README.md)

---

## Why this exists

The Windows app is a port, not a wrapper: `windows/src/Pinpoint.Core` re-implements `Sources/PinpointCore` in C#, and `windows/src/Pinpoint.App` re-implements the macOS app target in WPF. The macOS graphs in this folder describe the Swift files only. This page gives the same view for the C# files, using the same rules: an arrow `A --> B` means "a file in A names a type declared in B", a compile-time reference rather than a call order. The sequence diagrams show what happens at run time, read from the source; the app was not run on Windows.

## Project level

`windows/Pinpoint.Windows.sln` holds three projects. The app and the tests reference the core; nothing references the app.

```mermaid
flowchart TD
    appProject["Pinpoint.App (WinExe, net8.0-windows10.0.19041.0, WPF)"]
    coreProject["Pinpoint.Core (net8.0)"]
    testProject["Pinpoint.Core.Tests (xUnit)"]
    appProject --> coreProject
    testProject --> coreProject
```

Source: `windows/src/Pinpoint.App/Pinpoint.App.csproj` (the `ProjectReference` to the core) and `windows/src/Pinpoint.Core/Pinpoint.Core.csproj` (plain `net8.0`, no Windows target, `InternalsVisibleTo` the tests). The core-to-app rule holds: the derivation below found 0 edges from a core file to an app file.

## Where Windows plugs into the core

The core stays portable by asking for platform features through small interfaces. The app supplies the Windows implementations at start-up or on first use; tests use the portable defaults.

```mermaid
flowchart LR
    subgraph appSide["Pinpoint.App"]
    program["Program.Main"]
    wicCodec["WicCodec"]
    wpfMeasurer["WpfTextMeasurer"]
    windowsVision["WindowsVision"]
    controller["AppController"]
    end
    subgraph coreSide["Pinpoint.Core"]
    imageCodec["IImageCodec via ImageFiles.Codec"]
    textMeasurer["ITextMeasurer via TextMetrics.Current"]
    visionEngine["IVisionEngine passed to Analyzer.Analyze"]
    secretStore["ISecretStore: DpapiSecretStore"]
    pngCodec["PngCodec default"]
    estimating["EstimatingTextMeasurer default"]
    end
    program --> wicCodec
    program --> wpfMeasurer
    controller --> windowsVision
    wicCodec -.implements.-> imageCodec
    wpfMeasurer -.implements.-> textMeasurer
    windowsVision -.implements.-> visionEngine
    pngCodec -.implements.-> imageCodec
    estimating -.implements.-> textMeasurer
```

| Interface | Declared | Windows implementation | Set where |
|---|---|---|---|
| `IImageCodec` | `windows/src/Pinpoint.Core/Images.cs:150` | `WicCodec` (Windows Imaging Component), `windows/src/Pinpoint.App/Imaging.cs:67` | `Program.cs:24` |
| `ITextMeasurer` | `windows/src/Pinpoint.Core/Annotation.cs:58` | `WpfTextMeasurer`, `Imaging.cs:95` | `Program.cs:25` |
| `IVisionEngine` | `windows/src/Pinpoint.Core/Analyzer.cs:17` | `WindowsVision` (Windows OCR and face detection), `Imaging.cs:109` | `AppController.Vision`, `AppController.cs:20` |
| `ISecretStore` | `windows/src/Pinpoint.Core/Storage.cs:66` | `DpapiSecretStore`, in the core itself, `Storage.cs:100` | `SecretStore.Default`, `Storage.cs:77-78` (memory store off Windows) |

Unlike macOS, the annotation renderer is in the app (`AnnotationRenderer`, `windows/src/Pinpoint.App/Rendering.cs:14`), because it draws with WPF.

## Inside Pinpoint.App

Sixteen files and 41 edges, leaving out edges to the helpers `Native.cs` (Win32 declarations) and `Ui.cs` (control factories), which most files use, and the shared `Observable` base class in `EditorModel.cs`. `AppController.cs` is the hub, like `AppDelegate.swift`; `EditorModel.cs`, `LibraryModel.cs`, `MainWindow.cs` and `SettingsWindow.cs` reach back to it through `AppController.Shared`.

```mermaid
flowchart TD
    subgraph winAppGroup["Pinpoint.App"]
    winAppController["AppController.cs"]
    winAppSettings["AppSettings.cs"]
    winCanvasView["CanvasView.cs"]
    winEditorModel["EditorModel.cs"]
    winHotKeys["HotKeys.cs"]
    winImaging["Imaging.cs"]
    winLibraryModel["LibraryModel.cs"]
    winMainWindow["MainWindow.cs"]
    winProgram["Program.cs"]
    winRendering["Rendering.cs"]
    winScreenCapture["ScreenCapture.cs"]
    winScrollCaptureSession["ScrollCaptureSession.cs"]
    winSelectionOverlay["SelectionOverlay.cs"]
    winSettingsWindow["SettingsWindow.cs"]
    winSpeechDictation["SpeechDictation.cs"]
    winUi["Ui.cs"]
    end
    winAppController --> winAppSettings
    winAppController --> winEditorModel
    winAppController --> winHotKeys
    winAppController --> winImaging
    winAppController --> winLibraryModel
    winAppController --> winMainWindow
    winAppController --> winScreenCapture
    winAppController --> winScrollCaptureSession
    winAppController --> winSelectionOverlay
    winAppController --> winSettingsWindow
    winCanvasView --> winAppSettings
    winCanvasView --> winEditorModel
    winCanvasView --> winRendering
    winEditorModel --> winAppController
    winEditorModel --> winAppSettings
    winEditorModel --> winImaging
    winEditorModel --> winRendering
    winLibraryModel --> winAppController
    winLibraryModel --> winAppSettings
    winLibraryModel --> winEditorModel
    winLibraryModel --> winImaging
    winMainWindow --> winAppController
    winMainWindow --> winAppSettings
    winMainWindow --> winCanvasView
    winMainWindow --> winEditorModel
    winMainWindow --> winLibraryModel
    winMainWindow --> winRendering
    winProgram --> winAppController
    winProgram --> winImaging
    winRendering --> winImaging
    winScrollCaptureSession --> winScreenCapture
    winSelectionOverlay --> winImaging
    winSelectionOverlay --> winScreenCapture
    winSettingsWindow --> winAppController
    winSettingsWindow --> winAppSettings
    winSettingsWindow --> winScreenCapture
    winSettingsWindow --> winSpeechDictation
    winSpeechDictation --> winAppSettings
    winUi --> winEditorModel
    winUi --> winRendering
    winUi --> winSpeechDictation
```

## Pinpoint.App to Pinpoint.Core

Forty-four edges from the app into the core, leaving out `Log.cs` (`PinpointLog`, used by most files) and `Json.cs` (JSON helpers). The geometry types (`PointD`, `SizeD`, `RectD`, `windows/src/Pinpoint.Core/Geometry.cs`) are `record struct`s used almost everywhere and are not drawn. `EditorModel.cs` is again the widest consumer, and `Imaging.cs` is where the Windows adapters meet the core's interfaces.

```mermaid
flowchart LR
    subgraph winAppGroup["Pinpoint.App"]
    winAppController["AppController.cs"]
    winAppSettings["AppSettings.cs"]
    winCanvasView["CanvasView.cs"]
    winEditorModel["EditorModel.cs"]
    winImaging["Imaging.cs"]
    winLibraryModel["LibraryModel.cs"]
    winMainWindow["MainWindow.cs"]
    winProgram["Program.cs"]
    winRendering["Rendering.cs"]
    winScreenCapture["ScreenCapture.cs"]
    winScrollCaptureSession["ScrollCaptureSession.cs"]
    winSelectionOverlay["SelectionOverlay.cs"]
    winSettingsWindow["SettingsWindow.cs"]
    winUi["Ui.cs"]
    end
    subgraph winCoreGroup["Pinpoint.Core"]
    wcoreAgent["Agent.cs"]
    wcoreAnalyzer["Analyzer.cs"]
    wcoreAnnotation["Annotation.cs"]
    wcoreAssistants["Assistants.cs"]
    wcoreChatGPTPlan["ChatGPTPlan.cs"]
    wcoreCodexClient["CodexClient.cs"]
    wcoreGeometry["Geometry.cs"]
    wcoreHandoff["Handoff.cs"]
    wcoreImages["Images.cs"]
    wcoreLLM["LLM.cs"]
    wcoreLibrary["Library.cs"]
    wcoreNoteAnswer["NoteAnswer.cs"]
    wcoreScrollStitcher["ScrollStitcher.cs"]
    wcoreStorage["Storage.cs"]
    wcoreUIRegionDetector["UIRegionDetector.cs"]
    end
    winAppController --> wcoreAnalyzer
    winAppController --> wcoreAnnotation
    winAppController --> wcoreAssistants
    winAppController --> wcoreImages
    winAppController --> wcoreLLM
    winAppController --> wcoreLibrary
    winAppController --> wcoreStorage
    winAppSettings --> wcoreChatGPTPlan
    winAppSettings --> wcoreCodexClient
    winAppSettings --> wcoreLLM
    winAppSettings --> wcoreStorage
    winCanvasView --> wcoreAnnotation
    winCanvasView --> wcoreGeometry
    winEditorModel --> wcoreAgent
    winEditorModel --> wcoreAnalyzer
    winEditorModel --> wcoreAnnotation
    winEditorModel --> wcoreAssistants
    winEditorModel --> wcoreHandoff
    winEditorModel --> wcoreImages
    winEditorModel --> wcoreLLM
    winEditorModel --> wcoreLibrary
    winImaging --> wcoreAnalyzer
    winImaging --> wcoreAnnotation
    winImaging --> wcoreImages
    winLibraryModel --> wcoreAssistants
    winLibraryModel --> wcoreImages
    winLibraryModel --> wcoreLLM
    winLibraryModel --> wcoreLibrary
    winMainWindow --> wcoreAnnotation
    winMainWindow --> wcoreLibrary
    winProgram --> wcoreAnnotation
    winProgram --> wcoreImages
    winRendering --> wcoreAnnotation
    winRendering --> wcoreImages
    winScreenCapture --> wcoreImages
    winScrollCaptureSession --> wcoreImages
    winScrollCaptureSession --> wcoreScrollStitcher
    winSelectionOverlay --> wcoreImages
    winSelectionOverlay --> wcoreUIRegionDetector
    winSettingsWindow --> wcoreChatGPTPlan
    winSettingsWindow --> wcoreLLM
    winSettingsWindow --> wcoreLibrary
    winUi --> wcoreAnnotation
    winUi --> wcoreNoteAnswer
```

## Flow 1: capture, shortcut to editor

This follows **Ctrl+Shift+1** (area or window mode). Full screen and all screens skip the overlay and call `Finish` directly (`AppController.cs:103-104`). As on macOS, the capture is on disk before the editor opens, and OCR naming and AI tags arrive later from a background task.

```mermaid
sequenceDiagram
    actor user as User
    participant hotKeys as HotKeyCenter
    participant controller as AppController
    participant screen as ScreenCapture
    participant overlay as SelectionOverlay
    participant store as LibraryStore
    participant workspace as Workspace
    participant editor as EditorModel
    participant bg as PostProcess Task.Run

    user->>hotKeys: Ctrl+Shift+1
    hotKeys->>controller: WM_HOTKEY handler, Capture(Area)
    alt a scrolling session is running
        controller-->>user: ignored (Ctrl+Shift+5 would finish it)
    else capturing already
        controller-->>user: return
    end
    controller->>screen: MonitorUnderCursor, ForegroundAppName, VisibleWindows
    controller->>screen: CaptureMonitor for every display (Task.Run)
    screen-->>controller: frozen PixelImage per display
    controller->>overlay: new SelectionOverlay per display, Present (mouse display gets focus)
    user->>overlay: drag, click a window or panel, or a key
    overlay->>controller: OnSelection(result)
    controller->>overlay: Dismiss all
    alt Region
        controller->>controller: frozen.Crop(rect)
    else Window in window mode
        controller->>screen: CaptureWindow (PrintWindow)
        Note over controller,screen: null when blank, then crop the frozen image
    else Scrolling
        controller->>controller: StartScrolling (Flow 2)
    else Cancelled
        controller-->>user: capturing = false
    end
    controller->>store: Create(image, name, app) (Task.Run)
    store-->>controller: CaptureMeta (original.png, thumb.png, meta.json written)
    controller->>controller: LibraryChanged, copy to clipboard if on
    controller->>workspace: Open(meta, image) and ShowMain
    workspace->>editor: new EditorModel (starts analysis)
    controller->>bg: PostProcess(meta, image)
    bg->>bg: Analyzer.Analyze(faces false), SuggestedName, optional AI name and tags
    bg->>store: WriteMeta on the UI thread, keeping user edits
```

| Step | Source |
|---|---|
| Hotkey dispatch | `HotKeys.cs:36-44`, registration `AppController.cs:47-55` |
| Guards | `AppController.cs:95-97` |
| Freeze and overlays | `AppController.cs:100-117` |
| Smart selection | `SelectionOverlay.cs:176-193` (`UIRegionDetector.Detect`, cached per window handle) |
| Result handling | `AppController.cs:127-163` |
| Save, copy, open | `AppController.Finish`, `AppController.cs:186-215`; `Workspace.Open`, `LibraryModel.cs:190-197` |
| Background naming | `AppController.PostProcess`, `AppController.cs:218-265` |

## Flow 2: scrolling capture

```mermaid
sequenceDiagram
    participant controller as AppController
    participant session as ScrollCaptureSession
    participant screen as ScreenCapture
    participant stitcher as ScrollStitcher
    actor user as User

    controller->>session: new(region, monitor, frontWindow, completion), StartAsync
    session->>screen: CaptureRect(region) first frame
    session->>stitcher: Add(first)
    session->>session: outline and panel, excluded from capture, focus back to frontWindow
    loop about every 80 ms while running
        session->>screen: CaptureRect(region)
        session->>stitcher: Add(frame) (Task.Run)
        stitcher-->>session: Step (added, unchanged, lostTrack, full)
    end
    alt Done or Ctrl+Shift+5
        user->>session: Finish
        session->>stitcher: MakeImage
        session-->>controller: completion(image), then Finish as in Flow 1
    else Cancel
        user->>session: Cancel
        session-->>controller: completion(null)
    end
```

Source: `AppController.StartScrolling`, `AppController.cs:165-184`; `ScrollCaptureSession.cs:34-86`; exclusion from capture with `SetWindowDisplayAffinity`, `ScrollCaptureSession.cs:109-118`. `ScrollStitcher` is shared core code (`windows/src/Pinpoint.Core/ScrollStitcher.cs`).

## Flow 3: agent edit uses the shared loop

The agent is shared logic. The Windows editor only gathers the state and applies the result; the tool loop, the tools and the provider clients are all in the core. The loop is the same as in [`flows.md`](flows.md) section 3.

```mermaid
sequenceDiagram
    participant editor as EditorModel.RunAgent
    participant vision as WindowsVision
    participant agent as EditAgent
    participant llm as ILLMClient
    participant toolbox as AgentToolbox

    editor->>editor: AppSettings.MakeClient
    opt analysis not ready
        editor->>vision: Analyzer.Analyze(vision, image) (Task.Run)
    end
    editor->>agent: RunAsync(instruction, image, analysis, AgentState, color, onEvent)
    loop up to 12 steps
        agent->>llm: SendAsync(system, messages, tools)
        llm-->>agent: text and tool calls
        agent->>toolbox: execute each call
        toolbox-->>agent: results (progress lines go to the Assistant log)
    end
    agent-->>editor: (state, reply)
    editor->>editor: one Checkpoint if markup or crop changed, then name and tags
```

Source: `windows/src/Pinpoint.App/EditorModel.cs:484-518`; `windows/src/Pinpoint.Core/Agent.cs:15` (`AgentToolbox`), `222-227` (`EditAgent.RunAsync`).

## How it was derived

The edges came from a script modelled on the one in [`README.md`](README.md), adapted for C#: it strips comments and string literals from every file in `windows/src/*/*.cs`, collects names declared with `class`, `record`, `struct`, `enum` or `interface` (with C# modifiers), and reports which other files use each name with word-boundary matching. It found 142 edges: 40 inside the core, 51 inside the app and 51 from the app to the core, and none from the core to the app. The diagrams above draw the subsets described in each section. Every edge backed by a single symbol was checked for a use that is not a member access; one symbol was dropped from the ledger because it only appears as `Handoff.Markdown` (the edge stays through `Assistants`). Geometry `record struct`s were not matched by the declaration pattern, which is why they have no edges.

The Mermaid was not rendered or parsed: no local Mermaid CLI is installed, and nothing was sent to a remote renderer. Snapshot: branch `dev`, commit `95c1534`, with uncommitted edits to `windows/Directory.Build.props` and `windows/src/Pinpoint.Core/ChatGPTPlan.cs` in the working tree.

## Edge ledger

### Pinpoint.App to Pinpoint.App (41 drawn)

| From | To | Symbols |
|---|---|---|
| `AppController.cs` | `AppSettings.cs` | `AppSettings` |
| `AppController.cs` | `EditorModel.cs` | `EditorModel` |
| `AppController.cs` | `HotKeys.cs` | `HotKeyCenter` |
| `AppController.cs` | `Imaging.cs` | `Bitmaps`, `WindowsVision` |
| `AppController.cs` | `LibraryModel.cs` | `Workspace` |
| `AppController.cs` | `MainWindow.cs` | `MainWindow` |
| `AppController.cs` | `ScreenCapture.cs` | `MonitorInfo`, `ScreenCapture` |
| `AppController.cs` | `ScrollCaptureSession.cs` | `ScrollCaptureSession` |
| `AppController.cs` | `SelectionOverlay.cs` | `SelectionOverlay`, `SelectionResult` |
| `AppController.cs` | `SettingsWindow.cs` | `SettingsWindow` |
| `CanvasView.cs` | `AppSettings.cs` | `AppSettings` |
| `CanvasView.cs` | `EditorModel.cs` | `EditorModel`, `Tool` |
| `CanvasView.cs` | `Rendering.cs` | `AnnotationRenderer` |
| `EditorModel.cs` | `AppController.cs` | `AppController` |
| `EditorModel.cs` | `AppSettings.cs` | `AppSettings` |
| `EditorModel.cs` | `Imaging.cs` | `Bitmaps`, `WindowsVision` |
| `EditorModel.cs` | `Rendering.cs` | `AnnotationRenderer`, `QuickStyle` |
| `LibraryModel.cs` | `AppController.cs` | `AppController` |
| `LibraryModel.cs` | `AppSettings.cs` | `AppSettings` |
| `LibraryModel.cs` | `EditorModel.cs` | `EditorModel` |
| `LibraryModel.cs` | `Imaging.cs` | `Bitmaps` |
| `MainWindow.cs` | `AppController.cs` | `AppController`, `CaptureMode` |
| `MainWindow.cs` | `AppSettings.cs` | `AppSettings` |
| `MainWindow.cs` | `CanvasView.cs` | `CanvasHost`, `CanvasView` |
| `MainWindow.cs` | `EditorModel.cs` | `EditorModel`, `LogEntry`, `LogRole`, `Tool` |
| `MainWindow.cs` | `LibraryModel.cs` | `LibraryModel`, `Workspace` |
| `MainWindow.cs` | `Rendering.cs` | `QuickStyle` |
| `Program.cs` | `AppController.cs` | `AppController` |
| `Program.cs` | `Imaging.cs` | `WicCodec`, `WpfTextMeasurer` |
| `Rendering.cs` | `Imaging.cs` | `Bitmaps` |
| `ScrollCaptureSession.cs` | `ScreenCapture.cs` | `MonitorInfo`, `ScreenCapture` |
| `SelectionOverlay.cs` | `Imaging.cs` | `Bitmaps` |
| `SelectionOverlay.cs` | `ScreenCapture.cs` | `MonitorInfo`, `WindowInfo` |
| `SettingsWindow.cs` | `AppController.cs` | `AppController` |
| `SettingsWindow.cs` | `AppSettings.cs` | `AppSettings` |
| `SettingsWindow.cs` | `ScreenCapture.cs` | `ScreenCapture` |
| `SettingsWindow.cs` | `SpeechDictation.cs` | `ExternalDictation` |
| `SpeechDictation.cs` | `AppSettings.cs` | `AppSettings` |
| `Ui.cs` | `EditorModel.cs` | `EditorModel` |
| `Ui.cs` | `Rendering.cs` | `AnnotationRenderer` |
| `Ui.cs` | `SpeechDictation.cs` | `ExternalDictation`, `SpeechDictation` |

### Pinpoint.App to Pinpoint.Core (44 drawn)

| From | To | Symbols |
|---|---|---|
| `AppController.cs` | `Analyzer.cs` | `Analysis`, `Analyzer` |
| `AppController.cs` | `Annotation.cs` | `AnnotationKind` |
| `AppController.cs` | `Assistants.cs` | `Assistants` |
| `AppController.cs` | `Images.cs` | `ImageFiles`, `PixelImage` |
| `AppController.cs` | `LLM.cs` | `ILLMClient`, `LLMException` |
| `AppController.cs` | `Library.cs` | `CaptureMeta`, `LibraryStore` |
| `AppController.cs` | `Storage.cs` | `AppPaths` |
| `AppSettings.cs` | `ChatGPTPlan.cs` | `ChatGPTAccount`, `ChatGPTPlanClient`, `ModelPicker` |
| `AppSettings.cs` | `CodexClient.cs` | `CodexClient` |
| `AppSettings.cs` | `LLM.cs` | `ILLMClient`, `LLMException`, `ProviderKind`, `ProviderSettings` |
| `AppSettings.cs` | `Storage.cs` | `ISecretStore`, `KeyValueStore`, `SecretStore` |
| `CanvasView.cs` | `Annotation.cs` | `Annotation`, `AnnotationKind` |
| `CanvasView.cs` | `Geometry.cs` | `GeometryMath` |
| `EditorModel.cs` | `Agent.cs` | `AgentState`, `EditAgent` |
| `EditorModel.cs` | `Analyzer.cs` | `Analysis`, `Analyzer` |
| `EditorModel.cs` | `Annotation.cs` | `Annotation`, `AnnotationKind`, `Notes` |
| `EditorModel.cs` | `Assistants.cs` | `Assistants` |
| `EditorModel.cs` | `Handoff.cs` | `Handoff` |
| `EditorModel.cs` | `Images.cs` | `AtomicFile`, `ImageFiles`, `PixelImage` |
| `EditorModel.cs` | `LLM.cs` | `ILLMClient`, `LLMException` |
| `EditorModel.cs` | `Library.cs` | `CaptureMeta`, `LibraryStore` |
| `Imaging.cs` | `Analyzer.cs` | `IVisionEngine`, `OcrWord`, `RecognizedLine` |
| `Imaging.cs` | `Annotation.cs` | `ITextMeasurer` |
| `Imaging.cs` | `Images.cs` | `IImageCodec`, `ImageFiles`, `PixelImage` |
| `LibraryModel.cs` | `Assistants.cs` | `Assistants`, `GuideBuilder`, `GuideStep` |
| `LibraryModel.cs` | `Images.cs` | `PixelImage` |
| `LibraryModel.cs` | `LLM.cs` | `ILLMClient`, `LLMException` |
| `LibraryModel.cs` | `Library.cs` | `CaptureMeta`, `LibraryStore` |
| `MainWindow.cs` | `Annotation.cs` | `AnnotationKind`, `Notes` |
| `MainWindow.cs` | `Library.cs` | `CaptureMeta` |
| `Program.cs` | `Annotation.cs` | `TextMetrics` |
| `Program.cs` | `Images.cs` | `ImageFiles` |
| `Rendering.cs` | `Annotation.cs` | `Annotation`, `AnnotationKind`, `Notes` |
| `Rendering.cs` | `Images.cs` | `PixelImage` |
| `ScreenCapture.cs` | `Images.cs` | `PixelImage` |
| `ScrollCaptureSession.cs` | `Images.cs` | `PixelImage` |
| `ScrollCaptureSession.cs` | `ScrollStitcher.cs` | `ScrollStitcher` |
| `SelectionOverlay.cs` | `Images.cs` | `PixelImage` |
| `SelectionOverlay.cs` | `UIRegionDetector.cs` | `UIRegionDetector` |
| `SettingsWindow.cs` | `ChatGPTPlan.cs` | `ChatGPTAccount`, `ModelPicker` |
| `SettingsWindow.cs` | `LLM.cs` | `LLMException`, `ProviderKind`, `ProviderSettings` |
| `SettingsWindow.cs` | `Library.cs` | `LibraryStore` |
| `Ui.cs` | `Annotation.cs` | `AnnotationKind` |
| `Ui.cs` | `NoteAnswer.cs` | `NoteAnswer` |

## What the graph leaves out

Edges to `Native.cs`, `Ui.cs`, `Log.cs`, `Json.cs` and the geometry types; edges inside the core (the same shape as the Swift core in [`module-graph.md`](module-graph.md), plus `Storage.cs` for settings and secrets); the tests project's file edges; the window layout code inside `MainWindow.cs` and `SettingsWindow.cs` (the app builds its UI in C#, with no XAML files); and run-time behaviour that was not traced, such as the settings window and dictation.
