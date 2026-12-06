# Analysis and Redaction

> Category: Analysis | Version: 1.0 | Date: November 2026 | Status: Active

For contributors working on on-device intelligence: how Pinpoint reads text and finds faces with Apple Vision, how SensitiveDetector spots secrets and personal data in that text, how detections feed editor markup and protected still publication, and how UIRegionDetector finds panels for smart selection.

**Related:**
- [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md)
- [`../editor/markup-and-rendering.md`](../editor/markup-and-rendering.md)
- [`../ai/agent-and-providers.md`](../ai/agent-and-providers.md)
- [`../storage/library-and-handoff.md`](../storage/library-and-handoff.md)
- [`../glossary/glossary.md`](../glossary/glossary.md)
- [`../../../../windows/README.md`](../../../../windows/README.md) (Windows app summary)

---

## Why analysis stays on the device

Screenshots often contain things that must not leave the machine: emails, API keys, card numbers, faces. Pinpoint's analysis therefore runs entirely locally with Apple Vision and regular expressions, with no network calls (`Sources/PinpointCore/Analyzer.swift`). The results feed four consumers: library search (OCR text in `meta.json`), offline capture names, auto-redact, and the AI agent, which receives the OCR boxes so it can target text precisely. Everything here lives in `PinpointCore` and is unit-testable.

```mermaid
flowchart TD
    image[capture image] --> analyze[Analyzer.analyze or analyzeForPublication]
    analyze --> vision[Vision: VNRecognizeTextRequest and VNDetectFaceRectanglesRequest]
    vision --> lines[OCRLine list in reading order]
    lines --> detector[SensitiveDetector.findMatches per line]
    customTerms[custom redact words from settings] --> detector
    detector --> regions[SensitiveRegion boxes]
    vision --> faces[face boxes]
    faces --> regions
    lines --> analysis[Analysis]
    regions --> analysis
    analysis --> search[ocrText for library search]
    analysis --> naming[suggestedName]
    analysis --> autoRedact[Analyzer.redactions for manual markup]
    analysis --> publication[StillCapturePublication for protected stills]
    analysis --> agentContext[EditAgent context and AgentToolbox]
```

---

## Analyzer

`Analyzer.analyze(_:faces:customTerms:)` runs one `VNImageRequestHandler` per image or strip, with an accurate text recognition request (language correction off, which suits codes and identifiers) and, when `faces` is true, a face rectangle request. For tall captures it deduplicates overlapping strips by retaining only the OCR lines and sensitive regions whose vertical midpoint lies in that strip’s assigned share (`Sources/PinpointCore/Analyzer.swift:20-50`, `:52-63`).

Vision returns normalised boxes with a bottom-left origin. `analyze` converts every box to **image pixels with a top-left origin**, the same space as markup items, so detections can become markup without further conversion.

Text observations are sorted into reading order, top to bottom and then left to right (lines whose tops differ by less than 1% of the height count as one row). Each top candidate becomes an `OCRLine(text, rect)`. Each line is then scanned by `SensitiveDetector`; for every match, Vision's `boundingBox(for:)` gives the box of just the matched characters, falling back to the whole line's box. Faces become `SensitiveRegion`s of kind `face`, with the box grown by 15% of its width and 20% of its height on each side.

The result is an `Analysis` with `lines`, `sensitive` and a computed `fullText` (lines joined by newlines).

### Who calls it and when

| Caller | Faces | Purpose |
|---|---|---|
| `AppDelegate.publishStill` | Yes | Uses `Analyzer.analyzeForPublication` for protected still captures and imports; scans the source with custom terms before any automatic copy |
| `AppDelegate.postProcess` (`Sources/Pinpoint/AppDelegate.swift`) | No | Separate background OCR on the original for `ocrText` and the offline name |
| `EditorModel.startAnalysis` (`Sources/Pinpoint/EditorModel.swift`) | Yes | Runs at user-initiated priority whenever a capture opens, with the user's custom redact words; fills `ocrText` if it was empty |
| `EditorModel.runAgent` | Yes | Runs inline if the editor's analysis has not finished yet |

### Helpers

`Analyzer.find(_:in:)` returns OCR lines containing the query case-insensitively, and falls back to lines sharing any word with it. The agent's `mark_text` tool uses it.

`Analyzer.suggestedName(from:app:)` picks the first OCR line with at least four letters, at most 80 characters and no sensitive match, truncated to 60 characters. Without one it returns `<app> capture` or `Capture`. This excludes lines matching known sensitive patterns; it does not guarantee a secret-free name.

---

## SensitiveDetector

`SensitiveDetector` (`Sources/PinpointCore/Sensitive.swift`) finds secrets and personal data in plain text. It is pure and fast and runs on OCR output, one line at a time.

`SensitiveKind` has nine cases, each with a user-facing label: `email`, `apiKey` ("API key / secret"), `accountID` ("Account / ad ID"), `phone`, `creditCard` ("Card number"), `ipAddress`, `ssn`, `custom` ("Your redact word") and `face`.

### Matching order

