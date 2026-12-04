# Module Graph: File-Level Dependencies

> Category: Code Graph | Version: 1.0 | Date: November 2026 | Status: Active

For contributors who need to know which Swift file leans on which before moving or changing a type; covers every file in `Sources/PinpointCore/` and `Sources/Pinpoint/`.

**Related:**
- [`type-graph.md`](type-graph.md)
- [`flows.md`](flows.md)
- [`README.md`](README.md)
- [`windows-graph.md`](windows-graph.md) (the Windows app)
- [`../architecture/ADR-1-library-folder-per-capture.md`](../architecture/ADR-1-library-folder-per-capture.md)
- [`../architecture/ADR-2-stored-data-identifiers.md`](../architecture/ADR-2-stored-data-identifiers.md)

---

## Why this exists

Pinpoint is split into two Swift Package Manager targets so that the logic can be unit-tested without the app. `PinpointCore` is a library with no UI shell; `Pinpoint` is the executable that owns windows, hotkeys and capture. The rule that keeps this split useful is one-way: the app imports the core, and the core never refers to anything in the app. The graphs below show that the rule holds today and where the heavier couplings sit.

An arrow `A --> B` means "a file in A names a type, free function or static member that is declared in B". It is a compile-time reference, not a runtime call order. Edges were derived mechanically (see [`README.md`](README.md)) and each one is listed with the symbol and line that proves it in the tables at the end.

## Target level

`Package.swift` declares three targets. The executable and the test target both depend on the core; nothing depends on the executable.

```mermaid
flowchart TD
    appTarget["Pinpoint (executableTarget)"]
    coreTarget["PinpointCore (target)"]
    testTarget["PinpointCoreTests (testTarget)"]
    appTarget --> coreTarget
    testTarget --> coreTarget
```

Source: `Package.swift` lines 8-12. Seventeen of the twenty-one app files drawn here carry `import PinpointCore`; no core file imports the app module, and no core file names an app-declared type (0 core-to-app edges in the derived set).

## Inside PinpointCore

Twenty files, 31 edges. `StillCapturePublication.swift` uses the analysis and annotation types; its scan and render callbacks are supplied by the app. `Library.swift` uses `ImageFiles` for encoding and decoding, and the capture clipboard adapter in `ImageIO.swift` uses `LibraryError` for publication failures. `Annotation.swift`, `LLM.swift` and `JSONValue.swift` are the most depended-on. Two two-way couplings exist: `LLM.swift` builds `ChatGPTPlanClient` and `CodexClient` in `ProviderSettings.makeClient` (`LLM.swift:274-293`), while those clients conform to the `LLMClient` protocol declared in `LLM.swift`. `UIRegionDetector.swift`, `ScrollStitcher.swift` and `SelectionAdjust.swift` have no edges inside the core; only the app's `SelectionOverlay.swift` (`UIRegionDetector`, and `SelectionAdjust` with `SelectionHandle` for resizing and moving a recording area) and `ScrollCaptureSession.swift` use them. `Recording.swift` (the screen recording helpers `RecordingGeometry` and `CaptureDelay`) has one core caller: `Library.swift` falls back to `RecordingGeometry.placeholderPoster` when a recording has no readable frame. `RecordingHandoff.swift` (the recording handoff's transcript lines, key frame picking and markdown) has no edges inside the core either; only the app's `RecordingHandoffBuilder.swift` and `LibraryView.swift` use it. `Log.swift` (`PinpointLog`) is used by `ChatGPTPlan.swift` inside the core and by five app files.

