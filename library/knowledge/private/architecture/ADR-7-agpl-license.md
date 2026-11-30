# ADR-7 GNU Affero General Public License v3.0

Status: accepted (2026-11-30)

**Decision:** Pinpoint is licensed under the GNU Affero General Public License v3.0 (`LICENSE` holds the unmodified official text, copyright AutomationGod). This supersedes [ADR-6](ADR-6-mit-license.md), which chose MIT earlier the same day and never shipped in a release. `NOTICE` stays and credits the MIT-licensed third-party components bundled in the Windows build, which are compatible with the AGPL.

**Why:** the owner chose to match the licence used by another open source desktop app he admires. The AGPL keeps the app free and lets anyone fork and build on it, while making sure that changed versions which are distributed or run as a network service share their source. Nobody can take it closed or run a closed hosted copy. AutomationGod is the only commit author, so no contributor agreement was needed for the change.

**Consequences:** forks must stay under the AGPL and publish their source when they are distributed or offered over a network. Some companies avoid AGPL code, which may reduce corporate reuse but does not affect people using the app. Contributions come in under the AGPL, so if the owner ever wants to sell a non-AGPL version or license the code differently, he would need a contributor licence agreement from outside contributors; no such agreement exists yet. As copyright holder, the owner can still run a paid hosted service. Copies of v0.4.0 and earlier stay under Apache 2.0.