`findMatches(in:customTerms:)` works in a fixed order, and the order matters because a later match that overlaps an earlier one is skipped.

1. **Custom words first.** Each user term of at least two characters is found everywhere in the text, ignoring case and diacritics, as kind `custom`.
2. **Patterns in list order.** The regular expressions are tried in this order:

| Kind | What the patterns cover |
|---|---|
| email | Standard address shape, case-insensitive |
| apiKey | AWS access key ids (`AKIA`, `ASIA`), GitHub tokens (`ghp_` style), Slack tokens (`xox?-`), Google API keys (`AIza`), `sk`/`pk`/`rk` prefixed keys with optional `live`, `test`, `proj` or `ant` segment, JWT-shaped tokens (`eyJ...`), `api key`/`secret`/`token`/`password` followed by `:` or `=` and a value, Meta access tokens (`EAA`), Google OAuth access tokens (`ya29.`), Shopify tokens (`shpat_` style) |
| accountID | Meta ad accounts (`act_`), Stripe object ids (`acct_`, `cus_`, `sub_` and similar), GA4 (`G-`), Universal Analytics (`UA-`), Google Tag Manager (`GTM-`), Google Ads conversion ids (`AW-`), Google Ads customer ids written as `123-456-7890` after "customer", "account" or "ad" |
| creditCard | 13 to 19 digits with optional spaces or dashes, kept only if the Luhn check passes |
| ssn | `123-45-6789` shape |
| phone | Optional country code, then a 3-3-4 digit pattern with separators |
| ipAddress | Dotted IPv4 with each octet 0 to 255 |
| accountID | Any remaining 15 to 19 digit number (long numeric ids); real card numbers were already caught above |

Because overlapping matches are dropped, specific patterns win over generic ones: a Luhn-valid card number is labelled a card, and only leftover long numbers become account ids. The Luhn check (`luhnValid`) also requires 13 to 19 digits.

Test fixtures that look like real secrets must be built by string concatenation because GitHub push protection rejects secret-shaped literals (see `SensitiveTests` in `Tests/PinpointCoreTests/CoreTests.swift`).

---

## Manual auto-redact

Manual auto-redact turns detections into ordinary blur or redact markup items, so the user can still move, resize, delete or undo them.

`Analyzer.redactions(for:style:kinds:imageSize:)` optionally filters regions by kind, pads each box by the larger of 3 pixels or 15% of its height, clips it to the image and returns an `Annotation` of kind `.redact` when the style is redact, otherwise `.blur`, with black colour and zero line width.

```mermaid
sequenceDiagram
    participant User
    participant Ed as EditorModel
    participant An as Analyzer

    User->>Ed: Auto-redact (Blur or Black boxes)
    alt analysis not ready
        Ed-->>User: "Still scanning the image"
    else nothing found
        Ed-->>User: "No sensitive info found on-device"
    else regions found
        Ed->>Ed: checkpoint()
        Ed->>An: redactions(for: sensitive, style, imageSize)
        An-->>Ed: blur or redact markup items
        Ed->>Ed: append to annotations
        Ed-->>User: "Covered N email, N face, ..."
    end
```

Two callers use this helper:

- **Assistant panel.** The Auto-redact menu (`Sources/Pinpoint/EditorView.swift`) offers Blur or Black boxes and calls `EditorModel.autoRedact(style:)`, which adds one undoable step and reports counts per kind.
- **The agent.** The `redact_sensitive` tool applies the same function, optionally limited to chosen kinds; see [`../ai/agent-and-providers.md`](../ai/agent-and-providers.md).

The custom words come from the comma or newline separated `customRedactTerms` setting (`AppSettings.redactTerms`, terms shorter than two characters dropped). Blur items render as pixelation and redact items as solid boxes; see [`../editor/markup-and-rendering.md`](../editor/markup-and-rendering.md).

## Protected stills: redaction before automatic copy

The **Redact sensitive info before automatic copy (on-device)** setting (`autoRedactOnCapture` on macOS, `AutoRedactOnCapture` on Windows; off by default) uses `StillCapturePublication.prepare` / `Prepare`, not the editor helper. It runs on-device OCR with face detection and the saved custom terms, even if the editor will not open or no copy is requested. Tall stitched captures use the analyzer's overlapping strips; an unreadable strip fails the scan rather than publishing from partial results. `Analyzer.analyzeForPublication` on macOS and `Analyzer.AnalyzeForPublication` on Windows keep every OCR line and sensitive region (including faces) from both sides of an overlap after shifting the boxes into image coordinates. Either strip may detect something the other missed. Regular analysis still deduplicates by strip ownership (`Sources/PinpointCore/Analyzer.swift:20-50`, `windows/src/Pinpoint.Core/Analyzer.cs:27-60`).

Preparation requires readable OCR text and at least one detected region. For each region it validates the box, pads by the greater of 3 pixels or 15% of its height, rounds outward to whole pixels and clips to the image. These masks are opaque black `redact` annotations, never blur. macOS flattens them with `Renderer.flatten`; Windows clones the pixel buffer and fills the rectangles at full opacity. The original remains unchanged. A missing/failed scan, no readable text, no matches, invalid geometry or an unusable render yields no image to publish. A face match alone, without readable text, is not enough.

