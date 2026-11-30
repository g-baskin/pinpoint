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

- [[AppDelegate]] `capture(_:)` counts down before a screenshot; any capture or record shortcut during a countdown cancels it; `applicationShouldTerminate` cancels a running one (`Sources/Pinpoint/AppDelegate.swift:63`, `:196-197`, `:214-220`).
- [[ScreenRecorder]] `RecordingController.record` counts down after the area is picked, and `stopForQuit` cancels it (`Sources/Pinpoint/ScreenRecorder.swift:95-100`, `:146`).

## Windows

No Windows counterpart.

## Related

[[AppDelegate]] · [[ScreenRecorder]] · [[RecordingGeometry]] · [[AppSettings]]

## Sources

- `Sources/Pinpoint/Countdown.swift` (lines 1-105)
