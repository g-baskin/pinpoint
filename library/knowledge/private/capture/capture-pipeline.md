# Capture Pipeline

> Category: Capture | Version: 1.0 | Date: November 2026 | Status: Active

For contributors working on taking screenshots and screen recordings: how a capture request becomes an image through ScreenCaptureKit and the selection overlay, how scrolling capture stitches a long image, how the capture delay counts down, how a screen recording is started, stopped and saved, how a recording's on-device handoff for coding agents is built, how Screen Recording permission failures are handled, what happens to the result afterwards, and how the Windows app does the same with GDI, Windows.Graphics.Capture, Media Foundation and Whisper.

**Related:**
- [`../system/system-overview.md`](../system/system-overview.md)
- [`../analysis/analysis-and-redaction.md`](../analysis/analysis-and-redaction.md)
- [`../editor/markup-and-rendering.md`](../editor/markup-and-rendering.md)
- [`../storage/library-and-handoff.md`](../storage/library-and-handoff.md)
- [`../glossary/glossary.md`](../glossary/glossary.md)
- [`../../../../windows/README.md`](../../../../windows/README.md) (Windows app summary)
- [`../code-graph/flows.md`](../code-graph/flows.md)
- [`../code-graph/windows-graph.md`](../code-graph/windows-graph.md)
- [`../architecture/ADR-2-stored-data-identifiers.md`](../architecture/ADR-2-stored-data-identifiers.md)

---

## Why the screen is frozen first

The interactive capture modes do not stream the live screen while you choose. Instead, `AppDelegate.capture(_:)` (`Sources/Pinpoint/AppDelegate.swift`) takes a still image of every display first and shows the picker on top of those frozen images. What you select is exactly what was on screen when you pressed the shortcut (or when the capture delay ran out), menus and hover states included, and the region you choose is cut straight out of an image that already exists. Recording an area or window uses the same frozen picker to choose what to record; only after the pick does the live screen get recorded.

## Capture modes

`CaptureMode` (defined in `AppDelegate.swift`) has seven cases. The last two are recordings (`isRecording` is true for them) and need macOS 15 or later:

