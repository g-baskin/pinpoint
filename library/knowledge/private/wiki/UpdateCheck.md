---
type: entity
title: "UpdateCheck"
entity: UpdateCheck
kind: class
entity_type: service
target: Pinpoint.Core
path: "windows/src/Pinpoint.Core/UpdateCheck.cs"
lines: "1-76"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "a76463e"
created: 2026-12-01
updated: 2026-12-01
depends_on:
  - "[[JSONValue]]"
  - "[[LLMClient]]"
used_by:
  - "[[AppController]]"
tested_by:
  - "windows/tests/Pinpoint.Core.Tests/UpdateCheckTests.cs"
tags:
  - entity
  - windows
  - network
related:
  - "[[AppController]]"
  - "[[AppSettings]]"
---

# UpdateCheck

## Purpose

Windows only. Asks GitHub for the latest release's version number so the app can say a newer Pinpoint exists. It never downloads or installs anything; the app only links to the release page (`windows/src/Pinpoint.Core/UpdateCheck.cs:6-10`). Also covers `ReleaseInfo`.

## API (public)

```csharp
public sealed record ReleaseInfo(string Version, Uri Page);

public static class UpdateCheck
{
    public static readonly Uri LatestReleaseApi;   // https://api.github.com/repos/g-baskin/pinpoint/releases/latest
    public static readonly Uri ReleasesPage;       // https://github.com/g-baskin/pinpoint/releases/latest
    public static readonly TimeSpan Interval;      // 24 hours
    public static readonly TimeSpan Timeout;       // 10 seconds
    public static string CurrentVersion { get; }
    public static (int Major, int Minor, int Patch)? ParseVersion(string? s);
    public static bool IsNewer(string? candidate, string? current);
    public static bool IsDue(DateTimeOffset? last, DateTimeOffset now);
    public static bool IsAllowedPage(Uri? url);
    public static ReleaseInfo? ParseLatest(ReadOnlySpan<byte> json);
    public static Task<ReleaseInfo?> FetchLatestAsync(HttpClient? http = null, CancellationToken ct = default);
}
```

## Behaviour

- `CurrentVersion` is the assembly version as `x.y.z`. Releases set it from `Resources/Info.plist` through `-p:Version`; local builds are `0.0.0` (`UpdateCheck.cs:18`).
- `ParseVersion` accepts `x.y` or `x.y.z`, an optional leading `v`, and drops a `-pre` or `+build` suffix. Anything else is null (`UpdateCheck.cs:21-36`).
- `IsNewer` compares the three numbers and is always false when the running version is `0.0.0`, so development builds never get a notice (`UpdateCheck.cs:39-44`).
- `IsDue` is true with no previous check, a day after the last one, or when the clock moved backwards (`UpdateCheck.cs:47`).
- `IsAllowedPage` accepts only `https://github.com/g-baskin/pinpoint/releases/...` on the default port with no user info (`UpdateCheck.cs:50-54`).
- `ParseLatest` returns null for drafts, pre-releases, tags that aren't versions and anything that isn't a JSON object, and falls back to `ReleasesPage` when `html_url` isn't an allowed page (`UpdateCheck.cs:57-64`).
- `FetchLatestAsync` sends one GET to `LatestReleaseApi` with a `Pinpoint/<version> (Windows)` user agent and GitHub's JSON accept and API version headers, and no credentials, through `SharedHttp.PerformAsync` with a 10 second timeout. Failures surface as `LLMException`, the shared HTTP error (`UpdateCheck.cs:67-75`).

## Called by

- [[AppController]] `CheckForUpdates`, from the launch-and-every-6-hours timer (when the setting is on and a check is due) and from the tray's Check for Updates item.

## Related

[[AppController]] · [[AppSettings]] · [[LLMClient]]

## Sources

- `windows/src/Pinpoint.Core/UpdateCheck.cs` (lines 1-76)
- `windows/tests/Pinpoint.Core.Tests/UpdateCheckTests.cs`
