# Library and Handoff

> Category: Storage | Version: 1.0 | Date: November 2026 | Status: Active

For contributors touching anything Pinpoint writes to disk: the library's folder-per-capture layout and search, the guide folders GuideBuilder produces, handoff text and export folders, the settings kept in UserDefaults, and where the Windows app keeps the same data, including recordings, their handoffs and the transcript model.

**Related:**
- [`../editor/markup-and-rendering.md`](../editor/markup-and-rendering.md)
- [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md)
- [`../ai/agent-and-providers.md`](../ai/agent-and-providers.md)
- [`../analysis/analysis-and-redaction.md`](../analysis/analysis-and-redaction.md)
- [`../glossary/glossary.md`](../glossary/glossary.md)
- [`../../../../windows/README.md`](../../../../windows/README.md) (Windows app summary)
- [`../architecture/ADR-1-library-folder-per-capture.md`](../architecture/ADR-1-library-folder-per-capture.md)
- [`../architecture/ADR-2-stored-data-identifiers.md`](../architecture/ADR-2-stored-data-identifiers.md)

---

## Why plain folders

Pinpoint has no database. Each capture is a folder of ordinary files under `~/Pictures/Pinpoint/`, which makes the library easy to back up, search and open outside the app, and means one broken capture cannot damage the others ([ADR-1](../architecture/ADR-1-library-folder-per-capture.md)). The root path is a fixed identifier: moving it needs a launch-time migration ([ADR-2](../architecture/ADR-2-stored-data-identifiers.md)).

## On-disk layout

`LibraryStore` (`Sources/PinpointCore/Library.swift`) creates its root on init, defaulting to `LibraryStore.defaultRoot`, which is `Pictures/Pinpoint` in the user's home folder.

```
~/Pictures/Pinpoint/
  <UUID>/
    original.png     untouched screenshot, written once by create()
    rendered.png     image with markup and crop, written by save() when given a render
    thumb.jpg        long edge at most 480 px, JPEG quality 0.8
    meta.json        CaptureMeta, pretty-printed, sorted keys, ISO 8601 dates
  Guides/
    <title> <timestamp>/
      guide.md
      guide.html
      images/step-1.png ...
```

The folder name is the capture's UUID string. `loadAll()` lists the root, keeps only entries whose name parses as a UUID and whose `meta.json` decodes, and sorts newest first by `created`. The `Guides` folder is skipped because its name is not a UUID.

### CaptureMeta

`CaptureMeta` is everything known about a capture, encoded as `meta.json`. Its field names, and those of `Annotation` inside it, are a stored format: renaming them breaks existing libraries unless decoding stays backward compatible.

```swift
public struct CaptureMeta: Codable, Identifiable, Equatable, Sendable {
    public var id: UUID
    public var created: Date
    public var modified: Date
    public var name: String
    public var tags: [String]
    public var ocrText: String
    public var summary: String?
    public var sourceApp: String?
    public var width: Int
    public var height: Int
    public var annotations: [Annotation]
    public var crop: CGRect?
    public var aiNamed: Bool
}
```

### Write paths

```mermaid
flowchart TD
    capture[finishCapture or openImage] --> publish[publishStill]
    publish --> create[create: folder, original.png, thumb.jpg, meta.json]
    create -->|protected still with valid masks and render| save
    editorSave[EditorModel.save] --> save[save: modified date, rendered.png, thumb.jpg from render, meta.json]
    postProcess[background OCR and naming] --> writeMeta[writeMeta: meta.json only]
    analysisDone[editor analysis fills ocrText] --> writeMeta
    autoTag[Library Auto-name] --> writeMeta
    trash[Move to Trash] --> delete[delete: folder to the Trash]
```

| Method | Writes |
|---|---|
| `create(image:name:sourceApp:)` | New folder, `original.png`, thumbnail from the original, `meta.json` |
| `save(_:rendered:)` | Sets `modified`; if a render is passed, `rendered.png` and a thumbnail from the render; then `meta.json` |
| `writeMeta(_:)` | `meta.json` only, atomically, under a lock so background and main-thread writers do not interleave |
| `delete(_:)` | Moves the whole folder to the Trash (`trashItem`), so deletion is recoverable from Finder |

Image files go through `ImageFiles.write` (`Sources/PinpointCore/ImageIO.swift`), which encodes with ImageIO and writes atomically. `bestImage(_:)` returns `rendered.png` when it exists and the original otherwise; copying, dragging out of the library and guides use it.

