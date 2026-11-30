---
type: entity
title: "AppSettings"
entity: AppSettings
kind: class
entity_type: config-key
target: Pinpoint
path: "Sources/Pinpoint/AppSettings.swift"
lines: "4-102"
language: swift
status: developing
partial_scan: false
last_commit_hash: "cfaed51"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[ProviderKind]]"
  - "[[ProviderSettings]]"
  - "[[Keychain]]"
  - "[[ChatGPTAccount]]"
  - "[[ChatGPTPlanClient]]"
  - "[[CodexClient]]"
  - "[[ModelPicker]]"
  - "[[ExternalDictation]]"
  - "[[LLMClient]]"
  - "[[RecordingGeometry]]"
used_by:
  - "[[AppDelegate]]"
  - "[[EditorModel]]"
  - "[[CanvasView]]"
  - "[[LibraryModel]]"
  - "[[SettingsView]]"
  - "[[AssistantPanel]]"
  - "[[NotePromptView]]"
  - "[[SpeechDictation]]"
  - "[[MainView]]"
  - "[[CaptureService]]"
  - "[[ScreenRecorder]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - settings
related:
  - "[[SettingsView]]"
  - "[[ProviderSettings]]"
  - "[[Keychain]]"
---

# AppSettings

## Purpose

User preferences (UserDefaults) plus API keys (Keychain) (`Sources/Pinpoint/AppSettings.swift:4`). A main-actor singleton observed by SwiftUI views.

## API (internal)

```swift
@MainActor
final class AppSettings: ObservableObject {
    static let shared = AppSettings()

    @Published var provider: ProviderKind
    @Published var providers: [ProviderKind: ProviderSettings]
    @Published var autoNameWithAI: Bool
    @Published var copyAfterCapture: Bool
    @Published var openEditorAfterCapture: Bool
    @Published var autoRedactOnCapture: Bool
    @Published var askForContext: Bool
    @Published var listenOnPrompt: Bool
    @Published var dictationSource: String
    @Published var micUID: String
    @Published var customRedactTerms: String
    @Published var captureDelay: Int              // 0, 3, 5 or 10 seconds
    @Published var showPointerInCaptures: Bool
    @Published var showPointerInRecordings: Bool
    @Published var recordSystemAudio: Bool
    @Published var recordMicrophone: Bool
    var redactTerms: [String]
    var activeExternalDictation: ExternalDictation?
    var current: ProviderSettings
    func apiKey(_ k: ProviderKind) -> String
    func setAPIKey(_ v: String, for k: ProviderKind) -> Bool
    var isAIConfigured: Bool
    func touch()
    func makeClient(fast: Bool = false) throws -> LLMClient
}
```

Each `@Published` property saves itself to UserDefaults in `didSet` under a key of the same name; `providers` is saved as a JSON array (`AppSettings.swift:10-31`, `:70-72`).

## Behaviour

- Defaults: provider `.chatgpt`; auto-name, copy after capture, open editor, ask for context and listen on prompt on; auto-redact on capture off; dictation source `"auto"` (`AppSettings.swift:41-62`).
- Capture and recording defaults: `captureDelay` 0 (any stored value outside `CaptureDelay.options` loads as 0), pointer hidden in screenshots, pointer shown in recordings, system audio on, microphone off (`AppSettings.swift:26-31`, `:63-67`).
- One-time migration sets the ChatGPT model to `ModelPicker.auto` (UserDefaults flag `chatgptAutoMigrated`) (`AppSettings.swift:48-52`).
- `redactTerms` splits `customRedactTerms` on commas and newlines, keeping terms of 2+ characters (`AppSettings.swift:32-34`).
- `activeExternalDictation` is nil when the source is `"builtin"`, else `ExternalDictation.running()` (`AppSettings.swift:37-39`).
- `setAPIKey(_:for:)` trims whitespace, stores the key in the [[Keychain]] and returns whether the Keychain write succeeded (`AppSettings.swift:77-81`).
- `isAIConfigured`: signed in for ChatGPT, Codex found, or key present when needed (`AppSettings.swift:83-89`).
- `makeClient(fast: true)` with ChatGPT on Auto returns a [[ChatGPTPlanClient]] on `auto-fast`; otherwise `current.makeClient(apiKey:)` (`AppSettings.swift:95-101`).

## Called by

- [[AppDelegate]] (capture options, `captureDelay`, AI naming), [[CaptureService]] (`showPointerInCaptures`, `Sources/Pinpoint/CaptureService.swift:105`, `:141`), [[ScreenRecorder]] (`showPointerInRecordings`, `recordSystemAudio`, `recordMicrophone`, `Sources/Pinpoint/ScreenRecorder.swift:103-107`), [[EditorModel]] (`redactTerms`, `makeClient`), [[CanvasView]] (`askForContext`, `listenOnPrompt`), [[LibraryModel]], [[SettingsView]], [[AssistantPanel]], [[NotePromptView]] (`activeExternalDictation`), [[SpeechDictation]] (`micUID`, `Sources/Pinpoint/SpeechDictation.swift:60`), [[MainView]].

## Windows

`AppSettings` in `windows/src/Pinpoint.App/AppSettings.cs:9-106`. Preferences live in `settings.json` through [[KeyValueStore]] and keys in [[DpapiSecretStore]]. There is no microphone setting; `DictationSource` is `auto` or `builtin` (`AppSettings.cs:60`).

## Related

[[SettingsView]] · [[ProviderSettings]] · [[ProviderKind]] · [[Keychain]] · [[ChatGPTAccount]] · [[ExternalDictation]]

## Sources

- `Sources/Pinpoint/AppSettings.swift` (lines 4-102)
