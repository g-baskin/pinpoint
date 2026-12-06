# Windows Graph: Projects, Files and Main Flows

> Category: Code Graph | Version: 1.0 | Date: December 2026 | Status: Active

For contributors working on the Windows app in `windows/`: which C# project and file leans on which, where the Windows-only pieces plug into the shared core, and how a capture or a screen recording travels from shortcut to library.

**Related:**
- [`module-graph.md`](module-graph.md)
- [`flows.md`](flows.md)
- [`type-graph.md`](type-graph.md)
- [`README.md`](README.md)
- [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md)
- [`../storage/library-and-handoff.md`](../storage/library-and-handoff.md)
- [`../system/system-overview.md`](../system/system-overview.md)
- [`../../../../windows/README.md`](../../../../windows/README.md)

---

## Why this exists

The Windows app is a port, not a wrapper: `windows/src/Pinpoint.Core` re-implements `Sources/PinpointCore` in C#, and `windows/src/Pinpoint.App` re-implements the macOS app target in WPF. The macOS graphs in this folder describe the Swift files only. This page gives the same view for the C# files, using the same rules: an arrow `A --> B` means "a file in A names a type declared in B", a compile-time reference rather than a call order. The sequence diagrams show what happens at run time, read from the source; the app was not run on Windows.

## Project level

`windows/Pinpoint.Windows.sln` holds four projects. The app and the core tests reference the core; only the UI tests reference the app.

```mermaid
flowchart TD
    appProject["Pinpoint.App (WinExe, net8.0-windows10.0.19041.0, WPF)"]
    coreProject["Pinpoint.Core (net8.0)"]
    testProject["Pinpoint.Core.Tests (xUnit)"]
    appTestProject["Pinpoint.App.Tests (xUnit, WPF, runs on Windows only)"]
    appProject --> coreProject
    testProject --> coreProject
    appTestProject --> appProject
```

Source: `windows/src/Pinpoint.App/Pinpoint.App.csproj` (the `ProjectReference` to the core) and `windows/src/Pinpoint.Core/Pinpoint.Core.csproj` (plain `net8.0`, no Windows target, `InternalsVisibleTo` the tests). The app is `InternalsVisibleTo` `Pinpoint.App.Tests` (`windows/tests/Pinpoint.App.Tests/Pinpoint.App.Tests.csproj`), whose UI smoke tests only run on Windows; `windows/scripts/check.sh` builds them elsewhere and the `windows` GitHub Actions workflow runs them. The core-to-app rule holds: the derivation below found 0 edges from a core file to an app file.

Screen recording brought the app its only NuGet packages: `NAudio.Wasapi` for system audio and the microphone, `Vortice.Direct3D11` and `Vortice.MediaFoundation` for the GPU and the encoder, and `Whisper.net` with `Whisper.net.Runtime` for transcripts (`Pinpoint.App.csproj:26-30`). The core still has none, so its recording code (`Recording.cs`, `RecordingHandoff.cs`, `AudioMix.cs`, `TranscriptModel.cs`) is plain C# the tests can run anywhere.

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
    visionEngine["IVisionEngine passed to Analyzer.Analyze and AnalyzeForPublication"]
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
| `IImageCodec` | `windows/src/Pinpoint.Core/Images.cs:150` | `WicCodec` (Windows Imaging Component), `windows/src/Pinpoint.App/Imaging.cs:77` | `Program.cs:24` |
| `ITextMeasurer` | `windows/src/Pinpoint.Core/Annotation.cs:58` | `WpfTextMeasurer`, `Imaging.cs:105` | `Program.cs:25` |
| `IVisionEngine` | `windows/src/Pinpoint.Core/Analyzer.cs:17-22` | `WindowsVision` (Windows OCR and face detection), `Imaging.cs:119-162` | `AppController.Vision`, `AppController.cs:20` |
| `ISecretStore` | `windows/src/Pinpoint.Core/Storage.cs:66` | `DpapiSecretStore`, in the core itself, `Storage.cs:100` | `SecretStore.Default`, `Storage.cs:77-78` (memory store off Windows) |

Unlike macOS, the annotation renderer is in the app (`AnnotationRenderer`, `windows/src/Pinpoint.App/Rendering.cs:14`), because it draws with WPF. Recording adds no interface: the capture, encoding and Whisper code lives in the app and calls the core's pure helpers (`RecordingGeometry`, `AudioMixer`, `RecordingHandoff`, `ModelDownload`) directly.

## Inside Pinpoint.App

Twenty-four files and 66 edges, leaving out edges to the helpers `Native.cs` (Win32 declarations) and `Ui.cs` (control factories), which most files use, and the shared `Observable` base class in `EditorModel.cs`. `AppController.cs` is the hub, like `AppDelegate.swift`; `EditorModel.cs`, `LibraryModel.cs`, `MainWindow.cs`, `SettingsWindow.cs`, `RecordingHandoffBuilder.cs` and `WhisperModel.cs` reach back to it through `AppController.Shared` or its static members.

`AppController` is a `partial` class split across six files, drawn as the single `AppController.cs` node here and in the ledger: `AppController.cs` (fields, constructor, `Start`, tray menu, quit and helpers), `AppController.Capture.cs` (`Capture`, `OnSelection`, `StartScrolling`, `Finish`), `AppController.Publishing.cs` (`PublishStill`, `NotifyRedactionReview`, `PostProcess`, `OpenImage`), `AppController.Recording.cs` (`StartRecording`, `RecordingImported`, `OpenInDefaultApp` and the recording tray UI), `AppController.Windows.cs` (`ShowMain`, `ShowLibrary`, `ShowSettings`) and `AppController.Updates.cs` (`StartUpdateChecks`, `CheckForUpdates`, `OpenReleasePage`). The split moved code without changing behaviour, so the edges are unchanged.

