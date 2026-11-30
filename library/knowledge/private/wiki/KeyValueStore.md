---
type: entity
title: "KeyValueStore"
entity: KeyValueStore
kind: class
entity_type: service
target: Pinpoint.Core
path: "windows/src/Pinpoint.Core/Storage.cs"
lines: "8-63"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "95c1534"
created: 2026-11-29
updated: 2026-11-29
depends_on:
  - "[[JSONValue]]"
  - "[[PinpointLog]]"
used_by:
  - "[[AppSettings]]"
  - "[[ChatGPTAccount]]"
tested_by:
  - "windows/tests/Pinpoint.Core.Tests/CoreTests.cs:367 KeyValueStorePersists"
tags:
  - entity
  - windows
  - storage
related:
  - "[[AppSettings]]"
  - "[[DpapiSecretStore]]"
---

# KeyValueStore

## Purpose

Windows only. A small persisted key-value store, the Windows stand-in for UserDefaults (`windows/src/Pinpoint.Core/Storage.cs:19-20`). Also covers `AppPaths`, which says where Pinpoint keeps its own files.

## API

```csharp
public static class AppPaths
{
    public static string DataDir { get; set; }   // %LOCALAPPDATA%\Pinpoint
    public static string SettingsFile { get; }   // settings.json
    public static string SecretsDir { get; }     // Secrets
    public static string LogsDir { get; }        // Logs
}

public sealed class KeyValueStore(string path)
{
    public static KeyValueStore Default { get; set; }
    public JsonValue? Get(string key);
    public string? GetString(string key);
    public bool? GetBool(string key);
    public double? GetDouble(string key);
    public void Set(string key, JsonValue? value);  // null removes
}
```

## Behaviour

- The file is one JSON object, loaded lazily on first access; a read error is logged and leaves the store empty (`Storage.cs:30-44`).
- `Set` updates the value, or removes it when given null, then rewrites the whole file atomically under a lock. Save errors are logged, not thrown (`Storage.cs:53-62`).
- `Default` uses `AppPaths.SettingsFile` (`Storage.cs:28`).

> [!warning] Stored-data identifier
> Changing `AppPaths` orphans users' settings, keys and logs (`Storage.cs:8`; `windows/README.md`).

## Called by

- [[AppSettings]] (Windows) for every preference and the provider list (`windows/src/Pinpoint.App/AppSettings.cs:11-74`).
- [[ChatGPTAccount]] (Windows) takes one alongside its secret store (`windows/src/Pinpoint.Core/ChatGPTPlan.cs:113-115`).

## Related

[[AppSettings]] · [[DpapiSecretStore]] · [[PinpointLog]]

## Sources

- `windows/src/Pinpoint.Core/Storage.cs` (lines 8-63)
