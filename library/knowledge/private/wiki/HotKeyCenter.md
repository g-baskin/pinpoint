---
type: entity
title: "HotKeyCenter"
entity: HotKeyCenter
kind: class
entity_type: service
target: Pinpoint
path: "Sources/Pinpoint/HotKeys.swift"
lines: "4-33"
language: swift
status: developing
partial_scan: false
last_commit_hash: "66349de"
created: 2026-11-27
updated: 2026-11-30
depends_on: []
used_by:
  - "[[AppDelegate]]"
tested_by: []
tags:
  - entity
  - pinpoint
  - app
related:
  - "[[AppDelegate]]"
---

# HotKeyCenter

## Purpose

System-wide shortcuts via Carbon's `RegisterEventHotKey`, which needs no Accessibility permission (`Sources/Pinpoint/HotKeys.swift:4`).

## API (internal)

```swift
final class HotKeyCenter {
    static let shared = HotKeyCenter()
    func register(keyCode: Int, modifiers: Int, id: UInt32, handler: @escaping () -> Void)
}
```

## Behaviour

- Installs one application event handler on first use that dispatches the pressed hotkey's id to its handler on the main queue (`HotKeys.swift:20-32`).
- Registration uses a fixed four-character signature (`OSType(0x504E5054)`) and logs when a hotkey is unavailable, for example already taken (`HotKeys.swift:15-17`).

## Called by

- [[AppDelegate]] `applicationDidFinishLaunching` registers ids 1 to 8, all with Control-Shift: 1 area, 2 window, 3 full screen, 4 library (L), 5 all screens, 6 scrolling capture, 7 record area or window, 8 record full screen (`Sources/Pinpoint/AppDelegate.swift:48-56`).

## Windows

`HotKeyCenter` in `windows/src/Pinpoint.App/HotKeys.cs:8-52`, using `RegisterHotKey` on a hidden message window. `Register` returns false when another app owns the shortcut, and [[AppController]] reports it (`HotKeys.cs:20-34`). [[AppController]] registers ids 1 to 8 with Ctrl+Shift: 1 area, 2 window, 3 screen, 4 library (L), 5 all screens (4), 6 scrolling (5), 7 record area or window (6), 8 record full screen (7); the record shortcuts also stop a recording in progress (`windows/src/Pinpoint.App/AppController.cs:66-76`; `windows/src/Pinpoint.App/AppController.Capture.cs:18-23`).

## Related

[[AppDelegate]]

## Sources

- `Sources/Pinpoint/HotKeys.swift` (lines 4-33)
