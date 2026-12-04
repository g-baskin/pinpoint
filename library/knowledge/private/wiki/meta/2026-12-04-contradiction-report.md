---
type: meta
report_type: contradiction
date: 2026-12-04
created: 2026-12-04
updated: 2026-12-04
contradiction_count: 2
tags:
  - meta
  - contradiction-report
---

# Contradiction Report - 2026-12-04

Approved still-capture redaction change in the local `dev` working tree. `d25f4f9` is the committed baseline, not the commit for the implementation. Prior citations refer to that baseline; new citations refer to the working tree.

## 17:17 - AppDelegate

- **Old page:** [Prior still-capture behavior](../AppDelegate.md#prior-still-capture-behavior)
- **New page:** [AppDelegate](../AppDelegate.md)
- **Reason:** Automatic copy previously used the original and blur depended on opening the editor. `finishCapture` now awaits still-image preparation and persistence. A protected still can only be copied as a flattened redacted PNG and skips AI naming, whether or not it needs review.
- **Evidence:** `Sources/Pinpoint/AppDelegate.swift:319-333`, `:390-394` at `d25f4f9`; working-tree `Sources/Pinpoint/AppDelegate.swift:320-367`, `:425-448`, `:495-525` and `Sources/PinpointCore/StillCapturePublication.swift:21-58`.
- **Severity:** warning

## 17:17 - AppController

- **Old page:** [Prior still-capture behavior](../AppController.md#prior-still-capture-behavior)
- **New page:** [AppController](../AppController.md)
- **Reason:** Copying the original before editor blur is superseded by the protected still-image path. `PostProcess` changed from a public member on the internal actor class to a private, publication-aware helper. `OpenImage` keeps its `void` return type but processes the batch asynchronously through the same path without automatic copy.
- **Evidence:** `windows/src/Pinpoint.App/AppController.cs:312-341`, `:425-490`, `:522-545` at `d25f4f9`; working-tree `windows/src/Pinpoint.App/AppController.cs:313-368`, `:453-489`, `:545-578` and `windows/src/Pinpoint.Core/StillCapturePublication.cs:16-66`.
- **Severity:** warning
