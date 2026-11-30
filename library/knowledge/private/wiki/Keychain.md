---
type: entity
title: "Keychain"
entity: Keychain
kind: enum
entity_type: service
target: PinpointCore
path: "Sources/PinpointCore/Assistants.swift"
lines: "162-274"
language: swift
status: developing
partial_scan: false
last_commit_hash: "66349de"
created: 2026-11-27
updated: 2026-11-30
depends_on: []
used_by:
  - "[[AppSettings]]"
  - "[[ChatGPTAccount]]"
tested_by:
  - "KeyVaultTests"
tags:
  - entity
  - pinpointcore
  - storage
related:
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
}

public final class KeyVault           // the single-item store behind Keychain
public protocol SecretItems           // raw keychain items; SystemKeychainItems is the real one, tests use a fake
public enum SecretRead { case found(Data), missing, failed }
```

## Behaviour

- Every secret lives in one generic password, account `pinpoint-vault` in service `app.pinpoint.apikeys`, holding JSON `{keys, migrated}`. It's read once per launch and cached.
- Why: builds without an Apple team ID count as a new app to the keychain after every update, so macOS asks again for each item. One item means one prompt per update.
- Migration: `get` for an account not yet checked reads the old separate item once, copies it in and deletes it. `set` also deletes the old item, so a cleared key can't come back.
- A denied or failed read (`SecretRead.failed`) is never treated as "no keys": `get` returns `""` without caching and `set` returns false, so the saved keys are never overwritten.
- Writes update the item in place (`SecItemUpdate`) and only add it when it doesn't exist yet; nothing is deleted first, so a failed write leaves the earlier vault and the cache as they were.
- A vault that won't decode is copied to account `pinpoint-vault-corrupt` and Pinpoint starts from an empty vault. If that backup can't be written, the vault is left untouched and saving fails instead.
- Tests: `KeyVaultTests` in `Tests/PinpointCoreTests/CoreTests.swift`.

> [!warning] Stored-data identifier
> Changing `Keychain.service` orphans users' saved keys unless a launch-time migration is added (project AGENTS.md; `library/knowledge/private/architecture/ADR-2-stored-data-identifiers.md`).

## Called by

- [[AppSettings]] `apiKey(_:)` and `setAPIKey(_:for:)`, using the [[ProviderKind]] raw value as the account (`Sources/Pinpoint/AppSettings.swift:65-70`); `setAPIKey` passes `set`'s Bool result back to its caller.
- [[ChatGPTAccount]] for `chatgpt.credentials` and `chatgpt.registration` (`Sources/PinpointCore/ChatGPTPlan.swift:110-111`, `:119-142`); its `save(_:)` and `saveRegistration(_:)` return `set`'s result.
- [[SettingsView]] indirectly, through [[AppSettings]] (`Sources/Pinpoint/SettingsView.swift:51-56`), which reports a failed save in its status line.

## Windows

There is no Keychain on Windows. Secrets go through `ISecretStore`, implemented by [[DpapiSecretStore]] (`windows/src/Pinpoint.Core/Storage.cs:65-144`).

## Related

[[AppSettings]] · [[ChatGPTAccount]] · [[ProviderKind]] · [[SettingsView]]

## Sources

- `Sources/PinpointCore/Assistants.swift` (lines 162-274)
