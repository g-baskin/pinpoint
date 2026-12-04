---
type: entity
title: "SettingsView"
entity: SettingsView
kind: struct
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/SettingsView.swift"
lines: "5-260"
language: swift
status: developing
partial_scan: false
last_commit_hash: "faaf557"
created: 2026-11-27
updated: 2026-12-04
depends_on:
  - "[[AppSettings]]"
  - "[[ProviderKind]]"
  - "[[ProviderSettings]]"
  - "[[ChatGPTAccount]]"
  - "[[ModelPicker]]"
  - "[[LLMClient]]"
  - "[[ExternalDictation]]"
  - "[[LibraryStore]]"
  - "[[RecordingGeometry]]"
used_by:
  - "[[AppDelegate]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - settings
  - view
related:
  - "[[AppSettings]]"
  - "[[ProviderSettings]]"
  - "[[ModelPicker]]"
---

# SettingsView (and DisplaysList)

## Purpose

The Settings window: AI **provider** setup (ChatGPT sign-in, model, base URL, API key, connection test), capture delay and pointer options, **screen recording** options, after-capture options including **auto-redact**, voice-note dictation and microphone choice, connected displays, shortcuts and the **library** folder. `DisplaysList` lists connected displays and refreshes when screens change.

## API (internal)

```swift
struct SettingsView: View {
    @ObservedObject var settings = AppSettings.shared
}

struct DisplaysList: View {
    var body: some View
}
```

Private: `chatGPTModelRow`, `chatGPTRow`, `func loadAutoPicks(refresh: Bool) async`, `func signIn()`, `func fetchModels()`, `func test()` (`SettingsView.swift:143-236`); `recordingNote` (`:135-140`).

## Behaviour

- Provider section: a picker over `ProviderKind.allCases`; for ChatGPT, a sign-in row and a model picker; for other providers, a model field with a Fetch models menu, a base URL (or Codex path) field and, where needed, a Keychain API key field saved with `settings.setAPIKey` (`SettingsView.swift:21-69`). Save sets the status to "Key saved to Keychain." only when `setAPIKey` returns true, otherwise "Couldn't save the key to Keychain. Check Keychain Access and try again."; the draft is cleared either way (`:52-56`).
- Changing the provider clears the fetched models, status and key draft (`SettingsView.swift:132`).
- The ChatGPT model picker offers `ModelPicker.auto` then ranked plan models; with Auto and a signed-in account it shows which models Auto picks for edits and for fast naming (`SettingsView.swift:143-170`).
- `signIn()` runs `ChatGPTAccount.shared.signIn`, opens the browser, then loads the plan's models; it can be cancelled (`SettingsView.swift:196-214`).
- `fetchModels()` calls `ProviderSettings.listModels(apiKey:)`; `test()` sends one short `ask` through `settings.makeClient()` (`SettingsView.swift:216-236`).
- Capturing: a "Delay before capture" picker over `CaptureDelay.options` bound to `captureDelay`, a caption explaining that recordings count down after the area is picked and that Esc or a click cancels, and "Show the pointer in screenshots" (`SettingsView.swift:70-77`).
- Recording: "Show the pointer in recordings", "Record system audio" and "Record the microphone" toggles, with a note that recordings are saved as MP4 files in the library and stop from the menu bar icon or the record shortcut, or that screen recording needs macOS 15 or later (`SettingsView.swift:78-83`, `:135-140`).
- After each capture: copy to clipboard, open in editor, "Redact sensitive info before automatic copy (on-device)", custom redact terms, and AI name and tag toggles. The hint warns that OCR can miss sensitive details even when it finds a match; review copied images before sharing. If copying is blocked, the original stays in the library and opens in the editor (`SettingsView.swift:84-93`).
- Voice notes: ask for context, dictation source (`"auto"` or `"builtin"`), an indicator of a running [[ExternalDictation]] app, listen on prompt, and a built-in microphone picker from `AudioInputs.systemDefault()` and `AudioInputs.all()` (`SettingsView.swift:94-114`).
- Shortcuts lists Control-Shift-1 to 5, "Record area or window (again to stop)" ⌃⇧6, "Record full screen (again to stop)" ⌃⇧7 and ⌃⇧L (`SettingsView.swift:116-125`).
- Library section shows `LibraryStore.defaultRoot.path` (`SettingsView.swift:126-128`).
- `DisplaysList` shows each `NSScreen` with its pixel size and scale, and re-renders on `NSApplication.didChangeScreenParametersNotification` (`SettingsView.swift:240-259`).

## Called by

- [[AppDelegate]] hosts it in the Settings window (`Sources/Pinpoint/AppDelegate.swift:534`).

## Windows

`SettingsWindow` in `windows/src/Pinpoint.App/SettingsWindow.cs:11-450`.

- Capturing group: "Delay before capture" (the `CaptureDelay` options) with a hint that recordings count down after the area is picked, and "Show the pointer in screenshots" (`SettingsWindow.cs:294-304`).
- Recording group: "Show the pointer in recordings", "Record system audio" and "Record the microphone", which follows changes made from the tray menu while the window is open (`SettingsWindow.cs:39-51`, `:306-317`).
- Below them, "Transcripts for recording handoffs" shows whether the speech model is on this PC, with Download model ([[WhisperModel]] `EnsureAsync(this, userAsked: true)`) or Remove model, which also sets `DeclinedTranscriptModel` so Pinpoint doesn't ask again after the next recording. It rebuilds on `WhisperModel.Changed` (`SettingsWindow.cs:319-346`).
- The after-capture group uses the same redaction-before-copy label, custom-terms field, and OCR/review guidance (`SettingsWindow.cs:348-359`).
- The shortcuts list adds Ctrl+Shift+6 and Ctrl+Shift+7, each "press again to stop".
- Windows group, last: "Open Pinpoint when you sign in to Windows" reads and writes the Run registry value through [[WindowsIntegration]] (and snaps back if Windows refuses); "Add Pinpoint to the Start menu" (`StartMenuShortcut`) and "Check for updates once a day" (`CheckForUpdates`), with a hint that the check only asks GitHub for the latest version number and never installs anything. When Pinpoint isn't running as `Pinpoint.exe` the startup box is disabled with a hint (`SettingsWindow.cs:421-439`).

## Related

[[AppSettings]] · [[ProviderKind]] · [[ProviderSettings]] · [[ChatGPTAccount]] · [[ModelPicker]] · [[Keychain]] · [[ExternalDictation]] · [[LibraryStore]] · [[RecordingGeometry]]

## Sources

- `Sources/Pinpoint/SettingsView.swift` (lines 5-260)
