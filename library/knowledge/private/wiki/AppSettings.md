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
last_commit_hash: "c795d7b"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[ProviderKind]]"
  - "[[ProviderSettings]]"
  - "[[Keychain]]"
  - "[[KeyPresence]]"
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
  - "[[RecordingHandoffBuilder]]"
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
- Capture and recording defaults: `captureDelay` 0 (any stored value outside `CaptureDelay.options` loads as 0), pointer hidden in screenshots, pointer shown in recordings, system audio on, microphone on (`AppSettings.swift:26-31`, `:63-67`). `recordMicrophone` defaulted to off before this change; it only affects users with no stored value, so anyone who already set it keeps their choice (`:67`).
- One-time migration sets the ChatGPT model to `ModelPicker.auto` (UserDefaults flag `chatgptAutoMigrated`) (`AppSettings.swift:48-52`).
- `redactTerms` splits `customRedactTerms` on commas and newlines, keeping terms of 2+ characters (`AppSettings.swift:32-34`).
- `activeExternalDictation` is nil when the source is `"builtin"`, else `ExternalDictation.running()` (`AppSettings.swift:37-39`).
- `setAPIKey(_:for:)` trims whitespace, stores the key in the [[Keychain]] and returns whether the Keychain write succeeded (`AppSettings.swift:77-81`). `apiKey(_:)` reads it with `Keychain.get` (`:76`).
- `isAIConfigured`: probably signed in for ChatGPT ([[ChatGPTAccount]] `probablySignedIn`), Codex found, or a key saved when the provider needs one (`Keychain.has`) (`AppSettings.swift:83-90`). It doesn't open the Keychain once accounts are noted in [[KeyPresence]], so showing the editor at launch never asks for keychain access. Why: builds without an Apple team ID count as a new app to the keychain after each update, which caused a password prompt at every launch after an update; now it comes only on first real AI use. Before this change it called `isSignedIn` and `apiKey(_:)`, which read the Keychain. Callers: the editor header and setup prompt (`Sources/Pinpoint/EditorView.swift:23`, `:70`), auto-naming (`Sources/Pinpoint/AppDelegate.swift:427`) and the library (`Sources/Pinpoint/LibraryView.swift:165`).
- `makeClient(fast: true)` with ChatGPT on Auto returns a [[ChatGPTPlanClient]] on `auto-fast`; otherwise `current.makeClient(apiKey:)` (`AppSettings.swift:96-102`).

## Called by

- [[AppDelegate]] (capture options, `captureDelay`, AI naming, the Record Microphone menu item toggling `recordMicrophone`, `Sources/Pinpoint/AppDelegate.swift:115-117`, `:189-198`), [[CaptureService]] (`showPointerInCaptures`, `Sources/Pinpoint/CaptureService.swift:105`, `:141`), [[ScreenRecorder]] (`showPointerInRecordings`, `recordSystemAudio`, `recordMicrophone`, `Sources/Pinpoint/ScreenRecorder.swift:103-107`), [[SettingsView]] ("Record the microphone" toggle, `Sources/Pinpoint/SettingsView.swift:81`), [[EditorModel]] (`redactTerms`, `makeClient`), [[CanvasView]] (`askForContext`, `listenOnPrompt`), [[LibraryModel]], [[AssistantPanel]], [[NotePromptView]] (`activeExternalDictation`), [[SpeechDictation]] (`micUID`, `Sources/Pinpoint/SpeechDictation.swift:60`), [[MainView]].

## Windows

`AppSettings` in `windows/src/Pinpoint.App/AppSettings.cs:9-132`. Preferences live in `settings.json` through [[KeyValueStore]] and keys in [[DpapiSecretStore]]. There is no dictation microphone setting; `DictationSource` is `auto` or `builtin` (`AppSettings.cs:60`).

- Capture and recording settings match macOS: `CaptureDelay` (key `captureDelay`, passed through `CaptureDelay.Normalized` on read and write), `ShowPointerInScreenshots` (off), `ShowPointerInRecordings` (on), `RecordSystemAudio` (on) and `RecordMicrophone` (on) (`AppSettings.cs:61-70`). The screenshot setting is named `showPointerInScreenshots` here, not `showPointerInCaptures`.
- Windows only: `DeclinedTranscriptModel` remembers a "no" to downloading the transcript model, so [[WhisperModel]] doesn't ask after every recording (`AppSettings.cs:71-72`).
- Windows only, for [[WindowsIntegration]] and [[UpdateCheck]]: `StartMenuShortcut` (key `startMenuShortcut`, on) and `CheckForUpdates` (key `checkForUpdates`, on) are preferences shown in the Settings window's Windows group. `LastUpdateCheck` (an ISO 8601 time) and `NotifiedUpdateVersion` (the version whose balloon was shown) are bookkeeping: they write straight to the store without raising `PropertyChanged`, so open windows don't rebuild when a check runs (`AppSettings.cs:76-88`). Starting at sign-in has no key: the Run registry value is the source of truth.
- Users: [[RecordingController]] (pointer and audio options), [[AppController]] (tray Record Microphone and Capture Delay items), `ScreenCapture.Screenshot` (pointer), the Settings window's Capturing and Recording groups (see [[SettingsView]]) and [[WhisperModel]].

## Related

[[SettingsView]] · [[ProviderSettings]] · [[ProviderKind]] · [[Keychain]] · [[KeyPresence]] · [[ChatGPTAccount]] · [[ExternalDictation]] · [[RecordingHandoffBuilder]]

## Sources

- `Sources/Pinpoint/AppSettings.swift` (lines 4-102)