For a protected still, `publishStill` creates the entry from the original and then passes the black-box annotations and flattened image to the existing `save` method. The thumbnail and `rendered.png` reflect the masks after a successful save; neither rewrites `original.png`. This also applies to protected imports on both platforms. The original and locally recognised text can still contain sensitive information. Manual sharing still uses its existing image and file selection rules; see [still publication](../capture/capture-pipeline.md#after-a-still-capture-or-import).

### Search

`LibraryStore.search(_:query:)` splits the query on spaces and keeps captures where **every** word appears, case-insensitively, in a combined text of name, source app, summary, OCR text and tags (each tag included both as `#tag` and `tag`). OCR text comes from on-device analysis ([`../analysis/analysis-and-redaction.md`](../analysis/analysis-and-redaction.md)), so words inside screenshots are searchable.

`LibraryModel` (`Sources/Pinpoint/LibraryView.swift`) is the main-actor view model. It reloads all metas on a background task, filters with `search`, caches thumbnails in an `NSCache`, and reloads whenever `pinpointLibraryChanged` is posted. Its `selection` is an ordered list: the order captures are picked in becomes the step order of a guide. Move to Trash counts failed `delete` calls and reports "Moved N to Trash; M couldn't be moved: <reason>"; Auto-name skips a capture whose AI call or `writeMeta` fails and appends "Last error: …" to its final status.

---

## Guides

A guide is a step-by-step document made from several captures in order. `LibraryModel.makeGuide()` builds a `GuideStep` (best image, name, OCR text) for each selected capture and writes into `<library root>/Guides`.

```mermaid
sequenceDiagram
    participant Lib as LibraryModel
    participant As as Assistants
    participant GB as GuideBuilder
    participant FS as Finder and browser

    Lib->>Lib: steps from selection order
    alt AI configured
        Lib->>As: writeGuide(steps)
        As-->>Lib: Markdown with {{image N}}
        Note over Lib: on error, fall back to basic guide
    else no AI
        Lib->>GB: fallbackMarkdown(steps, "How to: first capture name")
    end
    Lib->>GB: write(markdown, steps, title, Guides folder)
    GB-->>Lib: new folder
    Lib->>FS: open guide.html, reveal guide.md
```

`GuideBuilder.write` (`Sources/PinpointCore/Assistants.swift`) creates a folder named after the title (unsafe path characters replaced, first 60 characters) plus an ISO 8601 timestamp with colons replaced, writes every step image to `images/step-N.png`, replaces each `{{image N}}` with a Markdown image link, appends any image the model forgot to place, and writes `guide.md`. It then writes `guide.html` using a small built-in Markdown converter (`Markdown.toHTML`: headings, paragraphs, lists, images, links, bold, italics, inline code, with HTML escaping) and a simple embedded stylesheet. The guide title comes from the first `# ` heading in the Markdown, or the fallback title.

---

## Handoff

A handoff is one capture's notes and markup written as text for a coding agent or a teammate. `Handoff.markdown(meta:annotations:imagePath:ocr:)` (`Sources/PinpointCore/Handoff.swift`) produces:

```
## Screenshot: <name>
Image: <path>
Size: <w>×<h> px · App: <source app>

### Notes (numbers match the badges on the image)
1. Arrow pointing at “Save” (x 812, y 440)
   <note text, or (no note)>

Other markup: Outlined area around “Billing” (...); ...

Summary: <summary, if any>
```

Noted items are listed in badge-number order (the same numbering `Renderer.noteNumbers` draws). `describe` names what each item points at: its kind phrase, nearby OCR text (text inside the item's box, or the closest line within about 120 pixels of its point), its position, and the label for callouts and text. Items without notes appear on one "Other markup" line, except blur and redact items, which are left out. With no notes it says "(No notes added.)".

The editor offers two ways to send it (`Sources/Pinpoint/EditorModel.swift`, Handoff menu in `Sources/Pinpoint/MainWindow.swift`):

| Action | Result |
|---|---|
| Copy for AI agent | Saves first, then copies the Markdown with the absolute path of the capture's `rendered.png` |
| Export handoff folder | Saves, asks for a parent folder, creates `<name> handoff/` with `screenshot.png` (flattened), `screenshot-with-notes.png` (with the notes panel) and `notes.md` (the Markdown with a relative image path plus an embedded image link), then reveals `notes.md` in Finder |

The two image-copy items in the same menu copy pictures, not text; see [`../editor/markup-and-rendering.md`](../editor/markup-and-rendering.md).

---

## Settings in UserDefaults

`AppSettings` (`Sources/Pinpoint/AppSettings.swift`) is a main-actor singleton that writes each preference to `UserDefaults.standard` as it changes. API keys and ChatGPT tokens are not here; they are in the Keychain ([`../ai/agent-and-providers.md`](../ai/agent-and-providers.md)). The UserDefaults domain is the bundle id, which is a fixed identifier ([ADR-2](../architecture/ADR-2-stored-data-identifiers.md)).

| Key | Type | Default | Meaning |
|---|---|---|---|
| `provider` | String | `chatgpt` | Selected provider |
| `providers` | JSON data | One `ProviderSettings` per provider with its defaults | Model and base URL per provider |
| `chatgptAutoMigrated` | Bool | Set on first run | One-time switch of the ChatGPT model to `auto` |
| `autoNameWithAI` | Bool | true | AI name and tags after capture, when AI is configured |
| `copyAfterCapture` | Bool | true | Put the capture on the clipboard |
| `openEditorAfterCapture` | Bool | true | Open the capture in the editor |
| `autoRedactOnCapture` | Bool | false | Blur sensitive items when the editor opens |
| `askForContext` | Bool | true | Offer a note prompt after drawing an arrow or shape |
| `listenOnPrompt` | Bool | true | Start dictation when that prompt opens |
| `dictationSource` | String | `auto` | `auto`, `external` or `builtin` |
| `micUID` | String | Empty (system default) | Microphone for built-in dictation |
| `customRedactTerms` | String | Empty | Comma or newline separated terms matched against recognised text |

`Sources/PinpointCore/ChatGPTPlan.swift` adds `chatgptHostId` (stable sign-in host id) and `chatgptModelCache` with `chatgptModelCacheDate` (the plan's model list, cached for a day). The main window's frame is saved by AppKit under the autosave name `PinpointMain` (`Sources/Pinpoint/MainWindow.swift`).

---

## Windows

The Windows app keeps the same folder-per-capture library in C# (`windows/src/Pinpoint.Core/Library.cs`), and its `meta.json` uses the same format as the macOS app, so the field names above are a stored format on both platforms (`StoreJson` in `Json.cs` writes upper-case UUIDs and ISO 8601 dates).

```
%USERPROFILE%\Pictures\Pinpoint\
  <UUID>\
    original.png
    rendered.png
    thumb.png        long edge at most 480 px (PNG, not JPEG)
    meta.json
    recording.mp4    recordings only; named by meta.json "video"
    handoff\         recordings only: frames\, transcript.json, handoff.json, handoff.md
  .staging-<guid>\   hidden while CreateRecording builds a recording; never listed
  Guides\
    <title> <timestamp>\  guide.md, guide.html, images\step-N.png
```

| Topic | Windows behaviour | Where |
|---|---|---|
| Library root | The Pictures folder, falling back to `%USERPROFILE%\Pictures`, plus `Pinpoint` | `LibraryStore.DefaultRoot`, `Library.cs:52-61` |
| Thumbnail | `thumb.png` instead of `thumb.jpg` | `Library.cs:74`, `110` |
| Delete | Moves the folder to the Recycle Bin with `SHFileOperation`; off Windows (tests), into a `.trash` folder under the root. The library reports "Moved N to the Recycle Bin" | `RecycleBin` in `Storage.cs:193-238`, `LibraryModel.Delete` |
| Image files | Encoded and decoded through `IImageCodec`; the app plugs in `WicCodec` (Windows Imaging Component), and the core has a plain PNG codec for tests. Writes are atomic (`AtomicFile`) | `Images.cs`, `windows/src/Pinpoint.App/Imaging.cs:77-102` |
| Library view model | `LibraryModel` reloads, searches with the shared `LibraryStore.Search`, keeps selection order for guides and runs Auto-name | `windows/src/Pinpoint.App/LibraryModel.cs` |
| Guides | `GuideBuilder.Write` is shared; the app opens `guide.html` in the default browser and selects `guide.md` in File Explorer | `LibraryModel.MakeGuide` |
| Handoff | `Handoff.Markdown` is shared. Copy for AI agent, Copy file path and Export handoff folder work as on macOS; the export folder is revealed in File Explorer | `windows/src/Pinpoint.App/EditorModel.cs:365-402` |
| Recordings | `CreateRecording` stages and renames the folder as on macOS, with the video, the poster (or a placeholder) as `original.png`, `thumb.png` and `meta.json` whose `Video` field is written as `"video"`, the same key the Mac app reads. A missing or empty video is rejected with `LibraryException`, and on failure the video is moved back and the staging folder removed | `LibraryStore.CreateRecording`, `windows/src/Pinpoint.Core/Library.cs:117-146` |
| Video and share paths | `VideoPath` returns the file named by `video` only if it is a plain file name in the capture folder; `SharePath` is the video for recordings and the best image otherwise, used by drag-out, Copy File Path and Show in File Explorer | `Library.cs:172-181` |

### Recordings in the Windows library

Recordings get a play badge on their thumbnail and card and are announced as "Recording: <name>" to screen readers (`windows/src/Pinpoint.App/MainWindow.cs`). Opening one plays it in the default video player instead of the editor, and a recording whose video is missing reports that in the status line (`Workspace.Open`, `windows/src/Pinpoint.App/LibraryModel.cs:261-268`). The context menu for a recording has Play Recording, Copy for AI agent, Export Handoff Folder…, Copy Preview Image, Copy File Path and Show in File Explorer.

| Action | Result | Where |
|---|---|---|
| Copy for AI agent | Copies `handoff.md` as text, with absolute paths to the frames and the video. If the handoff is missing or still building, the status line says "Preparing handoff…" and the copy waits for the build, so a recording made before handoffs existed gets one the first time | `LibraryModel.CopyForAgent`, `LibraryModel.cs:99-113`; `RecordingHandoffBuilder.MarkdownPath` |
| Export Handoff Folder… | Asks for a parent folder, makes sure the handoff exists, and writes `<name> handoff\` with `frames\`, `transcript.json`, the video and a fresh `handoff.md` written from `handoff.json` with relative paths, then selects it in File Explorer. If that folder already exists, it asks before moving the old one to the Recycle Bin | `LibraryModel.ExportHandoff`, `LibraryModel.cs:116-144`; `RecordingHandoffBuilder.Export` |

How the recording and its handoff are built is in [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md#windows-screen-recording).

### Settings, secrets and logs

| macOS | Windows |
|---|---|
| UserDefaults | `%LOCALAPPDATA%\Pinpoint\settings.json`, a JSON object written atomically on every change by `KeyValueStore` (`Storage.cs:20-63`) |
| Keychain service `app.pinpoint.apikeys` | `%LOCALAPPDATA%\Pinpoint\Secrets\<account>.bin`, one file per key or token, each encrypted with Windows DPAPI for the current Windows account (`DpapiSecretStore`, `Storage.cs:95-144`). Credential Manager is not used because sign-in tokens exceed its size limit |
| None (macOS transcribes with the system's speech recognition) | `%LOCALAPPDATA%\Pinpoint\Models\ggml-base.bin`, the Whisper speech model for recording transcripts. It is only downloaded after the user agrees, checked against a pinned size and SHA-256, and can be removed in Settings → Recording (`WhisperModel.ModelPath`, `windows/src/Pinpoint.App/WhisperModel.cs:14`) |
| Unified logging | `%LOCALAPPDATA%\Pinpoint\Logs\pinpoint.log`, rolled over to `pinpoint.log.1` past 2 MB (`windows/src/Pinpoint.Core/Log.cs`); the tray menu's Open Log Folder opens it |

`AppSettings` (`windows/src/Pinpoint.App/AppSettings.cs`) uses the same key names as the macOS table, with two differences: there is no `micUID` (Windows dictation always uses the default microphone) and `dictationSource` is `auto` or `builtin`. It also stores the capture and recording settings `captureDelay` (0, 3, 5 or 10), `showPointerInRecordings` (default true), `recordSystemAudio` (default true) and `recordMicrophone` (default true) under the macOS key names, plus two keys of its own: `showPointerInScreenshots` (default false; the macOS key is `showPointerInCaptures`) and `declinedTranscriptModel` (set when the user says no to the transcript model download, so it isn't asked after every recording). API keys use the provider's raw value as the account name, and ChatGPT sign-in uses `chatgpt.credentials` and `chatgpt.registration`, as on macOS. These paths are fixed identifiers like those in [ADR-2](../architecture/ADR-2-stored-data-identifiers.md): changing them needs a migration.