```mermaid
flowchart TD
    subgraph pinpointCore["PinpointCore"]
    coreAgent["Agent.swift"]
    coreAnalyzer["Analyzer.swift"]
    coreAnnotation["Annotation.swift"]
    coreAssistants["Assistants.swift"]
    coreChatGPTPlan["ChatGPTPlan.swift"]
    coreCodexClient["CodexClient.swift"]
    coreHandoff["Handoff.swift"]
    coreImageIO["ImageIO.swift"]
    coreJSONValue["JSONValue.swift"]
    coreLLM["LLM.swift"]
    coreLibrary["Library.swift"]
    coreLog["Log.swift"]
    coreRecording["Recording.swift"]
    coreRecordingHandoff["RecordingHandoff.swift"]
    coreRenderer["Renderer.swift"]
    coreScrollStitcher["ScrollStitcher.swift"]
    coreSelectionAdjust["SelectionAdjust.swift"]
    coreSensitive["Sensitive.swift"]
    coreStillPublication["StillCapturePublication.swift"]
    coreUIRegionDetector["UIRegionDetector.swift"]
    end
    coreAgent --> coreAnalyzer
    coreAgent --> coreAnnotation
    coreAgent --> coreImageIO
    coreAgent --> coreJSONValue
    coreAgent --> coreLLM
    coreAgent --> coreSensitive
    coreAnalyzer --> coreAnnotation
    coreAnalyzer --> coreSensitive
    coreAssistants --> coreImageIO
    coreAssistants --> coreJSONValue
    coreAssistants --> coreLLM
    coreChatGPTPlan --> coreAssistants
    coreChatGPTPlan --> coreJSONValue
    coreChatGPTPlan --> coreLLM
    coreChatGPTPlan --> coreLog
    coreCodexClient --> coreJSONValue
    coreCodexClient --> coreLLM
    coreHandoff --> coreAnalyzer
    coreHandoff --> coreAnnotation
    coreHandoff --> coreLibrary
    coreHandoff --> coreRenderer
    coreImageIO --> coreLibrary
    coreLLM --> coreChatGPTPlan
    coreLLM --> coreCodexClient
    coreLLM --> coreJSONValue
    coreLibrary --> coreAnnotation
    coreLibrary --> coreImageIO
    coreLibrary --> coreRecording
    coreRenderer --> coreAnnotation
    coreStillPublication --> coreAnalyzer
    coreStillPublication --> coreAnnotation
```

## Inside the Pinpoint app target

Twenty-one files, 50 edges. `AppDelegate.swift` is the hub that `main.swift` starts. `AppSettings.swift` (the `AppSettings.shared` singleton) is used by eleven files. `ScreenRecorder.swift` holds `ScreenRecorder` and its `RecordingController`; it reads `AppSettings`, gets its filter and stream settings from `CaptureService`, runs the `Countdown` before a recording starts and shows a `RecordingOutline` while it runs. `RecordingOutline.swift` (the red frame and the floating Stop and elapsed-time controls) takes a `CaptureService.RecordTarget`. `AppDelegate.swift` also uses `Countdown` directly, for screenshots and to cancel a running countdown. `RecordingHandoffBuilder.swift` builds a recording's handoff for coding agents; `AppDelegate.swift` starts it after each import, `LibraryView.swift` uses it for "Copy for AI agent" and "Export Handoff Folder…", and it posts `pinpointLibraryChanged` (declared in `EditorModel.swift`) when a build ends. `LibraryView.swift` borrows the `PlayBadge` view declared in `MainWindow.swift`. Two files point back up at `AppDelegate.swift` through `AppDelegate.shared` (`EditorView.swift` and `MainWindow.swift`), and `EditorModel.swift` and `CanvasView.swift` reference each other (the model keeps a weak `canvas`, the view keeps its `model`).

