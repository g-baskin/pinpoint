# Type Graph: Key Types and Relationships

> Category: Code Graph | Version: 1.0 | Date: November 2026 | Status: Active

For contributors changing the data model, the editor or the AI layer; shows who owns what, which types conform to `LLMClient`, and the enums that drive markup and provider choice.

**Related:**
- [`module-graph.md`](module-graph.md)
- [`flows.md`](flows.md)
- [`README.md`](README.md)
- [`windows-graph.md`](windows-graph.md) (the Windows app)
- [`../architecture/ADR-1-library-folder-per-capture.md`](../architecture/ADR-1-library-folder-per-capture.md)
- [`../architecture/ADR-2-stored-data-identifiers.md`](../architecture/ADR-2-stored-data-identifiers.md)
- [`../architecture/ADR-3-chatgpt-app-registration-name.md`](../architecture/ADR-3-chatgpt-app-registration-name.md)

---

## Why this exists

Pinpoint has about a hundred declared types, but a small set carries the design: one capture record (`CaptureMeta`) that holds its markup (`Annotation`) and, for a screen recording, the name of its video file, an editor model that turns user and agent actions into undoable changes, and a provider-neutral `LLMClient` protocol with four implementations. The two class diagrams below cover those types only. Fields and methods are trimmed to the ones that explain a relationship; every listed member exists in the cited file.

Arrow meanings, using Mermaid class notation:

| Notation | Meaning in this doc |
|---|---|
| `A *-- B` | A stores B as a stored property and B is part of A's value or lifetime (composition) |
| `A o-- B` | A holds an optional or replaceable B (aggregation) |
| `A --> B` | A stores a reference to B (association) |
| `A ..> B` | A uses or creates B inside a method, without storing it (dependency) |
| `A ..|> B` | A conforms to protocol B |

## Diagram 1: capture data, editor and app ownership

The app delegate owns the single `LibraryStore` and the `Workspace`, which in turn owns the library list model and at most one open `EditorModel`. The editor copies a capture's annotations out of `CaptureMeta`, edits them with an undo stack, and writes them back on save. A scrolling capture is a short-lived `ScrollCaptureSession` the delegate holds while it runs, which feeds frames to a core `ScrollStitcher`. A screen recording is driven by one long-lived `RecordingController` (macOS 15 and later), which owns at most one `ScreenRecorder` at a time and imports the finished file into the same `LibraryStore`. 30 classes, 44 relationships.

