---
type: entity
title: "ChatGPTAccount"
entity: ChatGPTAccount
kind: class
entity_type: service
target: PinpointCore
path: "Sources/PinpointCore/ChatGPTPlan.swift"
lines: "9-17, 106-254, 552-574"
language: swift
status: developing
partial_scan: false
last_commit_hash: "c795d7b"
created: 2026-11-27
updated: 2026-11-30
depends_on:
  - "[[ChatGPTOAuth]]"
  - "[[LoopbackListener]]"
  - "[[Keychain]]"
  - "[[KeyPresence]]"
  - "[[ModelPicker]]"
  - "[[JSONValue]]"
  - "[[LLMError]]"
used_by:
  - "[[ChatGPTPlanClient]]"
  - "[[ProviderSettings]]"
  - "[[AppSettings]]"
  - "[[SettingsView]]"
tested_by: []
tags:
  - entity
  - pinpointcore
  - provider
  - auth
related:
  - "[[ChatGPTOAuth]]"
  - "[[ChatGPTPlanClient]]"
  - "[[ModelPicker]]"
---

# ChatGPTAccount (and ChatGPTCredentials)

## Purpose

Stores the ChatGPT credentials and app registration and performs sign-in, refresh and sign-out (`Sources/PinpointCore/ChatGPTPlan.swift:106`). A process-wide singleton, `shared`.

## API

```swift
public struct ChatGPTCredentials: Codable, Sendable {
    public var accessToken: String
    public var refreshToken: String
    public var expiresAt: Date
    public var clientId: String
    public var subject: String
    public var email: String?
    public var idToken: String?
}

public final class ChatGPTAccount: @unchecked Sendable {
    public static let shared = ChatGPTAccount()
    public var credentials: ChatGPTCredentials?
    public var isSignedIn: Bool
    public var probablySignedIn: Bool
    public var email: String?

    public func signIn(open: @escaping @Sendable (URL) -> Void) async throws -> ChatGPTCredentials
    public func accessToken() async throws -> String
    public func signOut() async
    public func models() async throws -> [String]
}

extension ChatGPTAccount {
    public func cachedModels(refresh: Bool = false) async throws -> [String]
    public func autoModel(fast: Bool = false, excluding: Set<String> = [], refresh: Bool = false) async throws -> String
}
```

Grouped internal type: `struct Registration: Codable { var clientId: String; var subject: String; var email: String? }` (`ChatGPTPlan.swift:115`).

## Behaviour

- Credentials and registration are JSON strings in the [[Keychain]] under `chatgpt.credentials` and `chatgpt.registration`, cached behind an `NSLock` (`ChatGPTPlan.swift:109-147`). `save(_:)` (`@discardableResult`) returns whether the Keychain write succeeded, and `nil` clears the item (`:132-138`); `registration` is read-only and `saveRegistration(_:)` returns the write's result (`:140-147`). A stable `urn:uuid:` host id lives in UserDefaults key `chatgptHostId` (`:149-155`).
- `isSignedIn` reads `credentials`, which opens the Keychain on first use (`ChatGPTPlan.swift:117-124`). `probablySignedIn` answers from the in-memory cache, or else from `Keychain.has("chatgpt.credentials")`, which uses the [[KeyPresence]] note and doesn't open the Keychain once the account has been noted (`:125-129`). It is meant for launch-time UI, so a build without an Apple team ID doesn't ask for keychain access at launch after an update. It can be wrong if the note is stale; the real check still happens when a request calls `accessToken`.
- `signIn` starts a [[LoopbackListener]], opens the authorize URL via the `open` callback, waits up to 180 s, exchanges the code, checks the nonce, and requires the `planScope` scope before saving (`ChatGPTPlan.swift:158-200`). If either the registration or credentials write fails, it clears the credentials and throws an [[LLMError]] ("Signed in, but Pinpoint couldn't save the sign-in to your Keychain…") (`:195-198`).
- `accessToken` refreshes when within 60 s of expiry; concurrent callers share one refresh task (`ChatGPTPlan.swift:203-214`). If saving the refreshed token fails, `refresh` logs it with `PinpointLog.account` and still returns the token for this session (`:228`).
- `signOut` revokes the refresh token (errors ignored) and clears storage (`ChatGPTPlan.swift:235-240`).
- `models` lists the plan's models; `cachedModels` caches the list for a day in UserDefaults; `autoModel` picks via [[ModelPicker]] (`ChatGPTPlan.swift:242-253`, `:557-573`).

## Called by

- [[ChatGPTPlanClient]] `accessToken()` and `autoModel(...)` (`ChatGPTPlan.swift:476`, `:465`).
- [[ProviderSettings]] `makeClient` and `listModels` (`Sources/PinpointCore/LLM.swift:276`, `:296`).
- [[AppSettings]] `isAIConfigured` (`probablySignedIn`) and `makeClient(fast:)` (`isSignedIn`) (`Sources/Pinpoint/AppSettings.swift:86`, `:98`).
- [[SettingsView]] sign-in, sign-out and model rows (`Sources/Pinpoint/SettingsView.swift:156-200`).

## Windows

`ChatGPTAccount` in `windows/src/Pinpoint.Core/ChatGPTPlan.cs:113-308`. It stores credentials through [[DpapiSecretStore]] and settings through [[KeyValueStore]] instead of the Keychain, using the same `chatgpt.credentials` and `chatgpt.registration` names (`ChatGPTPlan.cs:118-119`).

## Related

[[ChatGPTOAuth]] · [[LoopbackListener]] · [[ChatGPTPlanClient]] · [[ModelPicker]] · [[Keychain]] · [[KeyPresence]] · [[SettingsView]]

## Sources

- `Sources/PinpointCore/ChatGPTPlan.swift` (lines 9-17, 106-254, 552-574)
