---
type: entity
title: "Countdown"
entity: Countdown
kind: enum
entity_type: class
target: Pinpoint
path: "Sources/Pinpoint/Countdown.swift"
lines: "3-105"
language: swift
status: developing
partial_scan: false
last_commit_hash: "cfaed51"
created: 2026-11-30
updated: 2026-11-30
depends_on: []
used_by:
  - "[[AppDelegate]]"
  - "[[ScreenRecorder]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - capture
related:
  - "[[AppDelegate]]"
  - "[[ScreenRecorder]]"
  - "[[RecordingGeometry]]"
---

# Countdown (and CountdownPanel, CountdownView)

## Purpose

The small countdown shown before a delayed screenshot or recording. Esc, a click on it, or `cancel()` stops it (`Sources/Pinpoint/Countdown.swift:3-5`). The delay choices come from `CaptureDelay` (see [[RecordingGeometry]]).

## API (internal)

```swift
@MainActor
enum Countdown {
    static var isRunning: Bool
    static func run(seconds: Int, on screen: NSScreen) async -> Bool
    static func cancel()
}
```

Grouped private types: `CountdownPanel: NSPanel` (`Countdown.swift:47-76`) and `CountdownView: NSView` (`:78-105`).

## Behaviour

- `run` returns true when the countdown reaches zero and false when it is cancelled; zero or fewer seconds return true at once. Starting a new run cancels any earlier one (`Countdown.swift:13-29`).
- A 1 s timer on the main run loop in `.common` mode ticks the number down and ends at zero (`Countdown.swift:23-27`, `:33-36`). `end` stops the timer, hides the panel and resumes the waiter once (`:38-44`). `isRunning` is true while a waiter is pending (`:11`).
- The panel is a 180 pt borderless, non-activating panel centred on the given screen, at screen-saver level, on all Spaces and over full-screen apps (`Countdown.swift:50-65`). It can become key so it gets Esc, and posts each number as a high-priority accessibility announcement (`:67-75`).
- The view cancels on any mouse down or Esc (key code 53), accepts the first click, and draws the number with the hint "Esc or click to cancel"; its accessibility label reads "Capture countdown, N seconds. Press Escape or click to cancel." (`Countdown.swift:82-104`).

## Called by

- [[AppDelegate]] `capture(_:)` counts down before a screenshot; any capture or record shortcut during a countdown cancels it; `applicationShouldTerminate` cancels a running one (`Sources/Pinpoint/AppDelegate.swift:65`, `:208-209`, `:226-232`).
- [[ScreenRecorder]] `RecordingController.record` counts down after the area is picked, and `stopForQuit` cancels it (`Sources/Pinpoint/ScreenRecorder.swift:95-100`, `:146`).

## Windows

`Countdown` in `windows/src/Pinpoint.App/Countdown.cs:14-105`, a static class with the same API: `IsRunning`, `Run(seconds, monitor)` returning true at zero and false when cancelled, and `Cancel()` (`Countdown.cs:22-28`, `:78`).

- The window is 180 DIP, topmost, centred on the given monitor and scaled by its DPI. It is excluded from capture with `WDA_EXCLUDEFROMCAPTURE`, so it never lands in the screenshot it counts down to (`Countdown.cs:43-63`).
- Esc or a left click cancels; the hint reads "Esc or click to cancel" and the number is an assertive live region named "Capture countdown, N seconds. Press Escape or click to cancel." (`Countdown.cs:37-42`, `:64-65`, `:80-86`).
- A completed countdown waits 150 ms before returning so the window is off screen before anything is captured (`Countdown.cs:72-75`).
- Callers: [[AppController]] `Capture` counts down before a screenshot and cancels a running countdown on any capture or record shortcut; `Quit` cancels it (`windows/src/Pinpoint.App/AppController.Capture.cs:16-17`, `:34-36`; `windows/src/Pinpoint.App/AppController.cs:151-161`). [[RecordingController]] `Record` counts down after the area is picked, and `StopForQuit` cancels it (`windows/src/Pinpoint.App/RecordingController.cs:40-46`, `:104`).

## Related

[[AppDelegate]] · [[ScreenRecorder]] · [[RecordingGeometry]] · [[AppSettings]]

## Sources

- `Sources/Pinpoint/Countdown.swift` (lines 1-105)