```mermaid
classDiagram
    direction TB
    class AppDelegate {
        +library: LibraryStore
        +workspace: Workspace
        -mainWindow: MainWindowController?
        -overlays: SelectionOverlay[]
        -scrollSession: ScrollCaptureSession?
        -recordingBox: AnyObject?
        +capture(mode)
        +applicationShouldTerminate(sender)
        -startRecording(target, app)
        -updateRecordingUI()
        -startScrolling(rect, screen, app, frontRunning)
        -finishCapture(image, app)
        -publishStill(image, name, app, protect, copy, terms)
        -postProcess(meta, image, publication)
    }
    class StillCapturePublication {
        +isProtected: Bool
        +annotations: Annotation[]
        +image: CGImage?
        +prepare(original, protect, copyRequested, terms, scan, render)
        +needsReview(copied) Bool
    }
    class Workspace {
        +store: LibraryStore
        +library: LibraryModel
        +editor: EditorModel?
        +mode: Mode
        +open(meta, image)
        +saveCurrent()
    }
    class MainWindowController {
        +ws: Workspace
    }
    class LibraryModel {
        +store: LibraryStore
        +all: CaptureMeta[]
        +reload()
    }
    class EditorModel {
        +meta: CaptureMeta
        +annotations: Annotation[]
        +crop: CGRect?
        +tool: Tool
        +color: RGBA
        +analysis: Analysis?
        +log: LogEntry[]
        +zoom: ZoomController
        +canvas: CanvasView? weak
        -undoStack
        -redoStack
        +checkpoint()
        +undo()
        +redo()
        +save()
        +runAgent(instruction)
    }
    class CanvasView {
        +model: EditorModel
    }
    class ZoomController
    class LogEntry {
        +role: Role
        +text: String
    }
    class Tool {
        <<enumeration>>
        select
        arrow
        line
        rectangle
        ellipse
        text
        callout
        highlight
        step
        note
        blur
        redact
        crop
        +kind: AnnotationKind?
    }
    class QuickStyle {
        +color: RGBA
        +fill: RGBA?
    }
    class LibraryStore {
        +root: URL
        +create(image, name, sourceApp) CaptureMeta
        +createRecording(movingVideoAt, poster, width, height, name, sourceApp) CaptureMeta
        +videoURL(id) URL?
        +shareURL(id) URL
        +save(meta, rendered)
        +writeMeta(meta)
        +meta(id) CaptureMeta?
        +loadAll() CaptureMeta[]
    }
    class CaptureMeta {
        +id: UUID
        +name: String
        +tags: String[]
        +ocrText: String
        +annotations: Annotation[]
        +crop: CGRect?
        +aiNamed: Bool
        +video: String?
        +isRecording: Bool
    }
    class Annotation {
        +id: UUID
        +kind: AnnotationKind
        +start: CGPoint
        +end: CGPoint
        +color: RGBA
        +fillColor: RGBA?
        +note: String?
    }
    class AnnotationKind {
        <<enumeration>>
        arrow
        line
        rectangle
        ellipse
        text
        callout
        highlight
        blur
        redact
        step
        note
    }
    class RGBA {
        +r: Double
        +g: Double
        +b: Double
        +a: Double
    }
    class Analysis {
        +lines: OCRLine[]
        +sensitive: SensitiveRegion[]
    }
    class SelectionOverlay {
        +targetScreen: NSScreen
    }
    class SelectionResult {
        <<enumeration>>
        region
        window
        allScreens
        scrolling
        cancelled
    }
    class WindowInfo {
        +id: CGWindowID
        +owner: String
        +frame: CGRect
    }
    class CaptureService {
        <<enumeration>>
        +captureScreen(screen) CGImage
        +captureWindow(id, scale) CGImage
        +recordingSetup(target, options) filter, config, width, height
        +visibleWindows() WindowInfo[]
        +displayID(screen) CGDirectDisplayID
    }
    class ScrollCaptureSession {
        -rect: CGRect
        -previousApp: NSRunningApplication?
        -stitcher: ScrollStitcher
        -loop: Task?
        +start()
        +finish()
        +cancel()
    }
    class ScrollStitcher {
        -options: Options
        -canvas: UInt8[]
        +height: Int
        +add(image) Step
        +makeImage() CGImage?
    }
    class Step {
        <<enumeration>>
        started
        unchanged
        added
        lostTrack
        full
    }
    class RecordingController {
        +state: State
        +startedAt: Date?
        -recorder: ScreenRecorder?
        -library: LibraryStore
        +holdsRecording: Bool
        +record(target, app, delay)
        +stop()
        +stopForQuit(done)
        +finish(reason)
    }
    class State {
        <<enumeration>>
        idle
        countdown
        starting
        recording
        finishing
    }
    class ScreenRecorder {
        +url: URL
        +width: Int
        +height: Int
        -stream: SCStream?
        -controller: RecordingController? weak
        +start()
        +stop()
    }
    class RecordTarget {
        <<enumeration>>
        area
        window
        screen
        +screen: NSScreen
    }
    class Countdown {
        <<enumeration>>
        +isRunning: Bool
        +run(seconds, screen) Bool
        +cancel()
    }
    class RecordingGeometry {
        <<enumeration>>
        +sourceRect(pixelRect, scale) CGRect
        +evenPixelSize(width, height)
        +maxRecordingEdge: CGFloat
        +cappedPixelSize(width, height, maxEdge)
        +fileName(date) String
        +placeholderPoster(width, height) CGImage?
    }

    AppDelegate *-- LibraryStore : library
    AppDelegate *-- Workspace : workspace
    AppDelegate o-- MainWindowController : mainWindow
    AppDelegate o-- SelectionOverlay : overlays
    AppDelegate ..> CaptureService : capture()
    AppDelegate ..> StillCapturePublication : publishStill()
    StillCapturePublication *-- Annotation : masks
    MainWindowController --> Workspace : ws
    Workspace --> LibraryStore : store
    Workspace *-- LibraryModel : library
    Workspace o-- EditorModel : editor
    LibraryModel --> LibraryStore : store
    EditorModel --> LibraryStore : library
    EditorModel *-- CaptureMeta : meta
    EditorModel *-- ZoomController : zoom
    EditorModel --> CanvasView : weak canvas
    EditorModel --> Tool : tool
    EditorModel *-- LogEntry : log
    EditorModel o-- Analysis : analysis
    EditorModel ..> QuickStyle : apply()
    CanvasView --> EditorModel : model
    CaptureMeta *-- Annotation : annotations
    Annotation --> AnnotationKind : kind
    Annotation --> RGBA : color, fillColor
    Tool ..> AnnotationKind : kind
    SelectionOverlay ..> SelectionResult : completion
    SelectionResult --> WindowInfo : window case
    AppDelegate o-- ScrollCaptureSession : scrollSession
    ScrollCaptureSession *-- ScrollStitcher : stitcher
    ScrollCaptureSession ..> CaptureService : displayID()
    ScrollCaptureSession ..> Step : show(step)
    ScrollStitcher ..> Step : add()
    AppDelegate o-- RecordingController : recordingBox
    AppDelegate ..> Countdown : capture()
    RecordingController --> State : state
    RecordingController o-- ScreenRecorder : recorder
    RecordingController --> LibraryStore : library
    RecordingController ..> RecordTarget : record()
    RecordingController ..> CaptureService : recordingSetup()
    RecordingController ..> Countdown : record()
    ScreenRecorder --> RecordingController : weak controller
    RecordTarget --> WindowInfo : window case
    CaptureService ..> RecordingGeometry : recordingSetup()
    LibraryStore ..> RecordingGeometry : placeholderPoster
```

