---
type: entity
title: "DpapiSecretStore"
entity: DpapiSecretStore
kind: class
entity_type: service
target: Pinpoint.Core
path: "windows/src/Pinpoint.Core/Storage.cs"
lines: "65-190"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "95c1534"
created: 2026-11-29
updated: 2026-11-29
depends_on:
  - "[[KeyValueStore]]"
  - "[[PinpointLog]]"
used_by:
  - "[[AppSettings]]"
  - "[[ChatGPTAccount]]"
tested_by:
  - "windows/tests/Pinpoint.Core.Tests/CoreTests.cs:382 MemorySecretStoreDeletesOnEmpty"
tags:
  - entity
  - windows
  - storage
related:
  - "[[Keychain]]"
  - "[[AppSettings]]"
  - "[[ChatGPTAccount]]"
---

# DpapiSecretStore

## Purpose

Windows only. Stores API keys and ChatGPT sign-in tokens, one file per secret, encrypted with Windows DPAPI for the current Windows account. It is the Windows stand-in for [[Keychain]] (`windows/src/Pinpoint.Core/Storage.cs:95-100`), and also covers `ISecretStore`, `SecretStore` and `MemorySecretStore`.

## API

```csharp
public interface ISecretStore
{
    string Get(string account);              // "" when missing
    bool Set(string value, string account);  // empty value deletes; false if it couldn't save
}

public static class SecretStore { public static ISecretStore Default { get; set; } }
public sealed class MemorySecretStore : ISecretStore { }
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore(string dir) : ISecretStore { }
```

## Behaviour

- `SecretStore.Default` is a `DpapiSecretStore` over `AppPaths.SecretsDir` (`%LOCALAPPDATA%\Pinpoint\Secrets`) on Windows, and an in-memory store elsewhere so the core builds and tests on any OS (`Storage.cs:75-79`, `:15`).
- Each account maps to `<account>.bin`, with characters other than ASCII letters, digits, `.`, `-` and `_` replaced by `_` (`Storage.cs:107-112`).
- Values are encrypted with `CryptProtectData` using the fixed entropy `app.pinpoint.secrets` and no UI (`Storage.cs:103`, `:152`, `:165-189`). Files are written atomically (`Storage.cs:135`).
- `Get` returns `""` when the file is missing or can't be read or decrypted, and logs the error (`Storage.cs:114-127`). `Set` with an empty value deletes the file (`Storage.cs:134`).
- Credential Manager isn't used because sign-in tokens exceed its 2.5 KB limit (`Storage.cs:97`).

> [!warning] Stored-data identifier
> Changing `AppPaths.DataDir`, the file naming or the entropy orphans users' saved keys unless a migration is added (`windows/README.md`, "Where data lives").

## Called by

- [[AppSettings]] (Windows) `ApiKey` and `SetApiKey`, keyed by the provider's raw name (`windows/src/Pinpoint.App/AppSettings.cs:92-99`).
- [[ChatGPTAccount]] (Windows) for `chatgpt.credentials` and `chatgpt.registration` (`windows/src/Pinpoint.Core/ChatGPTPlan.cs:113-119`).

## Related

[[Keychain]] · [[KeyValueStore]] · [[AppSettings]] · [[ChatGPTAccount]]

## Sources

- `windows/src/Pinpoint.Core/Storage.cs` (lines 65-190)
