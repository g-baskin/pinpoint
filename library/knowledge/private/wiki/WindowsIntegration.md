---
type: entity
title: "WindowsIntegration"
entity: WindowsIntegration
kind: class
entity_type: service
target: Pinpoint.App
path: "windows/src/Pinpoint.App/WindowsIntegration.cs"
lines: "10-200"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "a76463e"
created: 2026-12-01
updated: 2026-12-01
depends_on:
  - "[[PinpointLog]]"
used_by:
  - "[[AppController]]"
  - "[[SettingsView]]"
tested_by:
  - "windows/tests/Pinpoint.App.Tests/WindowsIntegrationTests.cs"
tags:
  - entity
  - windows
  - app
related:
  - "[[AppSettings]]"
  - "[[AppController]]"
---

# WindowsIntegration

## Purpose

Windows only. Gives the installer-free app a Start menu entry and an optional start at sign-in, both in the user's profile, and keeps them pointing at `Pinpoint.exe` if its folder is moved (`windows/src/Pinpoint.App/WindowsIntegration.cs:10-14`).

## API (internal)

```csharp
internal static class WindowsIntegration
{
    public const string RunKey;              // Software\Microsoft\Windows\CurrentVersion\Run (under HKCU)
    public const string StartupApprovedKey;  // ...\Explorer\StartupApproved\Run, Task Manager's on/off state
    public const string ValueName;           // "Pinpoint"
    public static string StartMenuShortcutPath { get; }  // %APPDATA%\Microsoft\Windows\Start Menu\Programs\Pinpoint.lnk
    public static string? ExePath { get; }

    public static string RunCommand(string exe);
    public static string? ExeOf(string? command);
    public static bool SamePath(string? a, string? b);
    public static bool PointsTo(string? command, string exe);
    public static bool IsDisabledByUser(byte[]? approved);
    public enum LinkAction { None, Create, Update, Delete }
    public static LinkAction Decide(bool wanted, bool exists, string? target, string exe);

    public static bool StartWithWindows { get; }
    public static bool SetStartWithWindows(bool on);
    public static string? GetRunValue(string keyPath);
    public static void SetRunValue(string keyPath, string? command);
    public static bool RefreshRunValue(string keyPath, string exe);

    public static string? ShortcutTarget(string lnk);
    public static void WriteShortcut(string lnk, string exe);
    public static LinkAction SyncShortcut(string lnk, bool wanted, string exe);
    public static void Sync(bool startMenuShortcut);
}
```

## Behaviour

- `ExePath` is the running process only when it is `Pinpoint.exe`, so a test runner or `dotnet` host never registers itself; every writer returns early without it (`WindowsIntegration.cs:24-25`).
- Start with Windows has no settings key: the Run value is the source of truth. `StartWithWindows` is true when the value exists and Task Manager hasn't marked it disabled (an odd first byte in `StartupApproved\Run`). `SetStartWithWindows(true)` writes the quoted exe path and clears a Task Manager "disabled" mark, so the box means what it says; `false` removes the value. Registry errors are logged and reported as false (`WindowsIntegration.cs:66-103`).
- `RefreshRunValue` rewrites an existing Run value that points elsewhere (a moved folder) and leaves a missing one alone (`WindowsIntegration.cs:120-126`).
- Shortcuts are read and written through the shell's `ShellLink` COM object (`IShellLinkW` and `IPersistFile`, declared in `Native.cs:115-144`): target the exe, working folder its folder, icon from the exe (`WindowsIntegration.cs:131-165`).
- `Decide` creates a missing shortcut, rewrites one that points elsewhere, and when the setting is off deletes the shortcut only if it points to this exe, so another copy's or program's shortcut stays (`WindowsIntegration.cs:60-62`).
- `Sync` runs both refreshes and logs what changed; [[AppController]] calls it on a background thread at launch and when `StartMenuShortcut` changes (`WindowsIntegration.cs:182-199`).

## Called by

- [[AppController]] `SyncWindowsIntegration` (launch and `StartMenuShortcut` changes).
- [[SettingsView]] (Windows, `SettingsWindow.WindowsSection`) reads `StartWithWindows` and calls `SetStartWithWindows`.

## Related

[[AppController]] · [[AppSettings]] · [[SettingsView]]

## Sources

- `windows/src/Pinpoint.App/WindowsIntegration.cs` (lines 10-200)
- `windows/src/Pinpoint.App/Native.cs` (lines 115-144)
- `windows/tests/Pinpoint.App.Tests/WindowsIntegrationTests.cs`