Sources: `AppDelegate` at `Sources/Pinpoint/AppDelegate.swift:11-41`, publication use at `:320-359`; `StillCapturePublication` at `Sources/PinpointCore/StillCapturePublication.swift:4-58`; `Workspace` and `MainWindowController` at `Sources/Pinpoint/MainWindow.swift:7-13` and `:439-440`; `LibraryModel` at `Sources/Pinpoint/LibraryView.swift:6-8`; `EditorModel`, `Tool`, `LogEntry` at `Sources/Pinpoint/EditorModel.swift:6-70` and `:127-134`; `CanvasView` and `ZoomController` at `Sources/Pinpoint/CanvasView.swift:7-8` and `:293`; `QuickStyle` at `Sources/Pinpoint/QuickStyles.swift:5-7`; `SelectionResult` and `SelectionOverlay` at `Sources/Pinpoint/SelectionOverlay.swift:4-17`; `ScrollCaptureSession` at `Sources/Pinpoint/ScrollCaptureSession.swift:8-31`; `ScrollStitcher` and its nested `Step` and `Options` at `Sources/PinpointCore/ScrollStitcher.swift:6-46`; `WindowInfo` and `CaptureService` at `Sources/Pinpoint/CaptureService.swift:6-26`, `RecordTarget` and `recordingSetup` at `CaptureService.swift:148-208`; `CaptureMeta` and `LibraryStore` at `Sources/PinpointCore/Library.swift:6-42`, `createRecording`, `videoURL` and `shareURL` at `Library.swift:106-163`; `ScreenRecorder` at `Sources/Pinpoint/ScreenRecorder.swift:9-65`; `RecordingController` and its nested `State` at `ScreenRecorder.swift:70-93`; `Countdown` at `Sources/Pinpoint/Countdown.swift:5-45`; `RecordingGeometry` at `Sources/PinpointCore/Recording.swift:5-63`; `RGBA`, `AnnotationKind`, `Annotation` at `Sources/PinpointCore/Annotation.swift:5-58`; `Analysis` at `Sources/PinpointCore/Analyzer.swift:11-13`.

`Tool` is an app-side editor tool, not part of the stored format. Its `kind` property maps to `AnnotationKind` by raw value (`EditorModel.swift:34`), so `select`, `crop` map to `nil` and every other tool maps to the kind with the same name. `CaptureMeta` is what `LibraryStore` encodes to `meta.json` (`Library.swift:78-81`); the editor's undo stack holds `([Annotation], CGRect?)` pairs (`EditorModel.swift:132-133`) and is never persisted. `Step` is `ScrollStitcher.Step`, nested in the stitcher; `ScrollStitcher` is `@unchecked Sendable` so the session can call `add` from a detached task, and only one task calls it at a time (`ScrollCaptureSession.swift:55-60`).