The recording files form a second cluster beside the screenshot one. `RecordingController.cs` owns a recording and leans on `ScreenRecorder.cs` (the capture, the GPU and `Mp4Writer`), `RecordingOutline.cs`, `Countdown.cs` and `VideoFile.cs`; `RecordingHandoffBuilder.cs` builds the handoff with `VideoFile.cs` and `WhisperModel.cs`. `ScreenRecorder.cs` is also used for stills: `ScreenCapture.cs` calls its `PointerShot` when screenshots should show the pointer, and `AppController.cs` and `RecordingOutline.cs` pass its `RecordTarget` around.

```mermaid
flowchart TD
    subgraph winAppGroup["Pinpoint.App"]
    winAppController["AppController.cs + 5 partials"]
    winAppSettings["AppSettings.cs"]
    winCanvasView["CanvasView.cs"]
    winCountdown["Countdown.cs"]
    winEditorModel["EditorModel.cs"]
    winHotKeys["HotKeys.cs"]
    winImaging["Imaging.cs"]
    winLibraryModel["LibraryModel.cs"]
    winMainWindow["MainWindow.cs"]
    winProgram["Program.cs"]
    winRecordingController["RecordingController.cs"]
    winRecordingHandoffBuilder["RecordingHandoffBuilder.cs"]
    winRecordingOutline["RecordingOutline.cs"]
    winRendering["Rendering.cs"]
    winScreenCapture["ScreenCapture.cs"]
    winScreenRecorder["ScreenRecorder.cs"]
    winScrollCaptureSession["ScrollCaptureSession.cs"]
    winSelectionOverlay["SelectionOverlay.cs"]
    winSettingsWindow["SettingsWindow.cs"]
    winSpeechDictation["SpeechDictation.cs"]
    winUi["Ui.cs"]
    winVideoFile["VideoFile.cs"]
    winWhisperModel["WhisperModel.cs"]
    winWindowsIntegration["WindowsIntegration.cs"]
    end
    winAppController --> winAppSettings
    winAppController --> winCountdown
    winAppController --> winEditorModel
    winAppController --> winHotKeys
    winAppController --> winImaging
    winAppController --> winLibraryModel
    winAppController --> winMainWindow
    winAppController --> winRecordingController
    winAppController --> winRecordingHandoffBuilder
    winAppController --> winScreenCapture
    winAppController --> winScreenRecorder
    winAppController --> winScrollCaptureSession
    winAppController --> winSelectionOverlay
    winAppController --> winSettingsWindow
    winAppController --> winWindowsIntegration
    winCanvasView --> winAppSettings
    winCanvasView --> winEditorModel
    winCanvasView --> winRendering
    winCountdown --> winScreenCapture
    winEditorModel --> winAppController
    winEditorModel --> winAppSettings
    winEditorModel --> winImaging
    winEditorModel --> winRendering
    winLibraryModel --> winAppController
    winLibraryModel --> winAppSettings
    winLibraryModel --> winEditorModel
    winLibraryModel --> winImaging
    winLibraryModel --> winRecordingHandoffBuilder
    winMainWindow --> winAppController
    winMainWindow --> winAppSettings
    winMainWindow --> winCanvasView
    winMainWindow --> winEditorModel
    winMainWindow --> winLibraryModel
    winMainWindow --> winRendering
    winProgram --> winAppController
    winProgram --> winImaging
    winRecordingController --> winAppSettings
    winRecordingController --> winCountdown
    winRecordingController --> winRecordingOutline
    winRecordingController --> winScreenRecorder
    winRecordingController --> winVideoFile
    winRecordingHandoffBuilder --> winAppController
    winRecordingHandoffBuilder --> winImaging
    winRecordingHandoffBuilder --> winVideoFile
    winRecordingHandoffBuilder --> winWhisperModel
    winRecordingOutline --> winScreenRecorder
    winRendering --> winImaging
    winScreenCapture --> winAppSettings
    winScreenCapture --> winScreenRecorder
    winScreenRecorder --> winScreenCapture
    winScreenRecorder --> winVideoFile
    winScrollCaptureSession --> winScreenCapture
    winSelectionOverlay --> winImaging
    winSelectionOverlay --> winScreenCapture
    winSettingsWindow --> winAppController
    winSettingsWindow --> winAppSettings
    winSettingsWindow --> winScreenCapture
    winSettingsWindow --> winSpeechDictation
    winSettingsWindow --> winWhisperModel
    winSettingsWindow --> winWindowsIntegration
    winSpeechDictation --> winAppSettings
    winUi --> winEditorModel
    winUi --> winRendering
    winUi --> winSpeechDictation
    winWhisperModel --> winAppController
    winWhisperModel --> winAppSettings
```

## Pinpoint.App to Pinpoint.Core

Sixty-six edges from the app into the core, leaving out `Log.cs` (`PinpointLog`, used by most files) and `Json.cs` (JSON helpers). The geometry types (`PointD`, `SizeD`, `RectD`, `windows/src/Pinpoint.Core/Geometry.cs`) are `record struct`s used almost everywhere and are not drawn. `EditorModel.cs` is again the widest consumer, and `Imaging.cs` is where the Windows adapters meet the core's interfaces. On the recording side, `RecordingHandoffBuilder.cs` is the widest consumer: it reads `RecordingHandoff.cs` for the handoff rules, `AudioMix.cs` to normalise speech audio and `Library.cs` to find the capture.