```mermaid
flowchart TD
    subgraph pinpointApp["Pinpoint (app)"]
    appAppDelegate["AppDelegate.swift"]
    appAppSettings["AppSettings.swift"]
    appCanvasView["CanvasView.swift"]
    appCaptureService["CaptureService.swift"]
    appCountdown["Countdown.swift"]
    appDictationSources["DictationSources.swift"]
    appEditorModel["EditorModel.swift"]
    appEditorView["EditorView.swift"]
    appHotKeys["HotKeys.swift"]
    appLibraryView["LibraryView.swift"]
    appMainWindow["MainWindow.swift"]
    appNotePrompt["NotePrompt.swift"]
    appQuickStyles["QuickStyles.swift"]
    appRecordingHandoffBuilder["RecordingHandoffBuilder.swift"]
    appRecordingOutline["RecordingOutline.swift"]
    appScreenRecorder["ScreenRecorder.swift"]
    appScrollCaptureSession["ScrollCaptureSession.swift"]
    appSelectionOverlay["SelectionOverlay.swift"]
    appSettingsView["SettingsView.swift"]
    appSpeechDictation["SpeechDictation.swift"]
    appMain["main.swift"]
    end
    appAppDelegate --> appAppSettings
    appAppDelegate --> appCaptureService
    appAppDelegate --> appCountdown
    appAppDelegate --> appEditorModel
    appAppDelegate --> appHotKeys
    appAppDelegate --> appMainWindow
    appAppDelegate --> appRecordingHandoffBuilder
    appAppDelegate --> appScreenRecorder
    appAppDelegate --> appScrollCaptureSession
    appAppDelegate --> appSelectionOverlay
    appAppDelegate --> appSettingsView
    appAppSettings --> appDictationSources
    appCanvasView --> appAppSettings
    appCanvasView --> appEditorModel
    appCanvasView --> appNotePrompt
    appCaptureService --> appAppSettings
    appEditorModel --> appAppSettings
    appEditorModel --> appCanvasView
    appEditorModel --> appQuickStyles
    appEditorView --> appAppDelegate
    appEditorView --> appAppSettings
    appEditorView --> appEditorModel
    appLibraryView --> appAppSettings
    appLibraryView --> appEditorModel
    appLibraryView --> appMainWindow
    appLibraryView --> appRecordingHandoffBuilder
    appMainWindow --> appAppDelegate
    appMainWindow --> appAppSettings
    appMainWindow --> appCanvasView
    appMainWindow --> appEditorModel
    appMainWindow --> appEditorView
    appMainWindow --> appLibraryView
    appMainWindow --> appQuickStyles
    appNotePrompt --> appAppSettings
    appNotePrompt --> appDictationSources
    appNotePrompt --> appEditorModel
    appNotePrompt --> appSpeechDictation
    appRecordingHandoffBuilder --> appEditorModel
    appRecordingOutline --> appCaptureService
    appScreenRecorder --> appAppSettings
    appScreenRecorder --> appCaptureService
    appScreenRecorder --> appCountdown
    appScreenRecorder --> appRecordingOutline
    appScrollCaptureSession --> appCaptureService
    appSelectionOverlay --> appCaptureService
    appSettingsView --> appAppSettings
    appSettingsView --> appDictationSources
    appSpeechDictation --> appAppSettings
    appSpeechDictation --> appDictationSources
    appMain --> appAppDelegate
```

`main.swift` has no PinpointCore edges, and `Countdown.swift` has no edges out at all (it uses only AppKit). `DictationSources.swift`, `EditorView.swift` and `SpeechDictation.swift` reach the core only indirectly, through other app files.

## App to core

Fifty-seven edges from sixteen app files into eighteen core files. Every arrow crosses in the same direction. `EditorModel.swift` is the widest consumer (ten core files), which matches its role as the editor's state and command object.