The recording types need macOS 15, and a stored property can't carry an availability check, so `AppDelegate` keeps the controller in `recordingBox: AnyObject?` and casts it back through a computed `recorder` property that creates it on first use (`AppDelegate.swift:24-41`). The controller's callbacks (`onChange`, `onImported`, `onNotice`, `onError`) point back at the delegate, which redraws the menu bar item and shows alerts; those closures are not drawn as arrows. `State` is `RecordingController.State`, the state machine described in [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md#screen-recording). `RecordTarget` is `CaptureService.RecordTarget`, nested in the service; its `window` case carries a `WindowInfo`. `ScreenRecorder` is `@unchecked Sendable` because ScreenCaptureKit calls it on its own queues; every callback hops to the main actor before it touches the controller (`ScreenRecorder.swift:48-64`). `CaptureMeta.video` is optional, so `meta.json` files written before recordings existed still decode; `isRecording` is true when it is set (`Library.swift:21`, `:32`). `CaptureDelay`, the list of countdown lengths in `Recording.swift:44-51`, is a stateless helper and is left out.

## Diagram 2: AI providers, the edit agent and analysis

All AI traffic goes through the `LLMClient` protocol (`LLM.swift:51-53`), which has one requirement, `send(system:messages:tools:maxTokens:)`. `ProviderSettings.makeClient` picks the implementation from `ProviderKind`. The edit agent and the one-shot `Assistants` helpers only know the protocol. 30 classes, 37 relationships.

```mermaid
classDiagram
    direction TB
    class LLMClient {
        <<interface>>
        +send(system, messages, tools, maxTokens) ChatResponse
        +ask(system, prompt, images, maxTokens) String
    }
    class AnthropicClient {
        +apiKey: String
        +model: String
        +baseURL: URL
    }
    class OpenAICompatibleClient {
        +apiKey: String
        +model: String
        +baseURL: URL
    }
    class ChatGPTPlanClient {
        +model: String
        +account: ChatGPTAccount
    }
    class CodexClient {
        +executable: URL
        +model: String
        +locate(explicit) URL?
    }
    class ChatGPTAccount {
        +shared: ChatGPTAccount
        -cached: ChatGPTCredentials?
        +signIn(open) ChatGPTCredentials
        +accessToken() String
        +signOut()
        +models() String[]
        +autoModel(fast, excluding, refresh) String
    }
    class ChatGPTCredentials {
        +accessToken: String
        +refreshToken: String
        +expiresAt: Date
        +clientId: String
    }
    class ChatGPTOAuth {
        <<enumeration>>
        +pkce() verifier, challenge
        +authorizeRequestURL(...) URL
        +postForm(url, fields) JSONValue
    }
    class LoopbackListener {
        +port: UInt16
        +start(expectedState, allowAnyPort)
        +waitForCallback(timeout)
        +stop()
    }
    class ModelPicker {
        <<enumeration>>
        +isAuto(m) Bool
        +best(ids, fast) String?
    }
    class Keychain {
        <<enumeration>>
        +service: String
        +get(account) String
        +set(value, account) Bool
    }
    class ProviderKind {
        <<enumeration>>
        chatgpt
        codex
        anthropic
        openai
        openrouter
        gemini
        ollama
        custom
    }
    class ProviderSettings {
        +kind: ProviderKind
        +model: String
        +baseURL: String
        +makeClient(apiKey) LLMClient
    }
    class AppSettings {
        +shared: AppSettings
        +provider: ProviderKind
        +providers: ProviderKind to ProviderSettings
        +makeClient(fast) LLMClient
    }
    class EditAgent {
        +client: LLMClient
        +maxSteps: Int
        +run(instruction, image, analysis, state, color, onEvent)
    }
    class AgentToolbox {
        +state: AgentState
        +analysis: Analysis
        +tools: ToolSpec[]
        +execute(name, input)
    }
    class AgentState {
        +annotations: Annotation[]
        +crop: CGRect?
        +name: String
        +tags: String[]
    }
    class Assistants {
        +client: LLMClient
        +summarize(image, ocrText) String
        +nameAndTags(image, ocrText, app)
    }
    class ChatMessage {
        +role: ChatRole
        +parts: ChatPart[]
    }
    class ChatRole {
        <<enumeration>>
        user
        assistant
    }
    class ChatPart {
        <<enumeration>>
        text
        image
        toolUse
        toolResult
    }
    class ChatResponse {
        +parts: ChatPart[]
        +toolCalls: ToolCall[]
    }
    class ToolSpec {
        +name: String
        +parameters: JSONValue
    }
    class JSONValue {
        <<enumeration>>
    }
    class Analyzer {
        <<enumeration>>
        +analyze(image, faces, customTerms) Analysis
        +analyzeForPublication(image, customTerms) Analysis
        +redactions(regions, style, imageSize) Annotation[]
    }
    class Analysis {
        +lines: OCRLine[]
        +sensitive: SensitiveRegion[]
    }
    class OCRLine {
        +text: String
        +rect: CGRect
    }
    class SensitiveRegion {
        +kind: SensitiveKind
        +rect: CGRect
    }
    class SensitiveKind {
        <<enumeration>>
        email
        apiKey
        accountID
        phone
        creditCard
        ipAddress
        ssn
        custom
        face
    }
    class Annotation

    AnthropicClient ..|> LLMClient
    OpenAICompatibleClient ..|> LLMClient
    ChatGPTPlanClient ..|> LLMClient
    CodexClient ..|> LLMClient
    ChatGPTPlanClient --> ChatGPTAccount : account
    ChatGPTPlanClient ..> ModelPicker : auto model
    ChatGPTAccount o-- ChatGPTCredentials : cached
    ChatGPTAccount ..> ChatGPTOAuth : signIn, refresh
    ChatGPTAccount ..> LoopbackListener : signIn
    ChatGPTAccount ..> Keychain : credentials
    ChatGPTAccount ..> ModelPicker : autoModel
    ProviderSettings --> ProviderKind : kind
    ProviderSettings ..> AnthropicClient : makeClient
    ProviderSettings ..> OpenAICompatibleClient : makeClient
    ProviderSettings ..> ChatGPTPlanClient : makeClient
    ProviderSettings ..> CodexClient : makeClient
    AppSettings *-- ProviderSettings : providers
    AppSettings --> ProviderKind : provider
    AppSettings ..> Keychain : API keys
    EditAgent --> LLMClient : client
    EditAgent ..> AgentToolbox : run
    AgentToolbox *-- AgentState : state
    AgentToolbox *-- Analysis : analysis
    AgentToolbox ..> ToolSpec : tools
    AgentState *-- Annotation : annotations
    Assistants --> LLMClient : client
    LLMClient ..> ChatMessage : send
    LLMClient ..> ChatResponse : send
    LLMClient ..> ToolSpec : send
    ChatMessage --> ChatRole : role
    ChatMessage *-- ChatPart : parts
    ChatResponse *-- ChatPart : parts
    ChatPart ..> JSONValue : toolUse input
    Analyzer ..> Analysis : analyze / analyzeForPublication
    Analysis *-- OCRLine : lines
    Analysis *-- SensitiveRegion : sensitive
    SensitiveRegion --> SensitiveKind : kind
```

Sources: `LLMClient`, `AnthropicClient`, `OpenAICompatibleClient` at `Sources/PinpointCore/LLM.swift:51-60`, `:77-81`, `:139-143`; chat types at `LLM.swift:5-43`; `ProviderKind` and `ProviderSettings.makeClient` at `LLM.swift:222-293`; `ChatGPTCredentials`, `ChatGPTOAuth`, `ChatGPTAccount`, `LoopbackListener`, `ChatGPTPlanClient`, `ModelPicker` at `Sources/PinpointCore/ChatGPTPlan.swift:9`, `:19`, `:107`, `:253`, `:353-358`, `:499`; `ChatGPTAccount.autoModel` at `ChatGPTPlan.swift:564-568`; `CodexClient` at `Sources/PinpointCore/CodexClient.swift:6-9`; `Keychain` and `Assistants` at `Sources/PinpointCore/Assistants.swift:155` and `:6-8`; `AgentState`, `AgentToolbox`, `EditAgent` at `Sources/PinpointCore/Agent.swift:5-44` and `:205-209`; `Analysis`, `OCRLine`, `Analyzer` at `Sources/PinpointCore/Analyzer.swift:5-50`, `:103-122`; `SensitiveKind`, `SensitiveRegion` at `Sources/PinpointCore/Sensitive.swift:4-27`; `AppSettings` at `Sources/Pinpoint/AppSettings.swift:6-11` and `:84-90`.

For tall images, `analyzeForPublication` keeps every OCR line and sensitive region from overlapping strips, including faces. Regular `analyze` still deduplicates by keeping only boxes whose vertical midpoint belongs to the scanning strip (`Analyzer.swift:20-50`). The protected still scan calls `analyzeForPublication` from `AppDelegate.publishStill` (`Sources/Pinpoint/AppDelegate.swift:334-340`).

Two details the diagram cannot show on its own. First, `AppSettings.makeClient(fast:)` skips `ProviderSettings` for one case: with ChatGPT on Auto it builds `ChatGPTPlanClient(model: ModelPicker.autoFast)` directly (`AppSettings.swift:85-88`). Second, `AgentToolbox` is "pure (no network)" per its doc comment (`Agent.swift:16`); it never touches `LLMClient`, which is why it is unit-tested directly.

## What the graph leaves out

Rendering (`Renderer`), on-device detectors (`SensitiveDetector`, `UIRegionDetector`), image helpers (`ImageFiles`), `Handoff`, `GuideBuilder`, dictation (`SpeechDictation`, `ExternalDictation`, `AudioInputs`) and SwiftUI view structs are omitted to stay readable; they are stateless helpers or views whose file-level links appear in [`module-graph.md`](module-graph.md). The `JSONValue` cases and `ToolCall` fields are not expanded.