```mermaid
flowchart LR
    subgraph winAppGroup["Pinpoint.App"]
    winAppController["AppController.cs + 5 partials"]
    winAppSettings["AppSettings.cs"]
    winCanvasView["CanvasView.cs"]
    winEditorModel["EditorModel.cs"]
    winImaging["Imaging.cs"]
    winLibraryModel["LibraryModel.cs"]
    winMainWindow["MainWindow.cs"]
    winProgram["Program.cs"]
    winRecordingController["RecordingController.cs"]
    winRecordingHandoffBuilder["RecordingHandoffBuilder.cs"]
    winRecordingOutline["RecordingOutline.cs"]
    winRendering["Rendering.cs"]
    winScreenCapture["ScreenCapture.cs"]
    winScreenRecorder["ScreenRecorder.cs"]
    winScrollCaptureSession["ScrollCaptureSession.cs"]
    winSelectionOverlay["SelectionOverlay.cs"]
    winSettingsWindow["SettingsWindow.cs"]
    winUi["Ui.cs"]
    winVideoFile["VideoFile.cs"]
    winWhisperModel["WhisperModel.cs"]
    end
    subgraph winCoreGroup["Pinpoint.Core"]
    wcoreAgent["Agent.cs"]
    wcoreAnalyzer["Analyzer.cs"]
    wcoreAnnotation["Annotation.cs"]
    wcoreAssistants["Assistants.cs"]
    wcoreAudioMix["AudioMix.cs"]
    wcoreChatGPTPlan["ChatGPTPlan.cs"]
    wcoreCodexClient["CodexClient.cs"]
    wcoreGeometry["Geometry.cs"]
    wcoreHandoff["Handoff.cs"]
    wcoreImages["Images.cs"]
    wcoreLLM["LLM.cs"]
    wcoreLibrary["Library.cs"]
    wcoreNoteAnswer["NoteAnswer.cs"]
    wcoreRecording["Recording.cs"]
    wcoreRecordingHandoff["RecordingHandoff.cs"]
    wcoreScrollStitcher["ScrollStitcher.cs"]
    wcoreStillPublication["StillCapturePublication.cs"]
    wcoreStorage["Storage.cs"]
    wcoreTranscriptModel["TranscriptModel.cs"]
    wcoreUIRegionDetector["UIRegionDetector.cs"]
    wcoreUpdateCheck["UpdateCheck.cs"]
    end
    winAppController --> wcoreAnalyzer
    winAppController --> wcoreAssistants
    winAppController --> wcoreImages
    winAppController --> wcoreLLM
    winAppController --> wcoreLibrary
    winAppController --> wcoreRecording
    winAppController --> wcoreStillPublication
    winAppController --> wcoreStorage
    winAppController --> wcoreUpdateCheck
    winAppSettings --> wcoreChatGPTPlan
    winAppSettings --> wcoreCodexClient
    winAppSettings --> wcoreLLM
    winAppSettings --> wcoreRecording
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
    winLibraryModel --> wcoreStorage
    winMainWindow --> wcoreAnnotation
    winMainWindow --> wcoreLibrary
    winProgram --> wcoreAnnotation
    winProgram --> wcoreImages
    winRecordingController --> wcoreImages
    winRecordingController --> wcoreLibrary
    winRecordingController --> wcoreRecording
    winRecordingHandoffBuilder --> wcoreAudioMix
    winRecordingHandoffBuilder --> wcoreImages
    winRecordingHandoffBuilder --> wcoreLibrary
    winRecordingHandoffBuilder --> wcoreRecordingHandoff
    winRecordingOutline --> wcoreRecording
    winRecordingOutline --> wcoreRecordingHandoff
    winRendering --> wcoreAnnotation
    winRendering --> wcoreImages
    winScreenCapture --> wcoreImages
    winScreenRecorder --> wcoreAudioMix
    winScreenRecorder --> wcoreImages
    winScreenRecorder --> wcoreRecording
    winScrollCaptureSession --> wcoreImages
    winScrollCaptureSession --> wcoreScrollStitcher
    winSelectionOverlay --> wcoreImages
    winSelectionOverlay --> wcoreRecording
    winSelectionOverlay --> wcoreUIRegionDetector
    winSettingsWindow --> wcoreChatGPTPlan
    winSettingsWindow --> wcoreLLM
    winSettingsWindow --> wcoreLibrary
    winSettingsWindow --> wcoreRecording
    winUi --> wcoreAnnotation
    winUi --> wcoreNoteAnswer
    winVideoFile --> wcoreAudioMix
    winVideoFile --> wcoreImages
    winWhisperModel --> wcoreStorage
    winWhisperModel --> wcoreTranscriptModel
```

## Flow 1: capture, shortcut to editor

