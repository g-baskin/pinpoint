---
type: entity
title: "KeyPresence"
entity: KeyPresence
kind: class
entity_type: service
target: PinpointCore
path: "Sources/PinpointCore/Assistants.swift"
lines: "276-301"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-30
updated: 2026-11-30
depends_on: []
used_by:
  - "[[Keychain]]"
tested_by:
  - "KeyPresenceTests"
tags:
  - entity
  - pinpointcore
  - storage
related:
  - "[[Keychain]]"
  - "[[ChatGPTAccount]]"
  - "[[AppSettings]]"
---

# KeyPresence

## Purpose

Notes which keychain accounts hold a saved secret, outside the keychain, so checking "is AI set up?" at launch doesn't open the keychain (`Sources/PinpointCore/Assistants.swift:276-278`). It never stores a secret value, only a Bool per account.

## API

```swift
public final class KeyPresence: @unchecked Sendable {
    public init(defaults: UserDefaults = .standard, key: String = "savedSecretAccounts")
    public func has(_ account: String) -> Bool?
    public func note(_ account: String, saved: Bool)
}
```

## Behaviour

- Storage: one UserDefaults dictionary `[String: Bool]` under key `savedSecretAccounts`, keyed by keychain account name (`Assistants.swift:283-286`).
- `has` returns nil when the account was never noted, for example on an install from before this note existed; the caller then has to look in the keychain once (`Assistants.swift:288-292`).
- `note` writes only when the value changes (`Assistants.swift:294-300`).
- Both methods hold an `NSLock`, so the read-modify-write in `note` is safe across threads (`Assistants.swift:281`, `:290`, `:295`).
- Why: builds without an Apple team ID count as a new app to the keychain after every update, so any launch-time keychain read caused a password prompt after each update. With the note, the prompt comes only on the first real AI use (`Assistants.swift:276-277`).

## Called by

- [[Keychain]] only, through a private static instance: `get` notes `true` when it finds a value, `set` notes the saved state on success, and `has` reads the note first (`Assistants.swift:306-328`).

## Tests

`KeyPresenceTests.testNotesSavedAccountsWithoutValues` checks nil for an unknown account, true and false notes, overwriting, persistence across instances and the stored dictionary shape (`Tests/PinpointCoreTests/CoreTests.swift:662-677`).

## Related

[[Keychain]] · [[ChatGPTAccount]] · [[AppSettings]]

## Sources

- `Sources/PinpointCore/Assistants.swift` (lines 276-301)