| Mode | Shortcut | What happens |
|---|---|---|
| `area` | Control+Shift+1 | Freeze all displays, show the overlay; drag a region, click a panel or window, or target a whole screen |
| `window` | Control+Shift+2 | Same overlay with `preferWindow: true`: hovering highlights whole windows, and the result is grabbed from the window itself |
| `screen` | Control+Shift+3 | Capture the display under the mouse directly, no overlay |
| `allScreens` | Control+Shift+4 | Capture every display and stitch them into one image, no overlay |
| `scrolling` | Control+Shift+5 | Same overlay in scrolling mode; the pick becomes a live area that is followed while you scroll (see [Scrolling capture](#scrolling-capture)) |
| `recordArea` | Control+Shift+6 | Same overlay in recording mode; the picked area or window is recorded to a video (see [Screen recording](#screen-recording)). Pressing it again stops the recording |
| `recordScreen` | Control+Shift+7 | Record the display under the mouse, no overlay. Pressing it again stops the recording |

`capture(_:)` checks, in order, before anything starts:

1. **A countdown is running.** Any capture or record shortcut cancels it and starts nothing new (see [Capture delay](#capture-delay)).
2. **A record mode.** On macOS 14 it shows "Screen recording needs macOS 15 or later." In the status menu the two record items are disabled and labelled "(Needs macOS 15)". On macOS 15 it asks the `RecordingController`: while recording, the shortcut stops the recording; while starting or finishing it is ignored; only when idle does it carry on.
3. **A scrolling session.** Its own shortcut means Done; every other request waits until it ends.
4. **`capturing` is already true.** The request is ignored.

Screenshot shortcuts are not blocked by a running recording, so you can take stills while recording. `recordScreen` then hands straight to the recorder. Every other mode sets `capturing`, runs the capture delay for screenshots, and only then reads the screen under the mouse, the frontmost app's name (used as the capture's source app) and the list of visible windows, so they describe the screen after the countdown.

```mermaid
flowchart TD
    request[capture mode] --> counting{countdown running?}
    counting -->|yes| cancelCountdown[cancel countdown, start nothing]
    counting -->|no| recMode{record mode?}
    recMode -->|yes, recording or busy| stopOrIgnore[stop the recording, or ignore while starting or finishing]
    recMode -->|no, or recorder idle| busy{scrolling session or capturing already?}
    busy -->|yes| ignore[ignore request]
    busy -->|no, recordScreen| recorder[RecordingController.record]
    busy -->|no, other modes| delay[Countdown for screenshots]
    delay -->|cancelled| reset
    delay -->|done or no delay| kind{mode}
    kind -->|screen| shotScreen[CaptureService.captureScreen of mouse screen]
    kind -->|allScreens| shotAll[CaptureService.captureAllScreens]
    kind -->|area, window, scrolling or recordArea| freeze[captureScreen for every NSScreen]
    freeze --> overlays[one SelectionOverlay per screen]
    overlays --> result{SelectionResult}
    result -->|cancelled| reset[capturing = false]
    result -->|region| cropFrozen[crop frozen image]
    result -->|allScreens| shotAll
    result -->|window in window mode| grabWindow[CaptureService.captureWindow]
    result -->|window in area mode| cropFrozen
    result -->|scrolling| scrollSession[startScrolling]
    result -->|region or window in recording mode| recorder
    scrollSession -->|Done| finish
    grabWindow -->|fails| cropFrozen
    shotScreen --> finish[finishCapture]
    shotAll --> finish
    cropFrozen --> finish
    grabWindow --> finish
    freeze -->|throws| permCheck{isPermissionError?}
    permCheck -->|yes| help[showPermissionHelp]
    permCheck -->|no| alert[error alert]
```

---

## CaptureService

`CaptureService` (`Sources/Pinpoint/CaptureService.swift`) is a main-actor enum wrapping ScreenCaptureKit.

- **`captureScreen(_:)`** asks `SCShareableContent` for on-screen content, finds the `SCDisplay` whose id matches the `NSScreen`, and builds an `SCContentFilter` for that display that excludes Pinpoint's own application, so its windows never appear in the shot. The stream configuration uses the display size times the screen's backing scale factor, shows the pointer only when "Show the pointer in screenshots" (`showPointerInCaptures`, default off) is on, and requests the best capture resolution. `SCScreenshotManager.captureImage` returns the `CGImage`.
- **`captureAllScreens()`** returns a single-screen capture directly when there is one display. Otherwise it captures each screen, places each at its global top-left origin (`cgOrigin`), computes the union rectangle, and draws every shot into one sRGB bitmap at the highest backing scale among the screens, using `Renderer.drawImage` so images are not flipped.
- **`captureWindow(_:scale:)`** finds the `SCWindow` by id and captures it with a desktop-independent window filter, shadows off and the pointer following the same setting. This captures the window's own content, including parts covered by other windows.
- **`recordingSetup(_:options:)`** (macOS 15) builds the content filter and stream configuration for a recording; see [Screen recording](#screen-recording).
- **`visibleWindows()`** reads `CGWindowListCopyWindowInfo` for on-screen windows and keeps only layer 0 windows not owned by Pinpoint, with alpha above 0.01 and both sides larger than 40 points. Each becomes a `WindowInfo` (id, owner name, title, frame in global top-left coordinates). The list is front to back.

## SelectionOverlay

`SelectionOverlay` (`Sources/Pinpoint/SelectionOverlay.swift`) is a borderless window at `.screenSaver` level that covers one screen and joins all Spaces. `AppDelegate` creates one per display, presents all of them, and makes the one under the mouse key so it receives Escape and Return. When any overlay finishes, the delegate dismisses all overlays (a dismissed overlay drops its completion so it never reports) and handles the result.

The overlay's view draws the frozen image, dims everything except the candidate selection and labels it with its pixel size. Without an active drag it also shows an instruction label and a bottom toolbar with Full Screen (F), All Screens (A), Scrolling (S) and Cancel (Esc or right-click) buttons.

With `recording: true` (Control+Shift+6) the overlay is a picker for what to record: the label starts with "Record:", the whole-screen hint says "Click to record", the toolbar keeps only Full Screen and Cancel, and the A and S keys do nothing. Scrolling mode is forced off. A dragged area or a clicked panel is not recorded at once: it can be adjusted first (see [Adjusting a recording area](#adjusting-a-recording-area)). A pick still yields `region` or `window`, which `handleSelection` turns into a recording target instead of a crop.

### How input maps to a result

`SelectionResult` has five cases: `region` (a rect in frozen-image pixels), `window` (a `WindowInfo` plus its visible rect), `allScreens`, `scrolling` (a rect in frozen-image pixels) and `cancelled`. In scrolling mode every pick that would give `region` or `window` gives `scrolling` instead.

| Input | Result |
|---|---|
| Drag at least 4 by 4 points | `region` of the dragged rect (in recording mode, the rect to adjust first) |
| Click on a window | `window` with the window's visible rect |
| Click on a smaller panel inside a window | `region` of that panel (in recording mode, the rect to adjust first) |
| Click within 10 points of a screen edge, on bare desktop, Return, Enter, F or the Full Screen button | `region` covering this whole screen |
| A or the All Screens button | `allScreens` |
| Escape, right-click, other-button click or Cancel | `cancelled` |
| Scroll wheel, Up and Down arrows | Step between bigger and smaller nested regions |
| S or the Scrolling button | Toggle scrolling mode for the next pick (the button stays highlighted while it is on) |
| Return, Enter or the Record button while adjusting a recording area | `region` of the adjusted rect |

### Adjusting a recording area

In recording mode, a drag of at least 4 by 4 points or a click on a smart-selected panel puts the overlay into an adjust state instead of finishing. The area stays highlighted with eight square handles (four corners and four edge midpoints), and the toolbar gains a highlighted Record (Return) button before Full Screen and Cancel. The hints read "Drag the edges to resize or the middle to move · Return to record · Esc to cancel" next to the area and "Adjust the area, then click Record or press Return · Drag outside it to start over · Esc or right-click to cancel" at the top. The crosshair is hidden, and the cursor is an open hand inside the area and a resize cursor along its edges.

| Input while adjusting | Effect |
|---|---|
| Drag a corner or edge (within 8 points) | Resize: only the dragged edges move, each side stays at least 16 points and the area stays on the screen |
| Drag inside the area | Move it, keeping its size, clamped to the screen |
| Drag outside the area | Clear it and start a new drag |
| Return, Enter or Record | Record the adjusted area (`region`) |
| F or Full Screen | Record the whole screen |
| Escape, right-click or Cancel | Cancel |

The geometry is in `SelectionAdjust` (`Sources/PinpointCore/SelectionAdjust.swift`), pure code in PinpointCore with no AppKit, so `SelectionAdjustTests` covers handle hit testing (corners first, then edges), resizing, the 16-point minimum and moving within bounds. Clicking a whole window, an edge or bare desktop, F and Full Screen still record at once, without the adjust step.

### Smart selection inside windows

In area mode, hovering a window does not only offer the whole window. The view calls `UIRegionDetector.detect` on the window's area of the frozen image (cached per window id) and asks the resulting tree for the path of nested regions under the mouse. The highlight starts on the smallest part (a panel, toolbar or dialog), and scrolling up or pressing Up steps out towards the whole window. Parts smaller than 12 points are ignored. In window mode (`preferWindow`) this is skipped and only whole windows are offered. How the detector finds panels is covered in [`../analysis/analysis-and-redaction.md`](../analysis/analysis-and-redaction.md).

### Defensive drawing

Window titles go through `safeLabel`, which strips emoji, control, private-use and joiner characters and truncates to 140 characters; the code notes some titles crashed CoreText. Every rectangle drawn passes `isUsable`, which rejects null, infinite, empty and non-finite rects that would crash `NSBezierPath`.

---

## Scrolling capture

Scrolling capture makes one tall image of something longer than the screen, such as a web page, a chat or a sidebar. Pinpoint does not scroll for you: you scroll by hand while it watches one rectangle of the live screen and joins what it sees. That is why it needs no Accessibility permission, only the Screen Recording permission every capture needs.

### Starting and stopping

Control+Shift+5, the Scrolling Capture menu item (status menu and File menu) or pressing S or the Scrolling (S) button in the selection overlay switches the next pick to scrolling mode. The pick works as usual (drag an area, click a smart-selected panel such as a sidebar, click a window, or take the full screen) and yields `SelectionResult.scrolling` with a pixel rect. `handleSelection` converts it to points and calls `startScrolling`, which creates a `ScrollCaptureSession` (`Sources/Pinpoint/ScrollCaptureSession.swift`) and keeps it in `scrollSession`.

`session.start()` does the following, in order:

1. Takes the first frame with `SCScreenshotManager`, using a display filter that excludes Pinpoint's own windows and a `sourceRect` set to the picked area at the screen's backing scale. A permission or other error surfaces here and gets the same help or alert as a still capture.
2. Shows a click-through dashed outline around the area (it ignores the mouse, so scrolling reaches the page) and a non-activating panel with the current height, a hint and Done and Cancel buttons. Both windows are left out of the frames by the filter.
3. Re-activates the app that was frontmost before the capture, so the trackpad, wheel and keyboard keep acting on the page.
4. Loops: grab the same rectangle, hand the frame to `ScrollStitcher.add` in a detached task, update the panel, sleep about 80 ms. A failed grab shows "Capture paused" and the loop tries again.

Done, or Control+Shift+5 again, calls `finish()`: the loop stops, the stitched image is built and passed to `finishCapture`, so it is saved, copied and opened like any other capture. Cancel discards it. While a session runs, other capture shortcuts are ignored.

### How frames are stitched

`ScrollStitcher` (`Sources/PinpointCore/ScrollStitcher.swift`) is pure image code in PinpointCore, so it is unit-tested without the screen (`Tests/PinpointCoreTests/ScrollStitcherTests.swift`). For each new frame it compares against the last good one:

1. **Changed columns.** It finds the leftmost and rightmost columns whose pixels changed, ignoring a margin on the right (20 points, scaled) where a scrollbar moves. Matching only that band keeps static content beside the scrolling part from hiding the shift.
2. **Row hashes.** Each row within that band gets a hash of its brightness values. A row counts as informative when its brightness range is wide enough; flat background rows match anything and are not counted.
3. **Sticky bands.** Rows that are identical at the top and bottom of both frames are a sticky header and footer. They are excluded from matching.
4. **Best shift.** It tries every vertical shift that leaves enough overlap and scores the share of informative rows that line up. The best score must be at least 0.8; ties go to the smaller shift.
5. **Commit.** New rows below what is already kept are appended to an RGBA canvas. Scrolling back up over known content adds nothing, and scrolling down again resumes where the canvas ends.

`add` reports a `Step`: `started`, `unchanged`, `added(rows)`, `lostTrack` (no good overlap, usually from scrolling too far between frames; the panel asks you to scroll back a little and go slower) or `full` (the 50 million pixel cap was reached; later frames are ignored). `makeImage()` returns the canvas with the last frame's sticky footer appended, so a page footer or input bar appears once, at the bottom.

### Limits

- Vertical scrolling only, downwards from where it starts: rows scrolled back above the first frame are not added, so start at the top.
- The right-edge scrollbar margin (20 points) shrinks to a quarter of the width for narrow regions, so thin panels still match.
- If Screen Recording permission is lost mid-session, the session cancels and shows the permission help.
- No keyboard cancel: the control panel never takes focus. Use Cancel, or ⌃⇧5 / Done to finish.
- Content must move by whole pixels; the match compares exact row hashes, so a shift that blends rows finds no overlap.
- Anything static beside the scrolling part but inside the selection (a fixed sidebar next to a scrolling page, for example) is repeated down the image. Select just the part that scrolls; clicking a smart-selected panel is the easiest way.

---

## Capture delay

The capture delay gives you time to open a menu or hover something before Pinpoint looks at the screen. "Delay before capture" in Settings → Capturing, or the Capture Delay submenu in the status menu, picks None, 3, 5 or 10 seconds (`AppSettings.captureDelay`; `CaptureDelay` in `Sources/PinpointCore/Recording.swift` lists the choices and turns any other stored value into None).

`Countdown` (`Sources/Pinpoint/Countdown.swift`) shows a 180-point panel in the middle of a screen with the seconds left and "Esc or click to cancel". The panel floats at `.screenSaver` level on every Space and becomes key without activating Pinpoint, so Escape reaches it; a click on it also cancels. Each second is announced to VoiceOver. `Countdown.run(seconds:on:)` returns true when it reaches zero and false when cancelled, and only one countdown runs at a time.

When it counts down depends on the kind of capture:

| Kind | Countdown | Screen it appears on |
|---|---|---|
| Screenshots (Control+Shift+1 to 5) | Before the screen is frozen or grabbed, so the overlay or shot shows the screen as it is when the countdown ends | The screen under the mouse when the shortcut was pressed |
| Recordings (Control+Shift+6 and 7) | After the area, window or screen is chosen and before recording starts | The screen being recorded |

Pressing any capture or record shortcut during a countdown cancels it and starts nothing. Quitting cancels it too.

---

## Screen recording

Screen recording saves a video of an area, a window or a whole screen as an `.mp4` in the library. It needs macOS 15 or later because it uses `SCRecordingOutput`, which writes the file for Pinpoint; there is no frame-by-frame encoding in the app. The Windows app records too, but encodes every frame itself; see [Windows screen recording](#windows-screen-recording).

### Starting and stopping

Control+Shift+6 (Record Area or Window) opens the frozen picker in recording mode. Dragging an area or clicking a panel inside a window gives a rectangle you can resize or move before pressing Record or Return, which then records that rectangle of the display (see [Adjusting a recording area](#adjusting-a-recording-area)). Clicking a window records that window on its own at once, and Full Screen or an edge click records the whole display. Control+Shift+7 (Record Full Screen) records the display under the mouse without a picker. Both are also in the status menu and the File menu. The status menu also has a Record Microphone item whose checkmark mirrors `AppSettings.recordMicrophone`; choosing it flips the setting, and `menuNeedsUpdate` refreshes the checkmark each time the menu opens, so a change made in Settings shows up there too. On macOS 14 the item is disabled along with the record items.

While a recording runs, the menu bar icon turns into a red record symbol with the elapsed time (for example `1:05`, updated every second), and the status menu gains a Stop Recording item at the top. Stop Recording, the Stop button beside the recording, or pressing either record shortcut again, stops it. While the file is being saved the item reads "Saving Recording…" and is disabled. Screenshot shortcuts keep working during a recording.

### On screen while recording

When the stream starts, `RecordingController` creates a `RecordingOutline` (`Sources/Pinpoint/RecordingOutline.swift`) with the start time and a stop callback, and closes it as soon as the recording starts finishing. It shows two non-activating panels at `.statusBar` level on every Space, both with `sharingType = .none`, so they never appear in the recording or in screenshots:

- **The outline.** A 3-point red frame drawn just outside the recorded rectangle, clipped to the screen for area and screen recordings. It ignores the mouse. For a window recording it checks the window every 0.2 seconds, moves with it and hides while it is off screen.
- **The controls.** A small HUD panel with a red record dot, the elapsed time (`m:ss`, from `RecordingHandoff.timestamp`, refreshed every 0.5 seconds) and a red Stop button. The button accepts the first click, so one click stops the recording even though Pinpoint isn't the active app; it calls `RecordingController.stop()`, the same as Stop Recording. The time and button have VoiceOver labels.

`RecordingGeometry.controlOrigin` places the controls against the visible frame of the recorded screen (clear of the menu bar and Dock), centred on the recording and kept 4 points inside the screen: 10 points below the recording if they fit, else 10 points above it, else inside its bottom edge, which is where they go for a full-screen recording. They are placed again whenever the outline moves.

### RecordingController

`RecordingController` (`Sources/Pinpoint/ScreenRecorder.swift`) is the only owner of recording state. `AppDelegate` creates it on first use and keeps it in an untyped `recordingBox`, because a stored property can't be limited to macOS 15. Its `onChange` callback redraws the menu bar item on every state change.

```mermaid
stateDiagram-v2
    [*] --> idle
    idle --> countdown: record() with a delay
    idle --> starting: record() without a delay
    countdown --> idle: countdown cancelled
    countdown --> starting: countdown finished
    starting --> idle: setup or start failed
    starting --> recording: stream started
    recording --> finishing: finish(user, quit or failed)
    finishing --> idle: file saved or discarded
```

`record(_:app:delay:)` runs only from `idle`. After the optional countdown it:

1. Reads the recording settings. If "Record the microphone" (or the Record Microphone menu item) is on, it checks microphone access (asking once if macOS never has) and, if access is refused, records without the microphone and says so once the recording has started.
2. Picks a temporary file, `pinpoint-<uuid>/Recording <date> at <time>.mp4` in the temporary folder (`RecordingGeometry.fileName`).
3. Calls `CaptureService.recordingSetup` and starts a `ScreenRecorder` with the result.

A failed start removes the temporary folder and shows the permission help for permission errors, or an error alert otherwise.

### What gets recorded

`CaptureService.recordingSetup(_:options:)` turns a `RecordTarget` into an `SCContentFilter` and `SCStreamConfiguration`:

| Target | Filter | Output size |
|---|---|---|
| `area(rect, screen)` | The display, excluding Pinpoint's own windows, with `sourceRect` set to the picked rectangle in points (`RecordingGeometry.sourceRect`) | The picked rectangle in pixels, capped |
| `window(info, screen)` | A desktop-independent filter on that window, shadow ignored | The window frame times the screen's backing scale, capped |
| `screen(screen)` | The display, excluding Pinpoint's own windows | The display size times the backing scale, capped |

Every output size goes through `RecordingGeometry.cappedPixelSize`: a size whose long edge is over 1920 pixels (`RecordingGeometry.maxRecordingEdge`) is scaled down to fit, keeping the aspect ratio, which saves encoding work on large and Retina displays. H.264 also needs even dimensions, so `RecordingGeometry.evenPixelSize` then rounds each side down to an even number of at least 2. Frames are captured at up to 30 per second at the best resolution, with a queue depth of 5. They arrive as 4:2:0 YUV (`kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange`, ITU-R 709-2 color matrix, sRGB color space), the format the H.264 encoder takes, so no frame has to be converted from BGRA and each pixel moves 12 bits instead of 32 (`Sources/Pinpoint/CaptureService.swift:191-207`). The pointer is shown when "Show the pointer in recordings" (`showPointerInRecordings`, default on) is on. "Record system audio" (default on) adds the computer's sound, leaving out Pinpoint's own; "Record the microphone" (`recordMicrophone`, default on) adds the microphone, so a spoken explanation ends up in the file and in the [handoff](#handoff-for-coding-agents) transcript. Pinpoint's own windows, such as its main window, are left out of area and screen recordings.

`ScreenRecorder` wraps one `SCStream` with an `SCRecordingOutput` that writes `.mp4` with H.264. It also attaches no-op stream outputs for screen, audio and microphone, since some setups fail to record without them. ScreenCaptureKit calls it on its own queues; it forwards a stream error, a recording failure and "file finished" to the controller on the main actor.

### One way to finish

Every way a recording ends goes through `finish(_:)`, with a reason of `user` (Stop Recording, the Stop button or the shortcut), `failed` (the stream stopped with an error or the recording output failed) or `quit`. It runs once: the state moves to `finishing` and later calls are ignored.

1. It closes the outline and controls. For `user` and `quit` it stops the stream; a failed stream has already stopped.
2. It waits up to 5 seconds for `recordingOutputDidFinishRecording`. A stream error that arrives while finishing also ends the wait.
3. It keeps the file only if `AVURLAsset` finds a video track whose duration is above zero (`isPlayable`). That keeps a partial recording cut short by an error.
4. For a playable file it reads a poster frame (at 0 or 0.5 seconds) and calls `LibraryStore.createRecording`.
5. It resets to `idle` and removes the temporary folder before showing any alert, so a dialog never holds the recorder in `finishing`.

| Reason | Playable file | No playable file |
|---|---|---|
| `user` | Saved | Alert: the recording didn't produce a playable video, nothing was saved |
| `failed` | Saved, then a notice: "Recording stopped early: … Saved what was recorded." | Permission help for permission errors, otherwise an alert that nothing was saved |
| `quit` | Saved, no alert | Logged only |

A save error is shown as an alert, except when quitting, where it is only logged.

### Quitting during a recording

`applicationShouldTerminate` cancels any countdown, and if the controller holds a recording (`starting`, `recording` or `finishing`) it returns `.terminateLater` and calls `stopForQuit`. From `recording` or `finishing` that runs `finish(.quit)`, waits up to 10 seconds for `idle`, then replies so the app quits. From `starting` it waits for the start to finish, then saves and quits; if the start fails it quits straight away.

### Saving to the library

`LibraryStore.createRecording(movingVideoAt:poster:width:height:name:sourceApp:)` (`Sources/PinpointCore/Library.swift`) builds the capture in a hidden `.staging-<uuid>` folder inside the library root and renames it to the capture's `<uuid>` folder only after every file is written. The library list only reads folders named by a UUID, so a staging folder is never shown. The folder holds:

- `recording.mp4`, moved in from the temporary file;
- `original.png`, the poster frame, or a dark placeholder at the recorded size when no frame could be read (`RecordingGeometry.placeholderPoster`);
- `thumb.jpg`, made from the same image;
- `meta.json`, whose optional `video` field names the video file. Older `meta.json` files without it still load, and `CaptureMeta.isRecording` is false for them.

A missing or empty source file is rejected. If any step fails, the video is moved back to where it came from and the staging folder is removed, so a half-made capture never appears. Search, naming and guides keep working because a recording still has an `original.png`.

### Recordings in the library

The library and the tray show a play badge on recordings. Opening one (double-click, the tray, or "Play Recording" in the context menu) plays it in the default video player instead of the editor. Dragging it out and "Copy File Path" use the video (`LibraryStore.shareURL`); "Copy Preview Image" copies the poster. Two more context menu items appear only for recordings, "Copy for AI agent" and "Export Handoff Folder…"; both are described in the next section.

### Handoff for coding agents

A video is hard to hand to a coding agent, so after every recording Pinpoint turns it into something an agent can read: a time-ordered markdown timeline of key frames and what was said. It all happens on this Mac. The transcript comes from on-device speech recognition and nothing is sent to an AI provider. The work is split the usual way: `RecordingHandoff` (`Sources/PinpointCore/RecordingHandoff.swift`) holds the pure, tested logic (joining words into lines, picking frames, writing the markdown), while `RecordingHandoffBuilder` (`Sources/Pinpoint/RecordingHandoffBuilder.swift`, macOS 15 or later) does the AVFoundation and Speech work.

```mermaid
flowchart TD
    imported[recordingImported] --> build["RecordingHandoffBuilder.build (detached, utility)"]
    build --> staging["create handoff.tmp-uuid/frames"]
    staging --> transcribe[transcribe]
    transcribe --> hasAudio{audio tracks?}
    hasAudio -->|no| noteNoAudio[note: no audio]
    hasAudio -->|yes| speechOk{speech allowed and on-device available?}
    speechOk -->|no| noteSpeech[note: why not]
    speechOk -->|yes| mix[mix every audio track into a temp m4a]
    mix --> recognize["SFSpeechURLRecognitionRequest, on-device only"]
    recognize --> segments[RecordingHandoff.segments]
    noteNoAudio --> segments
    noteSpeech --> segments
    segments --> sample["sample frames about once a second at 64 px"]
    sample --> pick[RecordingHandoff.pickKeyFrames]
    pick --> grab["grab picked frames, JPEG, long edge 1568"]
    grab --> write["write transcript.json, handoff.json, handoff.md"]
    write --> swap["replace handoff/ with the staging folder"]
    swap --> notify["post .pinpointLibraryChanged"]
```

**When it runs.** `recordingImported` calls `RecordingHandoffBuilder.shared.build(id, store:)` as its last step. The build runs in a detached utility-priority task. The builder keeps one task per capture: a second request for the same capture joins the running task instead of starting another. When the task ends, successfully or not, the builder forgets it and posts `.pinpointLibraryChanged`. A failure is only logged (`PinpointLog.storage`); there is no alert, because nobody asked for the handoff yet.

**Transcript.** All audio tracks (system audio and the microphone may be separate tracks) are put into one `AVMutableComposition` and exported as a temporary `pinpoint-handoff-<uuid>.m4a`, which is removed afterwards. `SFSpeechURLRecognitionRequest` reads it with `requiresOnDeviceRecognition` and punctuation on, using the Mac's language and falling back to US English. A small delegate collects the words of every final result, since long audio can produce several. `RecordingHandoff.segments` joins the words into lines, starting a new line after a pause longer than 1.2 seconds or once a line runs 12 seconds. If there is no transcript, the handoff carries a note saying why:

| Situation | Note |
|---|---|
| No audio track | The recording has no audio; turn on Record Microphone in the menu bar menu |
| Speech recognition not allowed | Speech recognition is off for Pinpoint (macOS asks once, on the first build, if it never has) |
| No on-device recognizer for the language | On-device recognition isn't available for this Mac's language |
| The audio couldn't be mixed | The recording's audio couldn't be read |

A recognition error with no words is logged and leaves no note, so the markdown says nothing was said.

**Key frames.** An `AVAssetImageGenerator` samples the video about once a second (the step grows for long videos so there are at most 600 samples, plus one just before the end) at 64 pixels, and each sample becomes a 16 by 16 grayscale signature. `RecordingHandoff.pickKeyFrames` then chooses the times worth keeping:

- the first and last sample always;
- every sample whose signature differs from the last kept change by more than 0.06 (measuring against the last change, not the previous sample, means slow scrolling still adds up to a change);
- the sample nearest the start of each spoken line, ranked just below real changes so each line tends to keep its screen;
- at least 2 seconds apart and at most 24 frames, keeping the largest changes first.

A second generator grabs the chosen times at full quality, capped at a long edge of 1568 pixels (a size coding agents accept without resizing), and writes them as JPEGs named `NNNN-m-ss.jpg`.

**Files and the swap.** Everything is written into a staging folder, `<capture>/handoff.tmp-<uuid>/`, then moved into place as `<capture>/handoff/`, replacing an older handoff. If any step throws, the staging folder is removed and an existing handoff is left alone. The folder holds:

- `frames/`, the key frame JPEGs;
- `transcript.json`, the spoken lines with start and end times in seconds;
- `handoff.json`, a `HandoffRecord` (name, app, length, lines, frames and the transcript note) from which the markdown can be written again with other paths;
- `handoff.md`, with absolute paths to the frames and the video.

`handoff.md` starts with the name, app, length, video path and counts, a one-line instruction to read the timeline in order, and the transcript note if there is one. The timeline lists frames (`**0:12** ![Screen at 0:12](...)`) and quoted lines (`**0:12–0:15** "..."`) sorted by time, a frame before a line at the same second. Paths with spaces or parentheses are wrapped in angle brackets so the image links still work.

**Copy for AI agent** (`LibraryModel.copyForAgent`) puts `handoff.md` on the clipboard as text, ready to paste into a coding agent that can read local files. If the handoff is missing or still being built, the status line says "Preparing handoff…" and the copy waits for the build (`RecordingHandoffBuilder.markdownURL` starts one or joins the running one). A recording made before this feature gets its handoff the first time this is used.

**Export Handoff Folder…** (`LibraryModel.exportHandoff`) asks for a destination with a save panel, makes sure the handoff exists, and writes a self-contained copy: `frames/`, `transcript.json`, the video and a fresh `handoff.md` written from `handoff.json` with relative paths. If the destination already exists (the save panel has already asked), the old folder goes to the Trash rather than being deleted. The new `handoff.md` is then shown in Finder.

Both items need macOS 15; on older systems they only show a status message.

---

## Screen Recording permission

macOS requires Screen Recording permission for ScreenCaptureKit, for screenshots and recordings alike. Pinpoint deliberately does not prompt at launch. When a capture or a recording's start throws, `AppDelegate` logs the error with the preflight result and calls `CaptureService.isPermissionError`, which treats an error as a permission problem when it is a `CaptureError`, has code -3801 (the user declined) or when `CGPreflightScreenCaptureAccess()` reports no access.

For permission errors `showPermissionHelp()` runs:

```mermaid
sequenceDiagram
    participant Del as AppDelegate
    participant CS as CaptureService
    participant OS as macOS
    participant User

    Del->>CS: showPermissionHelp()
    CS->>OS: CGRequestScreenCaptureAccess() (prompts once if never asked)
    CS->>User: alert "Pinpoint needs to restart to see the screen"
    alt Restart Pinpoint
        CS->>OS: shell waits 1.5 s, then reopens the app bundle
        CS->>OS: NSApp.terminate
    else Open System Settings
        CS->>OS: open Privacy_ScreenCapture settings pane
    else Cancel
        CS-->>Del: nothing
    end
```

The alert explains that macOS only applies a new grant after the app restarts, so the first button is "Restart Pinpoint". `relaunch()` starts a shell that waits 1.5 seconds and reopens the bundle, then terminates the app, avoiding a race with the quitting process. If that helper can't be launched, it shows a "Couldn't restart Pinpoint" alert asking the user to quit and reopen, and does not quit. The request call never resets an existing grant. Permission is tied to the bundle id and the signing requirement in `scripts/build-app.sh` (see [ADR-2](../architecture/ADR-2-stored-data-identifiers.md)).

Other errors show a standard `NSAlert`.

The microphone has its own permission, asked for only when a recording starts with "Record the microphone" on. Since that setting is on by default, the question normally comes with the first recording. Refusing it does not stop the recording: it goes ahead without the microphone, and a notice explains where to allow it in System Settings → Privacy & Security → Microphone.

---

## After a still capture or import

On macOS, area, window, screen, all-screens and completed scrolling captures converge on `AppDelegate.finishCapture`; Windows uses `AppController.Finish`. Those methods and the image import handlers (`openImage` / `OpenImage`) call `publishStill` / `PublishStill`. The controllers pass the protection and custom-term settings to `StillCapturePublication` and hold the capture-in-progress flag until completion. Imports use the filename as the provisional name, never auto-copy and open in the editor. Unreadable or uncreatable files are collected into one error report after the batch.

| Stage | Protection off | **Redact sensitive info before automatic copy (on-device)** on |
|---|---|---|
| Prepare and save, off the UI thread | Save the original, thumbnail and metadata. No publication scan. | Run on-device OCR and face detection with the custom redact terms. Prepare a new image with opaque black masks, save the original separately, then use the normal Library save to store the editable masks and flattened preview. |
| Automatic clipboard write | If requested for a screenshot, publish the original image pixels. | Only when requested and the masks and preview saved successfully, publish the flattened pixels, never the original or an original file reference. The Mac adapter prepares PNG; Windows prepares a bitmap and PNG before calling the clipboard. |
| Open the editor | Follow the screenshot auto-open setting; imports open regardless. | In addition, if protection cannot finish or a requested copy fails, open the saved capture for review and explain that the original is still in the Library. |
| Background naming | OCR without faces for local search and a suggested name; optional AI name and tags. | Keep local search and offline naming, but skip automatic AI naming for captures and imports, regardless of whether copying was requested or succeeded. |

If the scan fails, returns no readable text or matches, yields unusable geometry, or cannot produce a valid flattened image, no clipboard write is attempted. A mask-save or encoding failure also blocks the write. A clipboard write error is logged and does not fall back to the original; an OS write failure is not a guarantee that the previous clipboard contents survived. If creating the Library entry fails, publication stops and the error is reported. See [protected stills](../analysis/analysis-and-redaction.md#protected-stills-redaction-before-automatic-copy) for the scan and mask rules and the [macOS](../code-graph/flows.md#still-publication) and [Windows](../code-graph/windows-graph.md#still-publication) flow diagrams for source references.

**Review the copied image before sharing.** OCR can miss a secret even when it finds another match. This setting governs new stills, not manual sharing or existing Library entries.

Background naming runs separately from publication. If the capture is still open, the update keeps a name the user has changed and only fills tags if there are none. macOS does this in `postProcess` using a detached utility task and a final main-actor metadata write; Windows uses `PostProcess`, a worker task and the dispatcher.

A recording takes a shorter path through `recordingImported(_:poster:)`: the library is told it changed and, if "open editor after capture" is on, the video opens in the default player. Nothing is copied to the clipboard and auto-redact does not run. When there is a real poster frame, `postProcess` runs on it; for a recording, an offline name found in the poster's text becomes "Recording: <name>", and when no text is found the provisional name ("<app> recording <date>") stays. An AI name, when on, replaces either. Finally it starts the [handoff build](#handoff-for-coding-agents) in the background.

Settings and their defaults live in `Sources/Pinpoint/AppSettings.swift`; see [`../storage/library-and-handoff.md`](../storage/library-and-handoff.md). Editing the capture is covered in [`../editor/markup-and-rendering.md`](../editor/markup-and-rendering.md).

---

## Windows

The Windows app follows the same flow, with the same seven modes, the same frozen-screen overlay, the same capture delay and the same [still-publication steps](#after-a-still-capture-or-import). Screenshots use GDI and need no permission (`windows/src/Pinpoint.App/ScreenCapture.cs`); recordings use Windows.Graphics.Capture and encode every frame in the app (see [Windows screen recording](#windows-screen-recording)). The flow lives in `AppController.Capture`, `OnSelection` and `Finish` (`windows/src/Pinpoint.App/AppController.Capture.cs:14-171`, with `PublishStill` in `AppController.Publishing.cs:11-37`), and the recording side in `StartRecording` and `RecordingImported` (`AppController.Recording.cs:11-24`).

`Capture` checks the same things in the same order as on macOS: a running countdown is cancelled and nothing starts; a record shortcut stops a running recording and is ignored while the recorder is counting down, starting or finishing; a scrolling session takes its own shortcut as Done; a capture already in progress wins (`AppController.Capture.cs:17-26`). Ctrl+Shift+7 (`RecordScreen`) then hands the display under the mouse straight to the recorder. Every other mode runs the capture delay for screenshots before it freezes or grabs the screen.

### Taking the picture

The app is per-monitor DPI aware (`app.manifest`), so every rectangle in `ScreenCapture` is in physical pixels in virtual-screen coordinates.

| macOS | Windows (`ScreenCapture.cs`) |
|---|---|
| `captureScreen` with ScreenCaptureKit | `CaptureMonitor`: `BitBlt` with `CAPTUREBLT` from the screen device context over the monitor's bounds |
| `captureAllScreens` draws each display into one bitmap | `CaptureAll`: one `BitBlt` of the whole virtual screen, laid out as in Windows display settings; gaps between displays stay black |
| `captureWindow` with a desktop-independent filter | `CaptureWindow`: `PrintWindow` with `PW_RENDERFULLCONTENT`, cropped from the window rect (which includes an invisible resize border) to the visible frame. It returns nothing if the result is all black, which some GPU-drawn apps produce, and the caller then crops the frozen screen instead |
| `visibleWindows` from `CGWindowListCopyWindowInfo` | `VisibleWindows`: `EnumWindows`, front to back, skipping hidden, minimised, tool, cloaked, untitled and Pinpoint's own windows and anything 40 pixels or smaller; the frame comes from DWM's extended frame bounds |
| The pointer is drawn when "Show the pointer in screenshots" is on | `Screenshot` and `ScreenshotAll` (`ScreenCapture.cs:55-81`): with the setting off they are `CaptureMonitor` and `CaptureAll`. With it on, each display comes from `PointerShot.Capture` (`ScreenRecorder.cs:756-804`), which takes one Windows.Graphics.Capture frame with the cursor in it, since GDI leaves the pointer out. If that fails or no frame arrives within 2 seconds, the error is logged and that display falls back to GDI |

The setting is `showPointerInScreenshots` (default off) on Windows; the macOS key is `showPointerInCaptures`. The screen and all-screens modes and the frozen picker for screenshots go through `Screenshot`; the frozen picker for a recording always uses plain GDI, because the pointer would only get in the way there.

The source app name for a capture is the foreground window's process description, or its process name (`ForegroundAppName`). Screen captures run on a background task so the UI stays responsive.

### Overlay

`SelectionOverlay` (`windows/src/Pinpoint.App/SelectionOverlay.cs`) is a borderless, topmost WPF window per display, placed with `SetWindowPos` in physical pixels and placed again if Windows changes its DPI. The one under the mouse gets keyboard focus. Input, results (`SelectionResult.Region`, `Window`, `AllScreens`, `Scrolling`, `Cancelled`), smart selection with `UIRegionDetector` (cached per window handle) and title cleaning (`SafeLabel`) match the macOS overlay. For "All screens" picked from the overlay, the app waits 120 ms so the overlays are gone before grabbing the live screens.

With `recording: true` (Ctrl+Shift+6) the overlay is the same picker for what to record as on macOS: the hints say "Record:", All Screens and Scrolling are hidden, and a dragged area or clicked panel enters an adjust state with eight square handles and a highlighted Record (Enter) button. Dragging a handle resizes, dragging inside moves and dragging outside starts over; Enter or Record records the adjusted area, and Enter or F without an area records the whole screen. The geometry is the shared `SelectionAdjust` (`windows/src/Pinpoint.Core/Recording.cs:83-145`, a port of the Swift type with the same 8-point handle tolerance and 16-point minimum side), so the core tests cover it. `OnSelection` turns a pick into a `RecordTarget` (`windows/src/Pinpoint.App/ScreenRecorder.cs:19-32`): a region covering the whole frozen screen becomes `Screen`, any other region becomes `Area` (in pixels relative to its monitor) and a clicked window becomes `Window`, with that window's owner as the source app (`AppController.Capture.cs:68-84`).

### Scrolling capture

`ScrollCaptureSession` (`windows/src/Pinpoint.App/ScrollCaptureSession.cs`) works like the macOS session and uses the same shared `ScrollStitcher` from the core (`windows/src/Pinpoint.Core/ScrollStitcher.cs`). It grabs the area with `CaptureRect` about every 80 ms, keeps its dashed outline and control panel out of the frames with `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`, makes the outline click-through and the panel non-activating, and hands focus back to the window that was in front with `SetForegroundWindow`. The scrollbar margin is 20 pixels times the display's scale. Ctrl+Shift+5 or Done finishes; other capture shortcuts wait until the session ends.

### Capture delay

"Delay before capture" in Settings → Capturing and the Capture Delay submenu in the tray menu pick None, 3, 5 or 10 seconds (`AppSettings.CaptureDelay`, normalised by the shared `CaptureDelay` in `Recording.cs:69-77`). `Countdown` (`windows/src/Pinpoint.App/Countdown.cs`) is a small topmost window with the seconds left and "Esc or click to cancel"; it is excluded from capture with `WDA_EXCLUDEFROMCAPTURE`, so it never appears in a recording or a screenshot. Screenshots count down before the screen is frozen or grabbed, on the display under the mouse; recordings count down after the target is picked, on the recorded display (`RecordingController.Record`). Any capture or record shortcut during a countdown cancels it, and so does quitting.

---

## Windows screen recording

Windows has no counterpart to `SCRecordingOutput`, so the Windows app builds the video itself: Windows.Graphics.Capture delivers GPU frames, the GPU's video processor crops, scales and converts them, and Media Foundation encodes H.264 and AAC into an `.mp4`. The user-facing behaviour copies macOS: the same shortcuts, adjustable area, red outline with Stop and elapsed time, microphone default, save-what-you-can on failure, library badge and handoff. It needs Windows 10 version 2004 or later (`GraphicsCaptureSession.IsSupported`). The recording code was read from source; it was not run for this guide.

### Starting and stopping

Ctrl+Shift+6 (Record Area or Window) opens the frozen picker in recording mode; Ctrl+Shift+7 (Record Full Screen) records the display under the mouse. Both are also tray menu items, next to a Record Microphone item whose check mark mirrors `AppSettings.RecordMicrophone`. While a recording runs, the tray icon turns into a red dot, its tooltip reads "Pinpoint is recording m:ss" (updated every second) and a bold Stop Recording item appears at the top of the tray menu; while saving it reads "Saving Recording…" and is disabled (`AppController.UpdateRecordingUI`, `AppController.Recording.cs:36-65`). Stop Recording, the Stop button beside the recording or either record shortcut again stops it. Screenshot shortcuts keep working.

```mermaid
sequenceDiagram
    actor user as User
    participant controller as AppController
    participant overlay as SelectionOverlay
    participant rc as RecordingController
    participant countdown as Countdown
    participant recorder as ScreenRecorder
    participant outline as RecordingOutline

    user->>controller: Ctrl+Shift+6 or Ctrl+Shift+7
    alt recorder is Recording
        controller->>rc: Stop
    else recorder busy
        controller-->>user: ignored
    end
    opt Ctrl+Shift+6
        controller->>overlay: freeze displays with GDI, recording mode
        user->>overlay: pick, adjust, Record or Enter
        overlay->>controller: Region or Window
    end
    controller->>rc: Record(target, app, delay)
    opt delay above zero
        rc->>countdown: Run(delay, recorded display)
        countdown-->>rc: false when cancelled, back to Idle
    end
    rc->>recorder: new ScreenRecorder(target, options, temp path)
    rc->>recorder: Start on a background thread (Task.Run)
    recorder-->>rc: started, or an exception
    rc->>outline: new RecordingOutline(target, startedAt, Stop)
    opt microphone note
        rc-->>user: tray notice
    end
```

### RecordingController

`RecordingController` (`windows/src/Pinpoint.App/RecordingController.cs`) is the only owner of recording state and runs on the UI thread. Its states are `Idle`, `Countdown`, `Starting`, `Recording` and `Finishing`, the same as the macOS controller's state diagram above, and its `Changed` event redraws the tray icon and menu. `Record` (`RecordingController.cs:37-80`) runs only from `Idle`; after the optional countdown it reads the pointer, system audio and microphone settings into `RecordingOptions`, picks a temporary file `pinpoint-<guid>\<RecordingGeometry.FileName>` in the temp folder, and awaits `ScreenRecorder.Start` on a thread-pool thread, which is a multithreaded (MTA) apartment as the WinRT and Media Foundation objects expect. A failed start disposes the recorder, removes the temporary folder and shows "Couldn't start recording" with the reason. A recorder error that arrives while still starting is held and finishes the recording as failed as soon as it has started.

### Inside ScreenRecorder

`ScreenRecorder` (`windows/src/Pinpoint.App/ScreenRecorder.cs:41-312`) owns one recording. The file also holds the classes it is built from: `Gpu`, `VideoScaler`, `Mp4Writer`, `AudioInput`, `CaptureInterop` and `PointerShot`.

```mermaid
flowchart TD
    start[ScreenRecorder.Start] --> gpu["Gpu: hardware D3D11 device with video support, multithread protected"]
    gpu --> wrap["CaptureInterop.WrapDevice: WinRT IDirect3DDevice via CreateDirect3D11DeviceFromDXGIDevice"]
    wrap --> item["CaptureInterop.ForMonitor or ForWindow: GraphicsCaptureItem for the HMONITOR or HWND"]
    item --> size["RecordingGeometry.CappedPixelSize of the source rect"]
    size --> writer["Mp4Writer: sink writer, H.264 Main plus optional AAC"]
    writer --> pool["Direct3D11CaptureFramePool.CreateFreeThreaded, cursor from the pointer setting"]
    pool --> frame[FrameArrived on a capture thread]
    frame --> resized{content size changed?}
    resized -->|yes| recreate[recreate the pool, drop this frame]
    resized -->|no| scaler["VideoScaler.Convert: crop, scale, letterbox with FitRect, BGRA to NV12 in a fresh texture"]
    scaler --> latest[keep as the latest frame]
    latest --> due{at least 1/30 s since the last written frame?}
    due -->|yes| writeVideo[Mp4Writer.WriteVideo]
    due -->|no| idle["idle timer every 100 ms writes it when due, and repeats it after 1 s without frames"]
    idle --> writeVideo
    writeVideo --> gpuPath{GPU path set up?}
    gpuPath -->|yes| dxgi[DXGI surface buffer to the hardware encoder]
    gpuPath -->|no| memory[copy NV12 to system memory]
```

**Video.** `Gpu` (`ScreenRecorder.cs:394-426`) creates a hardware Direct3D 11 device with BGRA and video support and turns on multithread protection, because Media Foundation uses the device from its own threads; a PC without Direct3D 11 video support gets "This PC's graphics driver can't record video". The same device feeds Windows.Graphics.Capture (through the WinRT wrapper), the video processor and the encoder, so frames stay on the GPU. The output size is the source rectangle (the picked area clipped to the display, or the whole monitor or window) through `RecordingGeometry.CappedPixelSize` (`windows/src/Pinpoint.Core/Recording.cs:22`), which caps the long edge at 1920 pixels and rounds each side to an even number, as on macOS. `VideoScaler` (`ScreenRecorder.cs:429-494`) uses the D3D11 video processor to crop the source rectangle, scale it into the rectangle `RecordingGeometry.FitRect` gives (letterboxed on black when the aspect ratio differs, which happens when a recorded window is resized mid-recording) and convert BGRA to NV12, writing a new texture every frame because the encoder may still be reading the previous one.

**Encoding.** `Mp4Writer` (`ScreenRecorder.cs:500-689`) opens a Media Foundation sink writer for an MPEG-4 container with hardware transforms allowed and a DXGI device manager for the shared device, so a hardware H.264 encoder can take the NV12 textures directly. The video is H.264 Main profile at 30 frames per second with a bitrate of width × height × 3, kept between 2 and 12 Mbit/s. If the GPU path cannot be set up, it logs the reason, deletes the partial file and opens the writer again without the device manager; each frame is then copied from the GPU into system memory for a software encoder. Frames are written at most 30 a second, timestamped from one `Stopwatch` clock. A still screen sends no frames, so an idle timer repeats the last frame once a second to keep seeking smooth, and stopping writes the last frame once more up to the moment Stop was pressed.

**Audio.** With "Record system audio" (default on) `AudioInput` wraps an NAudio `WasapiLoopbackCapture`; with "Record the microphone" (default on) it wraps a `WasapiCapture` of the default microphone (`ScreenRecorder.cs:315-391`). Each input converts its buffers to stereo float, resamples them to 48 kHz with `LinearResampler` and writes them into the shared `AudioMixer` (`windows/src/Pinpoint.Core/AudioMix.cs`) at the position the recording's clock gives. Because both sources are placed by that one clock, a loopback source that goes quiet (Windows sends nothing while no sound plays) leaves silence instead of pulling later sound earlier; a source more than 50 ms behind jumps ahead and one more than 200 ms ahead has the chunk dropped. A pump thread reads the mix every 20 ms, 250 ms behind the clock so every input's latest chunk has arrived, converts it to 16-bit PCM and hands it to the writer as 48 kHz stereo AAC at 192 kbit/s. The mixer, resampler and sample conversion are pure core code covered by `windows/tests/Pinpoint.Core.Tests/RecordingTests.cs`.

**When the microphone is blocked.** If the microphone can't be opened or started, which is what happens when Windows privacy settings block desktop apps from it, the recording carries on without it and `MicrophoneNote` is set. Once recording, the controller shows it as a tray notice: "Recording without the microphone: Windows didn't let Pinpoint use it, or there isn't one. Check Settings → Privacy & security → Microphone, and that desktop apps may use it." A failed system audio input is only logged.

**Failures.** A capture item that closes (the recorded window closed or the display disconnected) or any exception on a capture, timer or audio thread is reported once through `Failed`, which the controller turns into a `Failed` finish.

### On screen while recording

`RecordingOutline` (`windows/src/Pinpoint.App/RecordingOutline.cs`) shows two topmost, non-activating windows, both excluded from capture with `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` through `Native.MakeOverlay`, so neither appears in the recording or in screenshots. The frame is a click-through red border 3 DIPs thick drawn just outside the recorded rectangle and kept on the display for area and screen recordings. The controls are a dark rounded panel with a red dot, the elapsed time (`RecordingHandoff.Timestamp`, refreshed every 0.5 seconds) and a Stop button that calls `RecordingController.Stop`; the time and the button have UI Automation names. `RecordingGeometry.ControlOrigin` places the controls against the work area of the recorded display, below the recording if they fit, else above, else inside its bottom edge. For a window recording the outline checks the window every 200 ms, moves with it and hides while it is hidden or minimised.

### One way to finish

Every end goes through `RecordingController.End`, which starts `Finish` with a reason of `User`, `Failed` or `Quit` only from `Recording`, and otherwise hands back the save already in progress, so a caller such as quitting can wait for it (`RecordingController.cs:89-96`, `125-168`).

1. It moves to `Finishing` and closes the outline.
2. It disposes the recorder on a background thread. `Stop` ends the capture session, stops the audio inputs and the pump, writes the remaining audio and the final frame, and finalises the file; `Dispose` then releases the writer and the GPU, so the file is closed and can be moved.
3. `VideoFile.Probe` (`windows/src/Pinpoint.App/VideoFile.cs:97-111`) opens the file with a Media Foundation source reader: it is playable when it has a video stream with a duration above zero, and the poster is the frame at 0 seconds (or 0.5 seconds).
4. For a playable file it calls `LibraryStore.CreateRecording` with the provisional name "<app or Screen> recording <date and time>".
5. If the file isn't playable, or the library rejects it, `Rescue` moves a non-empty video out of the temporary folder into `Videos\Pinpoint\` (adding a GUID to the name if one is already there), because unreadable here doesn't always mean worthless.
6. It resets to `Idle` and removes the temporary folder before showing any message, then hands the new capture to `RecordingImported`.

| Reason | Playable and saved | Not playable, or the save failed |
|---|---|---|
| `User` | Saved | "Recording failed" (or "Couldn't save the recording to the library"), saying where the video was kept or that nothing was saved |
| `Failed` | Saved, then the notice "Recording stopped early: … Saved what was recorded." | "Recording stopped" with the reason and where the video was kept, or that nothing was saved |
| `Quit` | Saved, no message | Rescued if possible and logged only |

**Quitting.** The tray's Quit Pinpoint calls `AppController.Quit`. If the controller is counting down it cancels the countdown; if it holds a recording (`Starting`, `Recording` or `Finishing`) it calls `StopForQuit`, which waits for the whole save, however long moving a large file takes, and only then shuts the app down. From `Starting` it waits for the start to complete, then saves and quits.

**Signing out.** When Windows signs out or shuts down, `Program` handles `SessionEnding` by saving the open editor and calling `RecordingController.SaveForSessionEnd`, which cannot wait: it finishes the file, probes it and adds it to the library on the calling thread, rescuing it to `Videos\Pinpoint\` if that fails, with no dialogs and no handoff (the handoff is built the first time Copy for AI agent or Export Handoff Folder… is used). Temporary `pinpoint-<guid>` folders left behind by a recording that never finished are deleted at the next launch once they are a day old (`RecordingController.CleanUpOldTempFolders`, started from `AppController.Start`).

### After a recording

`RecordingImported` (`AppController.Recording.cs:16-24`) raises `LibraryChanged`, opens the video in the default video player if "open editor after capture" is on (otherwise it shows a "Recording saved" tray notice), runs `PostProcess` on the poster and starts the handoff build. For a recording, `PostProcess` names it "Recording: <name>" when the poster's OCR finds a name, keeps the provisional name when it doesn't, and lets an AI name replace either, as on macOS. Nothing goes on the clipboard and auto-redact does not run. How the capture folder is written and how the library shows recordings is in [`../storage/library-and-handoff.md`](../storage/library-and-handoff.md).

### Handoff for coding agents on Windows

`RecordingHandoffBuilder` (`windows/src/Pinpoint.App/RecordingHandoffBuilder.cs`) builds the same `handoff/` folder as macOS, with the shared rules in `windows/src/Pinpoint.Core/RecordingHandoff.cs` (a port of the Swift type: same line breaking, key-frame picking, 1568-pixel frames, file names and markdown). The difference is speech recognition: Windows has no on-device recognizer Pinpoint can point at a file, so it transcribes with Whisper through Whisper.net, using a model it downloads once, with the user's consent.

```mermaid
flowchart TD
    imported[RecordingImported] --> build["RecordingHandoffBuilder.Build (one task per capture)"]
    build --> readAudio["VideoFile.ReadSpeechAudio: first audio stream, 16 kHz mono"]
    readAudio --> hasAudio{audio stream?}
    hasAudio -->|no| noteNoAudio[note: no audio]
    hasAudio -->|silent| noWords[no words, no note]
    hasAudio -->|yes| normalize[AudioMath.Normalize]
    normalize --> ensure["WhisperModel.EnsureAsync on the UI thread"]
    ensure --> installed{model installed?}
    installed -->|yes| transcribe["Whisper.net, language auto"]
    installed -->|"no, never declined"| ask[ask once to download]
    installed -->|no, declined before| noteDeclined[note: model not downloaded]
    ask -->|yes| download["ModelDownload: pinned revision, size and SHA-256 checked"]
    ask -->|no| noteDeclined
    download -->|ok| transcribe
    download -->|failed or cancelled| noteFailed[note: download failed]
    transcribe --> segments[RecordingHandoff.Segments]
    noteNoAudio --> segments
    noWords --> segments
    noteDeclined --> segments
    noteFailed --> segments
    segments --> sample["VideoFile.Sample about once a second at 64 px"]
    sample --> pick[RecordingHandoff.PickKeyFrames]
    pick --> grab["VideoFile.FrameAt, JPEG, long edge 1568"]
    grab --> write["transcript.json, handoff.json, handoff.md in handoff.tmp-guid"]
    write --> swap["replace handoff/ with the staging folder"]
    swap --> notify[AppController.RaiseLibraryChanged]
```

**Audio.** `VideoFile.ReadSpeechAudio` (`VideoFile.cs:197`) reads the file's first audio stream (system audio and the microphone are already mixed into one track) and resamples it to 16 kHz mono, the rate Whisper expects. Audio whose peak is near zero is treated as nothing said, with no note, because Whisper tends to invent words for silence. Otherwise `AudioMath.Normalize` raises a quiet recording's peak to about -1 dB, at most 30 times louder.

**The model.** `WhisperModel.EnsureAsync` (`windows/src/Pinpoint.App/WhisperModel.cs:33-58`) returns at once when `ggml-base.bin` is in `%LOCALAPPDATA%\Pinpoint\Models\` with the expected size. Otherwise, after a recording, it asks "Add transcripts to recordings?", explaining the one-time 148 MB download from Hugging Face and that recordings and voice stay on the PC. A "no" is remembered in `declinedTranscriptModel` and not asked again after later recordings; Settings → Recording has Download model and Remove model buttons for changing that. `ModelDownload.DownloadAsync` (`windows/src/Pinpoint.Core/TranscriptModel.cs:53-93`) fetches the file over HTTPS from a URL pinned to one repository revision, refuses a redirect away from HTTPS, writes to `ggml-base.bin.part`, stops if more bytes arrive than expected, checks the exact size and the SHA-256 in `TranscriptModelInfo.Base`, and only then renames it into place; anything that doesn't match is deleted. A progress window with Cancel shows while it downloads.

**Transcribing.** Before native code first loads the model in a run, `WhisperModel.VerifyOnce` checks its SHA-256 again, since a file of the same size could have been swapped; a mismatch fails the transcript and asks for the model to be removed and downloaded again in Settings. Whisper.net then runs the model on half the processor cores with automatic language detection. Segments marked as non-speech (a no-speech probability above 0.6, or text in brackets such as `[BLANK_AUDIO]`) are dropped, and each remaining segment becomes a timed `TranscriptWord` for `RecordingHandoff.Segments`. When there is no transcript, the handoff carries one of the `TranscriptNotes`: no audio, model not downloaded, model download failed, audio unreadable, or transcription failed.

**Frames and files.** Key frames, the staging folder, the files written and the swap into `handoff/` follow the macOS rules described in [Handoff for coding agents](#handoff-for-coding-agents), with `VideoFile.Sample` and `VideoFile.FrameAt` reading frames through Media Foundation and `Bitmaps.EncodeJpeg` writing them. A failure is only logged. Copy for AI agent and Export Handoff Folder… are described in [`../storage/library-and-handoff.md`](../storage/library-and-handoff.md).

### Permission

There is no Screen Recording step on Windows. A screenshot that fails shows "Couldn't capture the screen" with the error message and is logged. There is no relaunch helper. The microphone is governed by Windows privacy settings; when it is blocked the recording continues without it and says so, as described above.

### After a Windows still capture

Windows uses the [same publication policy](#after-a-still-capture-or-import). `Finish` opens the capture for review when protection blocks the result, regardless of the editor auto-open setting, and shows a review notification. Otherwise, with auto-open disabled, the tray notification distinguishes a saved capture from one that was both saved and copied.
