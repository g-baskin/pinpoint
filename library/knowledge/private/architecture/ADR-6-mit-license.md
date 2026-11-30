# ADR-6 MIT License

Status: superseded by [ADR-7](ADR-7-agpl-license.md) (2026-11-30)

**Decision:** Pinpoint goes back to the MIT License (`LICENSE`, copyright AutomationGod). This supersedes [ADR-4](ADR-4-apache-license.md). `NOTICE` stays, but now only credits the third-party components bundled in the Windows build (NAudio, Vortice.Windows, SharpGen.Runtime, Whisper.net/whisper.cpp) and states the MIT licence.

**Why:** the owner wants as many people as possible to use and star the app. MIT is the most familiar and shortest permissive licence, and it matches the owner's other projects. The app is free, with no account and no subscription. AutomationGod is the only commit author, so no contributor agreement was needed for the change. Credit is still kept, because MIT requires keeping the copyright and licence notice.

**Consequences:** there is no patent grant (Apache's section 3) and no requirement to mark changed files. Contributions are accepted under MIT. Older releases stay under Apache 2.0 for anyone who got them that way. Any future paid hosted service would be separate from the open source app.
