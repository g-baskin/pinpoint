---
type: meta
title: "Pinpoint code-entity wiki index"
status: developing
last_commit_hash: "c795d7b"
created: 2026-11-27
updated: 2026-11-30
tags:
  - meta
  - index
---

# Pinpoint code-entity wiki

One page per code entity, grouped by Swift target. Pages for ported types have a Windows section naming the C# counterpart in `windows/src/`; Windows-only types are listed below. Terms follow `library/knowledge/private/glossary/glossary.md`.

## PinpointCore

- [[AgentState]]: the editable state (markup items, crop, name, tags) the **agent** works on.
- [[AgentToolbox]]: runs the agent's tool calls against an AgentState, with no network.
- [[Analysis]]: result of on-device **analysis**: OCR lines plus sensitive regions (and `OCRLine`).
- [[Analyzer]]: on-device analysis with Apple Vision; turns detections into **auto-redact** markup items.
- [[Annotation]]: one **markup item** on a capture, in image pixels.
- [[AnnotationKind]]: the kinds of markup item (arrow, line, rectangle, ellipse, text, callout, highlight, blur, redact, step, note).
- [[AnthropicClient]]: LLMClient for the Anthropic **provider** (Messages API).
- [[Assistants]]: the **assistant**: summarize, name and tag, write a **guide**.
- [[CaptureMeta]]: everything saved about one **capture** (`meta.json`), including a recording's video file name.
- [[ChatGPTAccount]]: ChatGPT credentials, sign-in, refresh and sign-out.
- [[ChatGPTOAuth]]: constants and helpers for Sign in with ChatGPT (PKCE, app registration, loopback callback).
- [[ChatGPTPlanClient]]: LLMClient for the ChatGPT plan provider (Responses API).
- [[ChatMessage]]: provider-neutral chat message types (and `ChatRole`, `ChatPart`).
- [[ChatResponse]]: provider-neutral model reply.
- [[CodexClient]]: LLMClient that uses the Codex CLI (`codex exec`).
- [[EditAgent]]: the agent's tool-using loop over a capture.
- [[GuideBuilder]]: writes a guide (`guide.md`, `guide.html`, images) from captures in order (and `GuideStep`).
- [[Handoff]]: turns a capture's notes and markup into text for a coding agent or teammate.
- [[ImageFiles]]: image loading, encoding, writing and downscaling.
- [[JSONValue]]: Sendable JSON tree for tool schemas and payloads (and `extractJSONObject`).
- [[Keychain]]: stores API keys and ChatGPT credentials in the macOS Keychain.
- [[KeyPresence]]: notes which keychain accounts hold a saved secret (UserDefaults, no values) so launch-time checks don't open the keychain.
- [[LLMClient]]: the provider-neutral client protocol.
- [[LLMError]]: the user-facing AI and sign-in error type.
- [[LibraryStore]]: the **library** on disk, one folder per capture, including screen recordings (and `LibraryError`).
- [[LoopbackListener]]: one-shot HTTP server on 127.0.0.1 for the OAuth redirect.
- [[Markdown]]: tiny Markdown to HTML converter for guides.
- [[ModelPicker]]: picks the best vision and tool-use model from a provider's list.
- [[OpenAICompatibleClient]]: LLMClient for OpenAI-compatible Chat Completions endpoints.
- [[ProviderKind]]: the provider catalogue with display names and defaults.
- [[ProviderSettings]]: per-provider settings and the LLMClient factory.
- [[RecordingGeometry]]: pure helpers for screen recordings (source rect, even and capped size, file name, recording controls position, placeholder poster) (and `CaptureDelay`).
- [[RecordingHandoff]]: turns a recording's spoken words and key frames into a time-ordered `handoff.md` for a coding agent (and `TranscriptSegment`, `KeyFrame`, `TranscriptWord`, `FrameSample`, `HandoffRecord`).
- [[RGBA]]: the colour value used by markup items.
- [[Renderer]]: draws markup items for the canvas and exported images.
- [[ScrollStitcher]]: joins frames of a scrolling region into one tall image, keeping sticky headers and footers once.
- [[SelectionAdjust]]: pure geometry for resizing and moving a recording area before it starts: handle hit testing, resize with a 16-point minimum, move within bounds (and `SelectionHandle`).
- [[SensitiveDetector]]: auto-redact text detection of secrets and personal data (and `TextMatch`).
- [[SensitiveKind]]: the categories auto-redact detects.
- [[SensitiveRegion]]: one detected sensitive area with its box.
- [[ToolSpec]]: a tool offered to the model (and `ToolCall`).
- [[UIRegionDetector]]: finds toolbars, sidebars, panels and dialogs in a window screenshot.

## Pinpoint

