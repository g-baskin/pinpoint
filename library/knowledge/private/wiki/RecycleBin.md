---
type: entity
title: "RecycleBin"
entity: RecycleBin
kind: class
entity_type: function
target: Pinpoint.Core
path: "windows/src/Pinpoint.Core/Storage.cs"
lines: "192-239"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "95c1534"
created: 2026-11-29
updated: 2026-11-29
depends_on: []
used_by:
  - "[[LibraryStore]]"
tested_by:
  - "windows/tests/Pinpoint.Core.Tests/CoreTests.cs:274 DefaultTrashOffWindowsKeepsTheFolderRecoverable"
tags:
  - entity
  - windows
  - storage
related:
  - "[[LibraryStore]]"
---

# RecycleBin

## Purpose

Windows only. Sends a deleted capture's folder to the Recycle Bin so it can be restored (`windows/src/Pinpoint.Core/Storage.cs:192-193`).

## API

```csharp
public static class RecycleBin
{
    public static string? Send(string path, string fallbackDir);
}
```

## Behaviour

- On Windows it calls `SHFileOperation` with delete, allow-undo, no confirmation, silent and no error UI, and returns null; a failure or abort throws `IOException` (`Storage.cs:198`, `:221-237`).
- Off Windows it moves the folder into `fallbackDir` with a UTC timestamp suffix and returns the new path (`Storage.cs:199-202`).

## Called by

- [[LibraryStore]] (Windows): its default `Trash` sends to the Recycle Bin, falling back to `<root>/.trash` (`windows/src/Pinpoint.Core/Library.cs:60`, `:123`).

## Related

[[LibraryStore]]

## Sources

- `windows/src/Pinpoint.Core/Storage.cs` (lines 192-239)