This follows **Ctrl+Shift+1** (area or window mode). Full screen and all screens skip the overlay and call `Finish` directly (`AppController.Capture.cs:37-38`). Successful stills enter the [publication flow](#still-publication); cancelled picks or capture failures do not. A running recording does not block screenshots.

```mermaid
sequenceDiagram
    actor user as User
    participant hotKeys as HotKeyCenter
    participant controller as AppController
    participant screen as ScreenCapture
    participant overlay as SelectionOverlay

    user->>hotKeys: Ctrl+Shift+1
    hotKeys->>controller: WM_HOTKEY handler, Capture(Area)
    alt a countdown is running
        controller-->>user: countdown cancelled, return
    else a scrolling session is running
        controller-->>user: ignored (Ctrl+Shift+5 would finish it)
    else capturing already
        controller-->>user: return
    end
    Note right of controller: Remaining steps assume the guards allow a new capture
    controller->>screen: MonitorUnderCursor and ForegroundAppName
    opt capture delay above zero
        controller->>controller: await Countdown.Run on the display under the mouse; return if cancelled
    end
    controller->>screen: VisibleWindows, then Screenshot for every display (Task.Run)
    screen-->>controller: frozen PixelImage per display
    controller->>overlay: new SelectionOverlay per display, Present (mouse display gets focus)
    user->>overlay: drag, click a window or panel, or a key
    overlay->>controller: OnSelection(result)
    controller->>overlay: Dismiss all
    alt Region
        controller->>controller: frozen.Crop(rect)
    else Window
        opt window mode
            controller->>screen: CaptureWindow (PrintWindow)
        end
        controller->>controller: use window image or crop the frozen image
    else AllScreens
        controller->>screen: ScreenshotAll after overlays close
    else Scrolling
        controller->>controller: StartScrolling (Flow 2)
    else Cancelled
        controller-->>user: capturing = false
    end
    opt a still image was obtained
        controller->>controller: await Finish(image, app), see Still publication
    end
```

| Step | Source |
|---|---|
| Hotkey dispatch | `HotKeys.cs:36-44`, registration `AppController.cs:66-76` |
| Guards | `AppController.Capture.cs:17-27` |
| Delay, freeze and overlays | `AppController.Capture.cs:30-54`; `Screenshot` and `ScreenshotAll` draw the pointer through `PointerShot` when "Show the pointer in screenshots" is on (`ScreenCapture.cs:55-81`) |
| Smart selection | `SelectionOverlay.cs:194-195` (`UIRegionDetector.Detect`, cached per window handle) |
| Result handling | `AppController.OnSelection`, `AppController.Capture.cs:64-117` |

### Still publication

`Finish` awaits `PublishStill` for each completed still, including stitched captures. `OpenImage` awaits the same method for each readable import, with copy always false. The worker prepares the result and attempts the Library writes; the controller awaits that result before it can touch the clipboard.

```mermaid
flowchart TD
    capture["Finish: screenshot settings"] --> prepare
    imported["OpenImage: protection and custom terms, copy false"] --> prepare
    prepare["StillCapturePublication.Prepare in Task.Run"] --> protect{"Protection on?"}
    protect -->|no| original["Use source image as publication candidate"]
    protect -->|yes| scan["AnalyzeForPublication: require face detection support; scan locally with custom terms and keep overlap detections; validate and flatten opaque masks"]
    scan -->|valid render| ready["Use flattened image as publication candidate"]
    scan -->|scan or render blocked| blocked["No publication candidate"]
    original --> create
    ready --> create
    blocked --> create
    create["Create Library entry from original"] -->|throws| error["Report create error; no copy or naming for this item"]
    create -->|returns| saveNeeded{"Protected and valid render?"}
    saveNeeded -->|yes| save["Save editable masks and flattened preview"]
    saveNeeded -->|no| copyGate
    save -->|failed| finishPublish
    save -->|saved| copyGate
    copyGate{"Copy requested and candidate available?"} -->|yes| adapter["Bitmaps.CopyToClipboard: prepare bitmap and PNG, then set clipboard"]
    copyGate -->|no| finishPublish
    adapter -->|success| finishPublish
    adapter -->|failure| log["Log error; never fall back to the original"] --> finishPublish
    finishPublish["Notify Library and schedule PostProcess"] --> review{"Protected scan, save or requested copy blocked?"}
    review -->|yes| open["Open saved capture for review, even with auto-open off"]
    review -->|no| normal["Open only if requested, or if importing"]
```

When `FaceDetector.IsSupported` is false, `WindowsVision.FaceDetectionAvailable` is false. `Analyzer.AnalyzeForPublication` throws before OCR and `Prepare` returns a blocked result. With face detection available, the protected analyzer retains all OCR lines and sensitive regions, including faces, from overlapping strips. Regular `Analyzer.Analyze` still deduplicates by strip ownership, and regular `WindowsVision.DetectFaces` returns an empty list when unsupported.

An unavailable or failed scan, no readable text or matches, invalid box or unusable render leaves no publication candidate. The protected clipboard payload has no original file reference. Encoding failure occurs before clipboard mutation; an OS write failure need not preserve the clipboard. The Windows tray notice can reopen the capture for review. Review the copied pixels even on success: OCR can miss a secret while finding another match.

`PostProcess` runs separate local OCR without faces for search and an offline name. Only unprotected items with AI naming enabled and configured can call the AI naming callback. Final metadata writes return to the UI dispatcher and preserve user name/tag edits in the open editor. Manual sharing and recording poster naming are unchanged.

| Step | Evidence |
|---|---|
| Worker, save/copy ordering, and review | `AppController.Capture.cs:149-171`, `AppController.Publishing.cs:11-42`, `windows/src/Pinpoint.Core/Library.cs:82-107` |
| Preparation, copy and AI gates | `windows/src/Pinpoint.Core/StillCapturePublication.cs:13-66` |
| Protected scan wiring and regular vs. protected overlap handling | `AppController.Publishing.cs:16-17`, `windows/src/Pinpoint.Core/Analyzer.cs:27-60` |
| Face detection capability and regular no-faces fallback | `windows/src/Pinpoint.App/Imaging.cs:124-125`, `:151-154` |
| Clipboard payload | `windows/src/Pinpoint.App/Imaging.cs:48-54` |
| Imports and batch errors | `AppController.Publishing.cs:107-140` |
| Local and optional AI naming | `AppController.Publishing.cs:45-105` |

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

Source: `AppController.StartScrolling`, `AppController.Capture.cs:119-147`; `ScrollCaptureSession.cs:34-92`; exclusion from capture with `SetWindowDisplayAffinity`, `ScrollCaptureSession.cs:122`. `ScrollStitcher` is shared core code (`windows/src/Pinpoint.Core/ScrollStitcher.cs`).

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

Source: `windows/src/Pinpoint.App/EditorModel.cs:481-515`; `windows/src/Pinpoint.Core/Agent.cs:15` (`AgentToolbox`), `227` (`EditAgent.RunAsync`).

## Flow 4: screen recording, shortcut to handoff

This follows **Ctrl+Shift+6** (Record Area or Window) from the shortcut to a saved `.mp4` with a handoff. **Ctrl+Shift+7** (Record Full Screen) skips the overlay and records the display under the mouse (`AppController.Capture.cs:33`). Pressing either record shortcut while recording stops it. Every recording, whatever ends it, is saved by `RecordingController.Finish`. The behaviour behind each step (states, audio mixing, failure handling, the transcript model) is in [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md#windows-screen-recording).

```mermaid
sequenceDiagram
    actor user as User
    participant controller as AppController
    participant overlay as SelectionOverlay
    participant rc as RecordingController
    participant recorder as ScreenRecorder
    participant writer as Mp4Writer
    participant video as VideoFile
    participant store as LibraryStore
    participant builder as RecordingHandoffBuilder

    user->>controller: Ctrl+Shift+6 (HotKeyCenter, Capture(RecordArea))
    alt recorder is Recording
        controller->>rc: Stop, then Finish below
    else recorder is busy
        controller-->>user: ignored
    end
    controller->>overlay: freeze displays with GDI, recording mode
    user->>overlay: pick, adjust (SelectionAdjust), Record or Enter
    overlay->>controller: OnSelection(Region or Window)
    controller->>rc: Record(RecordTarget, app, capture delay)
    opt delay above zero
        rc->>rc: Countdown.Run on the recorded display
    end
    rc->>recorder: new ScreenRecorder(target, RecordingOptions, temp path)
    rc->>recorder: Start (Task.Run)
    recorder->>recorder: Gpu, CaptureInterop item, RecordingGeometry.CappedPixelSize, AudioMixer inputs
    recorder->>writer: new Mp4Writer(path, width, height, audio, gpu)
    rc->>rc: new RecordingOutline (red frame, elapsed time, Stop)
    loop until Stop
        recorder->>recorder: FrameArrived, VideoScaler.Convert to NV12
        recorder->>writer: WriteVideo, at most 30 a second
        recorder->>writer: WriteAudio from the mix every 20 ms
    end
    user->>rc: Stop (outline button, tray or shortcut)
    rc->>recorder: Dispose (Task.Run): Stop writes the last audio and frame
    recorder->>writer: Finish, then Dispose closes the file
    rc->>video: Probe(path) (Task.Run)
    video-->>rc: playable, poster
    alt playable
        rc->>store: CreateRecording(path, poster, width, height, name, app) (Task.Run)
        store-->>rc: CaptureMeta (video moved in, poster as original.png)
    else not playable, or the save failed
        rc->>rc: Rescue to Videos\Pinpoint, error notice
    end
    rc->>rc: Reset to Idle, remove the temp folder
    rc->>controller: Imported(meta, poster), RecordingImported
    controller->>controller: LibraryChanged, open in the video player or notify, PostProcess with an unprotected poster
    controller->>builder: Build(id, library)
    builder->>video: ReadSpeechAudio, then WhisperModel.EnsureAsync and Whisper.net
    builder->>video: Sample and FrameAt for RecordingHandoff.PickKeyFrames
    builder->>builder: transcript.json, handoff.json, handoff.md, swap into handoff/
    builder->>controller: AppController.RaiseLibraryChanged
```

| Step | Source |
|---|---|
| Shortcuts and routing | registration `AppController.cs:74-75`; recorder guards `AppController.Capture.cs:18-22` |
| Pick to `RecordTarget` | `AppController.OnSelection`, `AppController.Capture.cs:71-84`; `RecordTarget`, `ScreenRecorder.cs:19-32`; handles from `SelectionAdjust`, `windows/src/Pinpoint.Core/Recording.cs:83-145` |
| Hand to the controller | `AppController.StartRecording`, `AppController.Recording.cs:11-14`; controller wired at `AppController.cs:45-52` |
| Countdown and start | `RecordingController.Record`, `RecordingController.cs:37-80` |
| Recorder start | `ScreenRecorder.Start`, `ScreenRecorder.cs:82-127` (`new Mp4Writer` at `:100`) |
| Frames and audio | `WriteVideo` at `ScreenRecorder.cs:203` and `220`; `WriteAudio` at `246-254`; `Mp4Writer`, `ScreenRecorder.cs:500-689` |
| Stop and close | `ScreenRecorder.Stop` and `Dispose`, `ScreenRecorder.cs:268-312` |
| Probe, save or rescue | `RecordingController.Finish`, `RecordingController.cs:125-168`; `VideoFile.Probe`, `VideoFile.cs:97-111`; `LibraryStore.CreateRecording`, `windows/src/Pinpoint.Core/Library.cs:117-146` |
| After saving | `AppController.RecordingImported`, `AppController.Recording.cs:16-24` |
| Handoff | `RecordingHandoffBuilder.Build`, `RecordingHandoffBuilder.cs:21`; rules in `windows/src/Pinpoint.Core/RecordingHandoff.cs`; model in `WhisperModel.cs` and `windows/src/Pinpoint.Core/TranscriptModel.cs` |

Two other paths reach the same save. Quitting calls `RecordingController.StopForQuit`, which waits for `Finish`. Signing out goes from `Program`'s `SessionEnding` handler through `AppController.SaveRecordingForSessionEnd` (`Program.cs:41-45`, `AppController.cs:149`) to `RecordingController.SaveForSessionEnd` (`RecordingController.cs:197`), which probes and calls `CreateRecording` on the calling thread with no dialogs and no handoff.

## How it was derived

The edges came from a script modelled on the one in [`README.md`](README.md), adapted for C#: it strips comments and string literals from every file in `windows/src/*/*.cs`, collects the top-level names declared with `class`, `record`, `struct`, `enum` or `interface` (with C# modifiers; types nested inside another type are not counted), and reports which other files use each name with word-boundary matching. Across 46 files it found 205 edges: 44 inside the core, 80 inside the app and 81 from the app to the core, and none from the core to the app. The same script run on the earlier snapshot (commit `95c1534`) gives that page's 142 edges exactly.

Every edge backed by a single symbol was checked for a use that is not a member access. Three were dropped, leaving 202 (43 inside the core, 79 inside the app, 80 from the app to the core):

| Dropped edge | Why |
|---|---|
| `RecordingHandoffBuilder.cs` to `Assistants.cs` | `Markdown` only appears as `RecordingHandoff.Markdown(...)`, not the `Markdown` class in `Assistants.cs` |
| `RecordingHandoff.cs` to `Assistants.cs` (core) | `Markdown` is the name of its own method |
| `Program.cs` to `LibraryModel.cs` | `Workspace` only appears as the property `controller.Workspace` |

So `Program.cs` gains no type edge from the recording port: its `SessionEnding` handler reaches the recorder through `AppController.SaveRecordingForSessionEnd`, a member of a type it already named. The diagrams above draw the subsets described in each section. `record struct` types such as the geometry types and `TranscriptWord` (`RecordingHandoff.cs:13`) were not matched by the declaration pattern, which is why they have no edges.

The Mermaid was not rendered or parsed: no local Mermaid CLI is installed, and nothing was sent to a remote renderer. Snapshot: branch `dev`, commit `35c0a7a`, with the Windows recording port uncommitted in the working tree (the new files listed in the ledgers are untracked, and `AppController.cs`, `AppSettings.cs`, `Imaging.cs`, `LibraryModel.cs`, `MainWindow.cs`, `Native.cs`, `Program.cs`, `ScreenCapture.cs`, `SelectionOverlay.cs`, `SettingsWindow.cs`, `Ui.cs` and `Pinpoint.Core/Library.cs` are modified).

December 2026 update: the Start menu, sign-in and update-notice change added `WindowsIntegration.cs` (app) and `UpdateCheck.cs` (core) and three edges, `AppController.cs` and `SettingsWindow.cs` to `WindowsIntegration.cs` and `AppController.cs` to `UpdateCheck.cs`. They were added by hand from the source; the script was not re-run, so the totals above describe the November snapshot. `WindowsIntegration.cs` otherwise uses only `Native.cs` and `Log.cs`, which the graph leaves out.

The still-publication refresh at `dev` `d25f4f9` plus working-tree changes replaces the app controller’s direct `AnnotationKind` edge with an edge to `StillCapturePublication`. Inside the core (not drawn here), that file names `Analysis`, `Annotation` / `AnnotationKind` / `Rgba`, and `PixelImage`. See the [still-publication trace](#still-publication) for the controller and adapter calls.

## Flow 5: launch housekeeping and the update notice

```mermaid
sequenceDiagram
    participant controller as AppController
    participant integration as WindowsIntegration
    participant settings as AppSettings
    participant check as UpdateCheck
    participant github as api.github.com
    actor user as User

    controller->>integration: Sync(StartMenuShortcut) on Task.Run
    integration->>integration: RefreshRunValue (only if a Run value exists and points elsewhere)
    integration->>integration: SyncShortcut: Create, Update, Delete (only if ours) or None
    controller->>controller: StartUpdateChecks (first tick 30 s, then every 6 h)
    loop each tick
        controller->>settings: CheckForUpdates on? LastUpdateCheck
        alt off or checked in the last 24 h
            controller-->>controller: return
        else due
            controller->>check: FetchLatestAsync
            check->>github: GET /repos/g-baskin/pinpoint/releases/latest (no credentials, 10 s)
            github-->>check: tag_name, html_url, draft, prerelease
            check-->>controller: ReleaseInfo or null (errors are logged only)
            controller->>settings: LastUpdateCheck = now
            opt newer than the running version
                controller->>controller: show "Update Available: x.y.z…" tray item
                opt not announced for this version yet
                    controller->>user: balloon, click opens the release page
                end
            end
        end
    end
```

| Step | Source |
|---|---|
| Sync at launch and on setting change | `AppController.cs:56-59`, `:85-89`; `WindowsIntegration.Sync`, `WindowsIntegration.cs:182-199` |
| Timer and check | `AppController.StartUpdateChecks` and `CheckForUpdates`, `AppController.Updates.cs:16-71` |
| Rules (due, newer, allowed page, parsing) | `windows/src/Pinpoint.Core/UpdateCheck.cs:21-64` |
| Opening the page | `AppController.OpenReleasePage`, `AppController.Updates.cs:74-82` |

## Edge ledger

### Pinpoint.App to Pinpoint.App (66 drawn)

| From | To | Symbols |
|---|---|---|
| `AppController.cs` | `AppSettings.cs` | `AppSettings` |
| `AppController.cs` | `Countdown.cs` | `Countdown` |
| `AppController.cs` | `EditorModel.cs` | `EditorModel` |
| `AppController.cs` | `HotKeys.cs` | `HotKeyCenter` |
| `AppController.cs` | `Imaging.cs` | `Bitmaps`, `WindowsVision` |
| `AppController.cs` | `LibraryModel.cs` | `Workspace` |
| `AppController.cs` | `MainWindow.cs` | `MainWindow` |
| `AppController.cs` | `RecordingController.cs` | `RecordingController` |
| `AppController.cs` | `RecordingHandoffBuilder.cs` | `RecordingHandoffBuilder` |
| `AppController.cs` | `ScreenCapture.cs` | `MonitorInfo`, `ScreenCapture` |
| `AppController.cs` | `ScreenRecorder.cs` | `RecordTarget` |
| `AppController.cs` | `ScrollCaptureSession.cs` | `ScrollCaptureSession` |
| `AppController.cs` | `SelectionOverlay.cs` | `SelectionOverlay`, `SelectionResult` |
| `AppController.cs` | `SettingsWindow.cs` | `SettingsWindow` |
| `AppController.cs` | `WindowsIntegration.cs` | `WindowsIntegration` |
| `CanvasView.cs` | `AppSettings.cs` | `AppSettings` |
| `CanvasView.cs` | `EditorModel.cs` | `EditorModel`, `Tool` |
| `CanvasView.cs` | `Rendering.cs` | `AnnotationRenderer` |
| `Countdown.cs` | `ScreenCapture.cs` | `MonitorInfo` |
| `EditorModel.cs` | `AppController.cs` | `AppController` |
| `EditorModel.cs` | `AppSettings.cs` | `AppSettings` |
| `EditorModel.cs` | `Imaging.cs` | `Bitmaps`, `WindowsVision` |
| `EditorModel.cs` | `Rendering.cs` | `AnnotationRenderer`, `QuickStyle` |
| `LibraryModel.cs` | `AppController.cs` | `AppController` |
| `LibraryModel.cs` | `AppSettings.cs` | `AppSettings` |
| `LibraryModel.cs` | `EditorModel.cs` | `EditorModel`, `Observable` |
| `LibraryModel.cs` | `Imaging.cs` | `Bitmaps` |
| `LibraryModel.cs` | `RecordingHandoffBuilder.cs` | `RecordingHandoffBuilder` |
| `MainWindow.cs` | `AppController.cs` | `AppController`, `CaptureMode` |
| `MainWindow.cs` | `AppSettings.cs` | `AppSettings` |
| `MainWindow.cs` | `CanvasView.cs` | `CanvasHost`, `CanvasView` |
| `MainWindow.cs` | `EditorModel.cs` | `EditorModel`, `LogEntry`, `LogRole`, `Tool` |
| `MainWindow.cs` | `LibraryModel.cs` | `LibraryModel`, `Workspace` |
| `MainWindow.cs` | `Rendering.cs` | `QuickStyle` |
| `Program.cs` | `AppController.cs` | `AppController` |
| `Program.cs` | `Imaging.cs` | `WicCodec`, `WpfTextMeasurer` |
| `RecordingController.cs` | `AppSettings.cs` | `AppSettings` |
| `RecordingController.cs` | `Countdown.cs` | `Countdown` |
| `RecordingController.cs` | `RecordingOutline.cs` | `RecordingOutline` |
| `RecordingController.cs` | `ScreenRecorder.cs` | `RecordTarget`, `RecordingOptions`, `ScreenRecorder` |
| `RecordingController.cs` | `VideoFile.cs` | `VideoFile` |
| `RecordingHandoffBuilder.cs` | `AppController.cs` | `AppController` |
| `RecordingHandoffBuilder.cs` | `Imaging.cs` | `Bitmaps` |
| `RecordingHandoffBuilder.cs` | `VideoFile.cs` | `VideoFile` |
| `RecordingHandoffBuilder.cs` | `WhisperModel.cs` | `WhisperModel` |
| `RecordingOutline.cs` | `ScreenRecorder.cs` | `RecordTarget` |
| `Rendering.cs` | `Imaging.cs` | `Bitmaps` |
| `ScreenCapture.cs` | `AppSettings.cs` | `AppSettings` |
| `ScreenCapture.cs` | `ScreenRecorder.cs` | `PointerShot` |
| `ScreenRecorder.cs` | `ScreenCapture.cs` | `MonitorInfo`, `WindowInfo` |
| `ScreenRecorder.cs` | `VideoFile.cs` | `Bgrx` |
| `ScrollCaptureSession.cs` | `ScreenCapture.cs` | `MonitorInfo`, `ScreenCapture` |
| `SelectionOverlay.cs` | `Imaging.cs` | `Bitmaps` |
| `SelectionOverlay.cs` | `ScreenCapture.cs` | `MonitorInfo`, `WindowInfo` |
| `SettingsWindow.cs` | `AppController.cs` | `AppController` |
| `SettingsWindow.cs` | `AppSettings.cs` | `AppSettings` |
| `SettingsWindow.cs` | `ScreenCapture.cs` | `ScreenCapture` |
| `SettingsWindow.cs` | `SpeechDictation.cs` | `ExternalDictation` |
| `SettingsWindow.cs` | `WhisperModel.cs` | `WhisperModel` |
| `SettingsWindow.cs` | `WindowsIntegration.cs` | `WindowsIntegration` |
| `SpeechDictation.cs` | `AppSettings.cs` | `AppSettings` |
| `Ui.cs` | `EditorModel.cs` | `EditorModel` |
| `Ui.cs` | `Rendering.cs` | `AnnotationRenderer` |
| `Ui.cs` | `SpeechDictation.cs` | `ExternalDictation`, `SpeechDictation` |
| `WhisperModel.cs` | `AppController.cs` | `AppController` |
| `WhisperModel.cs` | `AppSettings.cs` | `AppSettings` |

### Pinpoint.App to Pinpoint.Core (66 drawn)

| From | To | Symbols |
|---|---|---|
| `AppController.cs` | `Analyzer.cs` | `Analysis`, `Analyzer` |
| `AppController.cs` | `Assistants.cs` | `Assistants` |
| `AppController.cs` | `Images.cs` | `ImageFiles`, `PixelImage` |
| `AppController.cs` | `LLM.cs` | `ILLMClient`, `LLMException` |
| `AppController.cs` | `Library.cs` | `CaptureMeta`, `LibraryStore` |
| `AppController.cs` | `Recording.cs` | `CaptureDelay` |
| `AppController.cs` | `StillCapturePublication.cs` | `StillCapturePublication` |
| `AppController.cs` | `Storage.cs` | `AppPaths` |
| `AppController.cs` | `UpdateCheck.cs` | `ReleaseInfo`, `UpdateCheck` |
| `AppSettings.cs` | `ChatGPTPlan.cs` | `ChatGPTAccount`, `ChatGPTPlanClient`, `ModelPicker` |
| `AppSettings.cs` | `CodexClient.cs` | `CodexClient` |
| `AppSettings.cs` | `LLM.cs` | `ILLMClient`, `LLMException`, `ProviderKind`, `ProviderSettings` |
| `AppSettings.cs` | `Recording.cs` | `CaptureDelay` |
| `AppSettings.cs` | `Storage.cs` | `ISecretStore`, `KeyValueStore`, `SecretStore` |
| `CanvasView.cs` | `Annotation.cs` | `Annotation`, `AnnotationKind` |
| `CanvasView.cs` | `Geometry.cs` | `GeometryMath` |
| `EditorModel.cs` | `Agent.cs` | `AgentState`, `EditAgent` |
| `EditorModel.cs` | `Analyzer.cs` | `Analysis`, `Analyzer` |
| `EditorModel.cs` | `Annotation.cs` | `Annotation`, `AnnotationKind`, `Notes` |
| `EditorModel.cs` | `Assistants.cs` | `Assistants`, `Markdown` |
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
| `LibraryModel.cs` | `Storage.cs` | `RecycleBin` |
| `MainWindow.cs` | `Annotation.cs` | `AnnotationKind`, `Notes` |
| `MainWindow.cs` | `Library.cs` | `CaptureMeta` |
| `Program.cs` | `Annotation.cs` | `TextMetrics` |
| `Program.cs` | `Images.cs` | `ImageFiles` |
| `RecordingController.cs` | `Images.cs` | `PixelImage` |
| `RecordingController.cs` | `Library.cs` | `CaptureMeta`, `LibraryException`, `LibraryStore` |
| `RecordingController.cs` | `Recording.cs` | `RecordingGeometry` |
| `RecordingHandoffBuilder.cs` | `AudioMix.cs` | `AudioMath` |
| `RecordingHandoffBuilder.cs` | `Images.cs` | `AtomicFile` |
| `RecordingHandoffBuilder.cs` | `Library.cs` | `CaptureMeta`, `LibraryException`, `LibraryStore` |
| `RecordingHandoffBuilder.cs` | `RecordingHandoff.cs` | `FrameSample`, `HandoffRecord`, `KeyFrame`, `RecordingHandoff`, `TranscriptNotes` |
| `RecordingOutline.cs` | `Recording.cs` | `RecordingGeometry` |
| `RecordingOutline.cs` | `RecordingHandoff.cs` | `RecordingHandoff` |
| `Rendering.cs` | `Annotation.cs` | `Annotation`, `AnnotationKind`, `Notes` |
| `Rendering.cs` | `Images.cs` | `PixelImage` |
| `ScreenCapture.cs` | `Images.cs` | `PixelImage` |
| `ScreenRecorder.cs` | `AudioMix.cs` | `AudioMath`, `AudioMixer`, `LinearResampler` |
| `ScreenRecorder.cs` | `Images.cs` | `PixelImage` |
| `ScreenRecorder.cs` | `Recording.cs` | `RecordingGeometry` |
| `ScrollCaptureSession.cs` | `Images.cs` | `PixelImage` |
| `ScrollCaptureSession.cs` | `ScrollStitcher.cs` | `ScrollStitcher` |
| `SelectionOverlay.cs` | `Images.cs` | `PixelImage` |
| `SelectionOverlay.cs` | `Recording.cs` | `SelectionAdjust`, `SelectionHandle` |
| `SelectionOverlay.cs` | `UIRegionDetector.cs` | `UIRegionDetector` |
| `SettingsWindow.cs` | `ChatGPTPlan.cs` | `ChatGPTAccount`, `ModelPicker` |
| `SettingsWindow.cs` | `LLM.cs` | `LLMException`, `ProviderKind`, `ProviderSettings` |
| `SettingsWindow.cs` | `Library.cs` | `LibraryStore` |
| `SettingsWindow.cs` | `Recording.cs` | `CaptureDelay` |
| `Ui.cs` | `Annotation.cs` | `AnnotationKind` |
| `Ui.cs` | `NoteAnswer.cs` | `NoteAnswer` |
| `VideoFile.cs` | `AudioMix.cs` | `AudioMath`, `LinearResampler` |
| `VideoFile.cs` | `Images.cs` | `PixelImage` |
| `WhisperModel.cs` | `Storage.cs` | `AppPaths` |
| `WhisperModel.cs` | `TranscriptModel.cs` | `ModelDownload`, `ModelDownloadException`, `TranscriptModelInfo` |

## What the graph leaves out

Edges to `Native.cs`, `Ui.cs`, `Log.cs`, `Json.cs` and the `record struct` types; edges inside the core (the same shape as the Swift core in [`module-graph.md`](module-graph.md), plus `Storage.cs` for settings and secrets, and the recording helpers: `Library.cs` uses `RecordingGeometry` for placeholder posters, and `Recording.cs` and `RecordingHandoff.cs` use `PixelImage`); the classes inside `ScreenRecorder.cs` (`Gpu`, `VideoScaler`, `Mp4Writer`, `AudioInput`, `CaptureInterop`, `PointerShot`), which share one file node; the test projects' file edges; the window layout code inside `MainWindow.cs` and `SettingsWindow.cs` (the app builds its UI in C#, with no XAML files); and run-time behaviour that was not traced, such as the settings window, dictation and the Whisper download dialog.