- [[AppDelegate]]: app entry point and coordinator: menus, hotkeys, the capture flow and windows (and `CaptureMode`, `main.swift`); includes scrolling capture and the recording menu, shortcuts and status item.
- [[AppSettings]]: user preferences (UserDefaults) and API keys (Keychain).
- [[AssistantPanel]]: the editor's Assistant tab: assistant actions, AI log and agent prompt (and `LogRow`).
- [[CanvasView]]: the drawing surface for editing markup (and `CenteringClipView`, `CanvasScrollView`).
- [[CaptureService]]: screen and window capture with ScreenCaptureKit and recording stream setup (and `WindowInfo`, `CaptureError`, `RecordTarget`, `RecordingOptions`).
- [[Countdown]]: the countdown panel before a delayed screenshot or recording; Esc or a click cancels.
- [[EditorModel]]: state and actions of the editor for one capture (and `LogEntry`, `pinpointLibraryChanged`).
- [[ExternalDictation]]: detects a running dictation app; lists microphones (and `AudioInputs`).
- [[HotKeyCenter]]: system-wide shortcuts through Carbon.
- [[LibraryModel]]: observable library state: search, ordered selection, auto-name, make guide, and copy or export a recording's handoff.
- [[LibraryView]]: the library grid of capture cards.
- [[MainView]]: SwiftUI content of the main window (and `TopBar`, `ToolStrip`, `EditorActions`, `ShareButton`, `EditorBody`, `EmptyEditor`).
- [[MainWindowController]]: hosts the single main window.
- [[NotePromptView]]: the Add more context? popover for typed or spoken notes (and `LevelMeter`).
- [[PropertiesPanel]]: the editor's Properties sidebar (and `ColorRow`, `NotesList`).
- [[QuickStyle]]: one-click style presets with rendered previews.
- [[RecordingHandoffBuilder]]: builds a recording's handoff on this Mac (macOS 15+): on-device transcript, key-frame JPEGs and `handoff.md` in `<capture>/handoff/`.
- [[RecordingOutline]]: the red frame around a running recording and the floating Stop and elapsed-time controls beside it, both left out of recordings (and `RecordingControls`, `OutlineView`, `FirstClickButton`).
- [[ScreenRecorder]]: screen recording on macOS 15+: the SCStream recorder and the `RecordingController` state machine, which shows the RecordingOutline while recording.
- [[ScrollCaptureSession]]: runs a scrolling capture: outline, controls and the frame loop while the user scrolls.
- [[SelectionOverlay]]: full-screen area and window picker, also used to pick the scrolling capture and recording region, with resize handles and a Record button to adjust a recording area first (and `SelectionResult`, `SelectionView`).
- [[SettingsView]]: the Settings window (and `DisplaysList`).
- [[SpeechDictation]]: built-in on-device speech-to-text for voice notes.
- [[Tool]]: the editor **tool** the user picks.
- [[TrayView]]: the recent-captures tray with search and zoom (and `PlayBadge`, `ZoomControls`).
- [[Workspace]]: state for the single window: editor, library and tray.
- [[ZoomController]]: zoom commands applied to the canvas scroll view.

## Windows only (Pinpoint.Core and Pinpoint.App)

- [[AppController]]: tray app coordinator: taskbar-corner icon, shortcuts, the capture flow and background naming (and `CaptureMode`, `Program`).
- [[UpdateCheck]]: reads the latest GitHub release's version number at most once a day and decides whether it's newer; never downloads (and `ReleaseInfo`).
- [[WindowsIntegration]]: the Start menu shortcut and the start-at-sign-in Run value, both following a moved folder.
- [[AudioMixer]]: mixes system audio and the microphone onto one 48 kHz stereo timeline for a screen recording (and `LinearResampler`, `AudioMath`).
- [[DpapiSecretStore]]: stores API keys and ChatGPT credentials as DPAPI-encrypted files (and `ISecretStore`, `MemorySecretStore`).
- [[KeyValueStore]]: persisted settings in `settings.json` (and `AppPaths`).
- [[ModelDownload]]: the pinned on-device speech model for recording transcripts and its HTTPS download with size and SHA-256 checks (and `TranscriptModelInfo`, `ModelDownloadException`).
- [[RecordingController]]: the screen recording state machine: start, one finish, save on quit or sign-out, keeping an unsaveable video in `Videos\Pinpoint`, and old temp folder cleanup.
- [[RecycleBin]]: sends deleted captures to the Recycle Bin.
- [[VideoFile]]: reads a recording with Media Foundation: length, poster and key frames (cropped to the visible picture) and 16 kHz mono audio for the transcript (and `Bgrx`).
- [[WhisperModel]]: the transcript model on this PC: asks before downloading, shows progress, checks its checksum once per run, and removes it.
- [[WicCodec]]: Windows Imaging Component image codec (and `WpfTextMeasurer`, `Bitmaps`).
- [[WindowsVision]]: on-device OCR and face detection behind `IVisionEngine`.