```mermaid
flowchart LR
    subgraph pinpointApp["Pinpoint (app)"]
    appAppDelegate["AppDelegate.swift"]
    appAppSettings["AppSettings.swift"]
    appCanvasView["CanvasView.swift"]
    appCaptureService["CaptureService.swift"]
    appEditorModel["EditorModel.swift"]
    appHotKeys["HotKeys.swift"]
    appLibraryView["LibraryView.swift"]
    appMainWindow["MainWindow.swift"]
    appNotePrompt["NotePrompt.swift"]
    appQuickStyles["QuickStyles.swift"]
    appRecordingHandoffBuilder["RecordingHandoffBuilder.swift"]
    appRecordingOutline["RecordingOutline.swift"]
    appScreenRecorder["ScreenRecorder.swift"]
    appScrollCaptureSession["ScrollCaptureSession.swift"]
    appSelectionOverlay["SelectionOverlay.swift"]
    appSettingsView["SettingsView.swift"]
    end
    subgraph pinpointCore["PinpointCore"]
    coreAgent["Agent.swift"]
    coreAnalyzer["Analyzer.swift"]
    coreAnnotation["Annotation.swift"]
    coreAssistants["Assistants.swift"]
    coreChatGPTPlan["ChatGPTPlan.swift"]
    coreCodexClient["CodexClient.swift"]
    coreHandoff["Handoff.swift"]
    coreImageIO["ImageIO.swift"]
    coreLLM["LLM.swift"]
    coreLibrary["Library.swift"]
    coreLog["Log.swift"]
    coreRecording["Recording.swift"]
    coreRecordingHandoff["RecordingHandoff.swift"]
    coreRenderer["Renderer.swift"]
    coreScrollStitcher["ScrollStitcher.swift"]
    coreSelectionAdjust["SelectionAdjust.swift"]
    coreStillPublication["StillCapturePublication.swift"]
    coreUIRegionDetector["UIRegionDetector.swift"]
    end
    appAppDelegate --> coreAnalyzer
    appAppDelegate --> coreAssistants
    appAppDelegate --> coreImageIO
    appAppDelegate --> coreLLM
    appAppDelegate --> coreLibrary
    appAppDelegate --> coreLog
    appAppDelegate --> coreRecording
    appAppDelegate --> coreRenderer
    appAppDelegate --> coreStillPublication
    appAppSettings --> coreAssistants
    appAppSettings --> coreChatGPTPlan
    appAppSettings --> coreCodexClient
    appAppSettings --> coreLLM
    appAppSettings --> coreRecording
    appCanvasView --> coreAnnotation
    appCanvasView --> coreRenderer
    appCaptureService --> coreRecording
    appCaptureService --> coreRenderer
    appEditorModel --> coreAgent
    appEditorModel --> coreAnalyzer
    appEditorModel --> coreAnnotation
    appEditorModel --> coreAssistants
    appEditorModel --> coreHandoff
    appEditorModel --> coreImageIO
    appEditorModel --> coreLLM
    appEditorModel --> coreLibrary
    appEditorModel --> coreLog
    appEditorModel --> coreRenderer
    appHotKeys --> coreLog
    appLibraryView --> coreAssistants
    appLibraryView --> coreImageIO
    appLibraryView --> coreLLM
    appLibraryView --> coreLibrary
    appLibraryView --> coreRecordingHandoff
    appMainWindow --> coreAnnotation
    appMainWindow --> coreImageIO
    appMainWindow --> coreLibrary
    appMainWindow --> coreRenderer
    appNotePrompt --> coreAnnotation
    appQuickStyles --> coreAnnotation
    appQuickStyles --> coreRenderer
    appRecordingHandoffBuilder --> coreImageIO
    appRecordingHandoffBuilder --> coreLibrary
    appRecordingHandoffBuilder --> coreLog
    appRecordingHandoffBuilder --> coreRecordingHandoff
    appRecordingOutline --> coreRecording
    appRecordingOutline --> coreRecordingHandoff
    appScreenRecorder --> coreLibrary
    appScreenRecorder --> coreLog
    appScreenRecorder --> coreRecording
    appScrollCaptureSession --> coreScrollStitcher
    appSelectionOverlay --> coreSelectionAdjust
    appSelectionOverlay --> coreUIRegionDetector
    appSettingsView --> coreChatGPTPlan
    appSettingsView --> coreLLM
    appSettingsView --> coreLibrary
    appSettingsView --> coreRecording
```

`JSONValue.swift` and `Sensitive.swift` are not named directly by any app file.

## Edge ledger