The controllers save the masks and flattened preview using the existing Library save path before attempting automatic copy. If protection cannot produce or publish the requested result, they open the saved capture for review, even when editor auto-open is off. Imports use the same protection with copy always off. Neither protected captures nor protected imports invoke automatic AI naming; local OCR for search and offline naming still runs on the original. See [After a still capture or import](../capture/capture-pipeline.md#after-a-still-capture-or-import) for publication and error handling.

**Review the copied image before sharing.** OCR can miss a secret even when it detects another match. The boxes cover detected regions, not necessarily all sensitive pixels. Manual redaction and sharing remain separate, and recordings do not use this protection.

---

## UIRegionDetector

`UIRegionDetector` (`Sources/PinpointCore/UIRegionDetector.swift`) finds UI structure (toolbars, sidebars, panels, dialogs) inside a window's pixels, without Accessibility permission. `SelectionOverlay` uses it for smart selection (see [`../capture/capture-pipeline.md`](../capture/capture-pipeline.md)).

It uses a recursive XY-cut on a greyscale copy, downscaled so the longer side is at most 1100 pixels:

1. **Find cuts.** A row (or column) is a cut when at least 88% of the pixels across the span differ from the previous row by a luminance step of 14 or more. Cuts within 4 pixels of each other collapse to one, because a thin separator line produces two edges.
2. **Split.** The region is divided at the cuts, skipping the separator line and any strip thinner than 24 working pixels. Each piece is split again with the other axis tried first, up to depth 5. If only one piece survives, its children are adopted directly so no duplicate level appears.
3. **Fallback to boxes.** When no full-span cuts exist, `componentBoxes` looks for self-contained blobs (dialogs, cards, text blocks) on a plain background: it finds the dominant grey level, marks 4-pixel cells that differ from it, dilates by one cell, flood-fills connected cells and keeps boxes at least 24 pixels on each side and smaller than 85% of the region, up to the 40 largest.

The result is a tree of `Node`s in source-image pixels. `Node.path(to:)` returns the regions containing a point from the root down to the smallest, which is exactly the list the overlay steps through with the scroll wheel.

---

## Windows

On Windows the analysis logic is shared C# code in `windows/src/Pinpoint.Core` (`Analyzer.cs`, `Sensitive.cs`, `UIRegionDetector.cs`), and only the OCR and face detection come from Windows. The core asks for them through the `IVisionEngine` interface (`Analyzer.cs:17-22`), and the app supplies `WindowsVision` (`windows/src/Pinpoint.App/Imaging.cs:119-162`). Nothing leaves the device.

| Step | macOS | Windows |
|---|---|---|
| Text recognition | Vision `VNRecognizeTextRequest` | `Windows.Media.Ocr`, using the user's profile languages and falling back to US English. Images larger than the engine's maximum size are read from a scaled copy and the boxes mapped back. If no OCR language is installed, it returns no text |
| Face detection | Vision `VNDetectFaceRectanglesRequest` | `Windows.Media.FaceAnalysis.FaceDetector` on a copy at most 2048 pixels on its longer side; regular `WindowsVision.DetectFaces` returns no faces if unsupported; protected analysis blocks |
| Box for a match | Vision `boundingBox(for:)` | `Analyzer.BoxFor` joins the word boxes the match covers, so "Email: a@b.co" blurs the address and not the label |

`WindowsVision` returns lines with per-word boxes already in image pixels with a top-left origin, so markup needs no conversion. The core also reads very tall images (scrolling captures) in overlapping strips (at least 1200 pixels or one and a half times the width, with 200 pixels of overlap) because OCR on the whole image would miss small text. Regular `Analyzer.Analyze` retains only lines and sensitive regions centred in each strip’s assigned share; `AnalyzeForPublication` retains both strips’ results in the overlap (`Analyzer.cs:27-60`). Face boxes are grown by the same 15% and 20% as on macOS (`Analyzer.cs:80-84`).

The callers mirror macOS: `AppController.PublishStill` calls `AnalyzeForPublication` with custom terms (`windows/src/Pinpoint.App/AppController.Publishing.cs:16-17`). If `FaceDetector.IsSupported` is false, `WindowsVision.FaceDetectionAvailable` is false and the protected analyzer throws before scanning; `StillCapturePublication.Prepare` catches the error and yields no publication image. Regular `WindowsVision.DetectFaces` still returns an empty list on unsupported systems (`Imaging.cs:125`, `:151-154`; `Analyzer.cs:30-34`; `windows/src/Pinpoint.Core/StillCapturePublication.cs:19-25`, `:45-48`). `PostProcess` scans without faces, `EditorModel.StartAnalysis` uses faces and custom terms for manual edits, and `EditorModel.RunAgent` scans if analysis has not finished. `SensitiveDetector`, `Analyzer.Redactions` and `UIRegionDetector` are direct ports covered by `windows/tests/Pinpoint.Core.Tests`; secret-shaped test fixtures there must still be built by concatenation.
