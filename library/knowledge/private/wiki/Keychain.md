---
type: entity
title: "Keychain"
entity: Keychain
kind: enum
entity_type: service
target: PinpointCore
path: "Sources/PinpointCore/Assistants.swift"
lines: "157-329"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[KeyPresence]]"
used_by:
  - "[[AppSettings]]"
  - "[[ChatGPTAccount]]"
tested_by:
  - "KeyVaultTests"
  - "KeyPresenceTests"
tags:
  - entity
  - pinpointcore
  - storage
related:
  - "[[KeyPresence]]"
  - "[[AppSettings]]"
  - "[[ChatGPTAccount]]"
---

# Keychain

## Purpose

Stores secrets (provider API keys, ChatGPT credentials and app registration) as generic passwords in the macOS Keychain.

## API

```swift
public enum Keychain {
    public static let service = "app.pinpoint.apikeys"
    public static func get(_ account: String) -> String
    @discardableResult
    public static func set(_ value: String, for account: String) -> Bool
    public static func has(_ account: String) -> Bool
}

public final class KeyVault           // the single-item store behind Keychain
public protocol SecretItems           // raw keychain items; SystemKeychainItems is the real one, tests use a fake
public enum SecretRead { case found(Data), missing, failed }
public final class KeyPresence       // notes which accounts hold a secret, outside the keychain
```

## Behaviour

- Every secret lives in one generic password, account `pinpoint-vault` in service `app.pinpoint.apikeys`, holding JSON `{keys, migrated}`. It's read once per launch and cached.
- Why: builds without an Apple team ID count as a new app to the keychain after every update, so macOS asks again for each item. One item means one prompt per update.
- Migration: `get` for an account not yet checked reads the old separate item once, copies it in and deletes it. `set` also deletes the old item, so a cleared key can't come back.
- A denied or failed read (`SecretRead.failed`) is never treated as "no keys": `get` returns `""` without caching and `set` returns false, so the saved keys are never overwritten.
- Writes update the item in place (`SecItemUpdate`) and only add it when it doesn't exist yet; nothing is deleted first, so a failed write leaves the earlier vault and the cache as they were.
- A vault that won't decode is copied to account `pinpoint-vault-corrupt` and Pinpoint starts from an empty vault. If that backup can't be written, the vault is left untouched and saving fails instead.
- Presence note: `Keychain` keeps a [[KeyPresence]] (UserDefaults key `savedSecretAccounts`, no secret values) next to the vault (`Assistants.swift:303-306`).
  - `get` notes `true` when it finds a value. It doesn't note an empty result, because empty can also mean access was denied (`Assistants.swift:308-313`).
  - `set` notes the actual result (`saved: !value.isEmpty`) only when the write succeeds (`Assistants.swift:315-320`).
  - `has(account)` answers from the note without touching the keychain; for an account never noted it does one `get` and notes what it found (`Assistants.swift:322-328`).
  - Why: builds without an Apple team ID count as a new app to the keychain after each update, so the launch-time "is AI set up?" check used to cause a password prompt at every launch after an update. Callers that only need presence ([[AppSettings]] `isAIConfigured`, [[ChatGPTAccount]] `probablySignedIn`) now use `has`, so the prompt comes only on the first real AI use.
- Tests: `KeyVaultTests` and `KeyPresenceTests` in `Tests/PinpointCoreTests/CoreTests.swift` (`:415`, `:662-677`).

> [!question] Denied read in the `has` fallback
> When `has` falls back to `get` for an account never noted and that read is denied, `get` returns `""` and `has` notes `false` (`Assistants.swift:325-326`). `has` then reports "no key" until a later `get` finds the value or `set` succeeds, for example when Settings reads the key for its placeholder (`Sources/Pinpoint/SettingsView.swift:51`). This differs from `get`, which deliberately doesn't note empty results. Not covered by `KeyPresenceTests`.

> [!warning] Stored-data identifier
> Changing `Keychain.service` orphans users' saved keys unless a launch-time migration is added (project AGENTS.md; `library/knowledge/private/architecture/ADR-2-stored-data-identifiers.md`).

## Called by

- [[AppSettings]] `apiKey(_:)` and `setAPIKey(_:for:)`, using the [[ProviderKind]] raw value as the account (`Sources/Pinpoint/AppSettings.swift:76-81`); `setAPIKey` passes `set`'s Bool result back to its caller. `isAIConfigured` calls `has` (`:88`).
- [[ChatGPTAccount]] for `chatgpt.credentials` and `chatgpt.registration` (`Sources/PinpointCore/ChatGPTPlan.swift:110-111`, `:117-147`); its `save(_:)` and `saveRegistration(_:)` return `set`'s result. `probablySignedIn` calls `has` (`:126-129`).
- [[SettingsView]] indirectly, through [[AppSettings]] (`Sources/Pinpoint/SettingsView.swift:51-56`), which reports a failed save in its status line.

## Windows

There is no Keychain on Windows. Secrets go through `ISecretStore`, implemented by [[DpapiSecretStore]] (`windows/src/Pinpoint.Core/Storage.cs:65-144`).

## Related

[[KeyPresence]] · [[AppSettings]] · [[ChatGPTAccount]] · [[ProviderKind]] · [[SettingsView]]

## Sources

- `Sources/PinpointCore/Assistants.swift` (lines 157-329)