Line numbers are the first line in the From file where the symbol appears outside a comment or string literal. They reflect commit `cfaed51` plus the uncommitted screen recording change described in [`README.md`](README.md); the rows for `RecordingHandoffBuilder.swift`, `RecordingHandoff.swift` and the new handoff edges from `AppDelegate.swift` and `LibraryView.swift` reflect the uncommitted recording handoff change on `dev` (November 2026). Other `Library.swift` and `LibraryView.swift` line numbers were not re-derived after that change and may be early (by up to about 60 lines in `LibraryView.swift`). The rows from `RecordingOutline.swift`, to `RecordingOutline.swift` and to `SelectionAdjust.swift`, and both `SelectionOverlay.swift` rows, were re-derived for the uncommitted recording area adjust and recording controls change on `dev` (November 2026). The `AppDelegate.swift` and `Analyzer.swift` rows and new publication edges were checked in the December still-publication refresh; see the [snapshot note](README.md#still-publication-refresh).

### PinpointCore to PinpointCore (31)

| From | To | Symbols used (first line in the From file) |
|---|---|---|
| `Agent.swift` | `Analyzer.swift` | Analysis (L20), Analyzer (L145) |
| `Agent.swift` | `Annotation.swift` | Annotation (L6), AnnotationKind (L126), RGBA (L22) |
| `Agent.swift` | `ImageIO.swift` | ImageFiles (L213) |
| `Agent.swift` | `JSONValue.swift` | JSONValue (L83) |
| `Agent.swift` | `LLM.swift` | ChatMessage (L236), ChatPart (L243), LLMClient (L206), ToolSpec (L44) |
| `Agent.swift` | `Sensitive.swift` | SensitiveKind (L65) |
| `Analyzer.swift` | `Annotation.swift` | Annotation (L96), AnnotationKind (L95) |
| `Analyzer.swift` | `Sensitive.swift` | SensitiveDetector (L67), SensitiveKind (L96), SensitiveRegion (L13) |
| `Assistants.swift` | `ImageIO.swift` | ImageFiles (L11) |
| `Assistants.swift` | `JSONValue.swift` | extractJSONObject (L30) |
| `Assistants.swift` | `LLM.swift` | LLMClient (L7), LLMError (L31) |
| `ChatGPTPlan.swift` | `Assistants.swift` | Keychain (L119) |
| `ChatGPTPlan.swift` | `JSONValue.swift` | JSONValue (L71) |
| `ChatGPTPlan.swift` | `LLM.swift` | ChatMessage (L366), ChatPart (L446), ChatResponse (L412), LLMClient (L357), LLMError (L100), ToolSpec (L366), perform (L243) |
| `ChatGPTPlan.swift` | `Log.swift` | PinpointLog (L223) |
| `CodexClient.swift` | `JSONValue.swift` | JSONValue (L37), extractJSONObject (L76) |
| `CodexClient.swift` | `LLM.swift` | ChatMessage (L50), ChatPart (L79), ChatResponse (L74), LLMClient (L6), LLMError (L117), ToolSpec (L50) |
| `Handoff.swift` | `Analyzer.swift` | OCRLine (L7) |
| `Handoff.swift` | `Annotation.swift` | Annotation (L7) |
| `Handoff.swift` | `Library.swift` | CaptureMeta (L45) |
| `Handoff.swift` | `Renderer.swift` | Renderer (L46) |
| `ImageIO.swift` | `Library.swift` | LibraryError (L9) |
| `LLM.swift` | `ChatGPTPlan.swift` | ChatGPTAccount (L276), ChatGPTPlanClient (L278), ModelPicker (L278) |
| `LLM.swift` | `CodexClient.swift` | CodexClient (L281) |
| `LLM.swift` | `JSONValue.swift` | JSONValue (L10) |
| `Library.swift` | `Annotation.swift` | Annotation (L17) |
| `Library.swift` | `ImageIO.swift` | ImageFiles (L72) |
| `Library.swift` | `Recording.swift` | RecordingGeometry (L111) |
| `Renderer.swift` | `Annotation.swift` | Annotation (L32), RGBA (L202) |
| `StillCapturePublication.swift` | `Analyzer.swift` | Analysis (L22) |
| `StillCapturePublication.swift` | `Annotation.swift` | Annotation (L6) |

### Pinpoint to Pinpoint (50)

| From | To | Symbols used (first line in the From file) |
|---|---|---|
| `AppDelegate.swift` | `AppSettings.swift` | AppSettings (L116) |
| `AppDelegate.swift` | `CaptureService.swift` | CaptureService (L222) |
| `AppDelegate.swift` | `Countdown.swift` | Countdown (L65) |
| `AppDelegate.swift` | `EditorModel.swift` | EditorModel (L472), pinpointLibraryChanged (L356) |
| `AppDelegate.swift` | `HotKeys.swift` | HotKeyCenter (L49) |
| `AppDelegate.swift` | `MainWindow.swift` | MainWindowController (L18), Workspace (L17) |
| `AppDelegate.swift` | `RecordingHandoffBuilder.swift` | RecordingHandoffBuilder (L383) |
| `AppDelegate.swift` | `ScreenRecorder.swift` | RecordingController (L32) |
| `AppDelegate.swift` | `ScrollCaptureSession.swift` | ScrollCaptureSession (L23) |
| `AppDelegate.swift` | `SelectionOverlay.swift` | SelectionOverlay (L20), SelectionResult (L270) |
| `AppDelegate.swift` | `SettingsView.swift` | SettingsView (L534) |
| `AppSettings.swift` | `DictationSources.swift` | ExternalDictation (L37) |
| `CanvasView.swift` | `AppSettings.swift` | AppSettings (L130) |
| `CanvasView.swift` | `EditorModel.swift` | EditorModel (L12), Tool (L263) |
| `CanvasView.swift` | `NotePrompt.swift` | NotePromptView (L210) |
| `CaptureService.swift` | `AppSettings.swift` | AppSettings (L105) |
| `EditorModel.swift` | `AppSettings.swift` | AppSettings (L282) |
| `EditorModel.swift` | `CanvasView.swift` | CanvasView (L70), ZoomController (L68) |
| `EditorModel.swift` | `QuickStyles.swift` | QuickStyle (L201) |
| `EditorView.swift` | `AppDelegate.swift` | AppDelegate (L71) |
| `EditorView.swift` | `AppSettings.swift` | AppSettings (L7) |
| `EditorView.swift` | `EditorModel.swift` | EditorModel (L6), LogEntry (L85) |
| `LibraryView.swift` | `AppSettings.swift` | AppSettings (L76) |
| `LibraryView.swift` | `EditorModel.swift` | pinpointLibraryChanged (L19) |
| `LibraryView.swift` | `MainWindow.swift` | PlayBadge (L180) |
| `LibraryView.swift` | `RecordingHandoffBuilder.swift` | RecordingHandoffBuilder (L62) |
| `MainWindow.swift` | `AppDelegate.swift` | AppDelegate (L84) |
| `MainWindow.swift` | `AppSettings.swift` | AppSettings (L56) |
| `MainWindow.swift` | `CanvasView.swift` | CanvasScrollView (L193), ZoomController (L424) |
| `MainWindow.swift` | `EditorModel.swift` | EditorModel (L11), Tool (L125), pinpointLibraryChanged (L20) |
| `MainWindow.swift` | `EditorView.swift` | AssistantPanel (L202) |
| `MainWindow.swift` | `LibraryView.swift` | LibraryModel (L10), LibraryView (L64) |
| `MainWindow.swift` | `QuickStyles.swift` | QuickStyle (L243) |
| `NotePrompt.swift` | `AppSettings.swift` | AppSettings (L69) |
| `NotePrompt.swift` | `DictationSources.swift` | ExternalDictation (L19) |
| `NotePrompt.swift` | `EditorModel.swift` | EditorModel (L7) |
| `NotePrompt.swift` | `SpeechDictation.swift` | SpeechDictation (L8) |
| `RecordingHandoffBuilder.swift` | `EditorModel.swift` | pinpointLibraryChanged (L27) |
| `RecordingOutline.swift` | `CaptureService.swift` | CaptureService (L14) |
| `ScreenRecorder.swift` | `AppSettings.swift` | AppSettings (L103) |
| `ScreenRecorder.swift` | `CaptureService.swift` | CaptureService (L93) |
| `ScreenRecorder.swift` | `Countdown.swift` | Countdown (L97) |
| `ScreenRecorder.swift` | `RecordingOutline.swift` | RecordingOutline (L77) |
| `ScrollCaptureSession.swift` | `CaptureService.swift` | CaptureError (L37), CaptureService (L36) |
| `SelectionOverlay.swift` | `CaptureService.swift` | CaptureService (L138), WindowInfo (L6) |
| `SettingsView.swift` | `AppSettings.swift` | AppSettings (L6) |
| `SettingsView.swift` | `DictationSources.swift` | AudioInputs (L110), ExternalDictation (L100) |
| `SpeechDictation.swift` | `AppSettings.swift` | AppSettings (L56) |
| `SpeechDictation.swift` | `DictationSources.swift` | AudioInputs (L57) |
| `main.swift` | `AppDelegate.swift` | AppDelegate (L4) |

### Pinpoint to PinpointCore (57)

| From | To | Symbols used (first line in the From file) |
|---|---|---|
| `AppDelegate.swift` | `Analyzer.swift` | Analysis (L435), Analyzer (L339) |
| `AppDelegate.swift` | `Assistants.swift` | Assistants (L445) |
| `AppDelegate.swift` | `ImageIO.swift` | Clipboard (L353), ImageFiles (L511) |
| `AppDelegate.swift` | `LLM.swift` | LLMClient (L428), LLMError (L523) |
| `AppDelegate.swift` | `Library.swift` | CaptureMeta (L335), LibraryError (L211), LibraryStore (L15) |
| `AppDelegate.swift` | `Log.swift` | PinpointLog (L58) |
| `AppDelegate.swift` | `Recording.swift` | CaptureDelay (L126) |
| `AppDelegate.swift` | `Renderer.swift` | Renderer (L340) |
| `AppDelegate.swift` | `StillCapturePublication.swift` | StillCapturePublication (L338) |
| `AppSettings.swift` | `Assistants.swift` | Keychain (L76) |
| `AppSettings.swift` | `ChatGPTPlan.swift` | ChatGPTAccount (L85), ChatGPTPlanClient (L98), ModelPicker (L50) |
| `AppSettings.swift` | `CodexClient.swift` | CodexClient (L86) |
| `AppSettings.swift` | `LLM.swift` | LLMClient (L95), LLMError (L97), ProviderKind (L10), ProviderSettings (L11) |
| `AppSettings.swift` | `Recording.swift` | CaptureDelay (L63) |
| `CanvasView.swift` | `Annotation.swift` | Annotation (L16) |
| `CanvasView.swift` | `Renderer.swift` | Renderer (L54) |
| `CaptureService.swift` | `Recording.swift` | RecordingGeometry (L178) |
| `CaptureService.swift` | `Renderer.swift` | Renderer (L128) |
| `EditorModel.swift` | `Agent.swift` | AgentState (L353), EditAgent (L354) |
| `EditorModel.swift` | `Analyzer.swift` | Analysis (L136), Analyzer (L284) |
| `EditorModel.swift` | `Annotation.swift` | Annotation (L52), AnnotationKind (L34), RGBA (L55) |
| `EditorModel.swift` | `Assistants.swift` | Assistants (L324) |
| `EditorModel.swift` | `Handoff.swift` | Handoff (L93) |
| `EditorModel.swift` | `ImageIO.swift` | ImageFiles (L127) |
| `EditorModel.swift` | `LLM.swift` | LLMClient (L316) |
| `EditorModel.swift` | `Library.swift` | CaptureMeta (L51), LibraryStore (L48) |
| `EditorModel.swift` | `Log.swift` | PinpointLog (L290) |
| `EditorModel.swift` | `Renderer.swift` | Renderer (L128) |
| `HotKeys.swift` | `Log.swift` | PinpointLog (L18) |
| `LibraryView.swift` | `Assistants.swift` | Assistants (L85), GuideBuilder (L111), GuideStep (L99) |
| `LibraryView.swift` | `ImageIO.swift` | ImageFiles (L47) |
| `LibraryView.swift` | `LLM.swift` | LLMClient (L75) |
| `LibraryView.swift` | `Library.swift` | CaptureMeta (L8), LibraryStore (L7) |
| `LibraryView.swift` | `RecordingHandoff.swift` | HandoffRecord (L95), RecordingHandoff (L106) |
| `MainWindow.swift` | `Annotation.swift` | AnnotationKind (L235), RGBA (L336) |
| `MainWindow.swift` | `ImageIO.swift` | ImageFiles (L180) |
| `MainWindow.swift` | `Library.swift` | CaptureMeta (L25), LibraryStore (L9) |
| `MainWindow.swift` | `Renderer.swift` | Renderer (L472) |
| `NotePrompt.swift` | `Annotation.swift` | Annotation (L23) |
| `QuickStyles.swift` | `Annotation.swift` | Annotation (L56), AnnotationKind (L13), RGBA (L6) |
| `QuickStyles.swift` | `Renderer.swift` | Renderer (L65) |
| `RecordingHandoffBuilder.swift` | `ImageIO.swift` | ImageFiles (L161) |
| `RecordingHandoffBuilder.swift` | `Library.swift` | LibraryError (L43), LibraryStore (L18) |
| `RecordingHandoffBuilder.swift` | `Log.swift` | PinpointLog (L24) |
| `RecordingHandoffBuilder.swift` | `RecordingHandoff.swift` | FrameSample (L143), HandoffRecord (L56), KeyFrame (L131), RecordingHandoff (L54), TranscriptWord (L77) |
| `RecordingOutline.swift` | `Recording.swift` | RecordingGeometry (L29) |
| `RecordingOutline.swift` | `RecordingHandoff.swift` | RecordingHandoff (L170) |
| `ScreenRecorder.swift` | `Library.swift` | CaptureMeta (L84), LibraryError (L196), LibraryStore (L81) |
| `ScreenRecorder.swift` | `Log.swift` | PinpointLog (L42) |
| `ScreenRecorder.swift` | `Recording.swift` | RecordingGeometry (L110) |
| `ScrollCaptureSession.swift` | `ScrollStitcher.swift` | ScrollStitcher (L21) |
| `SelectionOverlay.swift` | `SelectionAdjust.swift` | SelectionAdjust (L309), SelectionHandle (L100) |
| `SelectionOverlay.swift` | `UIRegionDetector.swift` | UIRegionDetector (L92) |
| `SettingsView.swift` | `ChatGPTPlan.swift` | ChatGPTAccount (L156), ModelPicker (L146) |
| `SettingsView.swift` | `LLM.swift` | ProviderKind (L23), ProviderSettings (L15) |
| `SettingsView.swift` | `Library.swift` | LibraryStore (L127) |
| `SettingsView.swift` | `Recording.swift` | CaptureDelay (L72) |

## What the graph leaves out

System frameworks (AppKit, SwiftUI, Vision, ScreenCaptureKit, Network, CryptoKit and others) are not drawn. One candidate edge was rejected after inspection: the name `perform` in `SelectionOverlay.swift:324` is a private method there, not the internal `perform(_:session:)` in `LLM.swift:62`, which the app could not call anyway. Nested types that share a name across files (two `Coordinator` classes, in `CanvasView.swift:366` and `MainWindow.swift:174`) were excluded from matching so they do not create false edges.
