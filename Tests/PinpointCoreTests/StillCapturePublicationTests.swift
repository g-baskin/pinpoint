import AppKit
import XCTest
@testable import PinpointCore

final class StillCapturePublicationTests: XCTestCase {
    private enum Failure: Error { case fixture }

    private func analysis(_ box: CGRect = CGRect(x: 4.2, y: 5.7, width: 2.4, height: 2.3),
                          text: String = "Synthetic label") -> Analysis {
        Analysis(lines: [OCRLine(text: text, rect: box)], sensitive: [SensitiveRegion(kind: .custom, text: text, rect: box)])
    }

    func testCopyUsesOnlyFlattenedOpaquePixelsAndSkipsAutomaticNaming() async throws {
        let original = makeImage(width: 20, height: 20)
        let result = StillCapturePublication.prepare(original, protect: true, copyRequested: true, terms: ["Synthetic"]) { scanned, terms in
            XCTAssertTrue(scanned === original)
            XCTAssertEqual(terms, ["Synthetic"])
            return self.analysis()
        } render: { Renderer.flatten(base: $0, annotations: $1, crop: nil) }
        XCTAssertEqual(result.annotations.map(\.rect), [CGRect(x: 1, y: 2, width: 9, height: 9)])
        var calls = 0
        let copied = try result.copy { image in
            calls += 1
            XCTAssertFalse(image === original)
            let rep = NSBitmapImageRep(cgImage: image)
            let pixel = try XCTUnwrap(rep.colorAt(x: 1, y: 2))
            XCTAssertEqual(pixel.brightnessComponent, 0, accuracy: 0.01)
            XCTAssertEqual(pixel.alphaComponent, 1)
            XCTAssertEqual(try XCTUnwrap(rep.colorAt(x: 1, y: 1)).brightnessComponent, 1, accuracy: 0.01)
        }
        XCTAssertTrue(copied)
        XCTAssertEqual(calls, 1)
        XCTAssertFalse(result.needsReview(copied: copied))
        XCTAssertEqual(try XCTUnwrap(NSBitmapImageRep(cgImage: original).colorAt(x: 1, y: 2)).brightnessComponent, 1, accuracy: 0.01)
        await result.nameWithAI { _ in XCTFail("Protected capture must not reach the provider") }
        XCTAssertThrowsError(try result.copy { _ in throw Failure.fixture })
        XCTAssertTrue(result.needsReview(copied: false))
    }

    func testFailuresNeverReachClipboardOrProvider() async {
        let original = makeImage(width: 20, height: 20)
        let scans: [(CGImage, [String]) throws -> Analysis?] = [
            { _, _ in nil }, { _, _ in throw Failure.fixture }, { _, _ in Analysis(lines: self.analysis().lines, sensitive: []) },
            { _, _ in self.analysis(text: " \n") }, { _, _ in self.analysis(CGRect(x: 30, y: 30, width: 1, height: 1)) },
            { _, _ in self.analysis(CGRect(x: 2, y: 2, width: 0, height: 4)) },
            { _, _ in self.analysis(CGRect(x: .nan as CGFloat, y: 2, width: 1, height: 1)) },
        ]
        let blocked = scans.map { scan in
            StillCapturePublication.prepare(original, protect: true, copyRequested: true, terms: [], scan: scan) { _, _ in
                XCTFail("Rendering must not run after a failed scan"); return nil
            }
        } + [
            StillCapturePublication.prepare(original, protect: true, copyRequested: true, terms: [], scan: { _, _ in self.analysis() }, render: { _, _ in nil }),
            StillCapturePublication.prepare(original, protect: true, copyRequested: true, terms: [], scan: { _, _ in self.analysis() }, render: { _, _ in throw Failure.fixture }),
            StillCapturePublication.prepare(original, protect: true, copyRequested: true, terms: [], scan: { _, _ in self.analysis() }, render: { image, _ in image }),
        ]
        for result in blocked {
            XCTAssertFalse(result.copy { _ in XCTFail("Clipboard must remain untouched") })
            XCTAssertTrue(result.needsReview(copied: false))
            await result.nameWithAI { _ in XCTFail("Protected capture must not reach the provider") }
        }
    }

    func testProtectedPublicationWritesOnlyMaskedImageFormatsToPrivatePasteboard() throws {
        let pasteboard = NSPasteboard(name: NSPasteboard.Name("pinpoint-publication-test-\(UUID().uuidString)"))
        defer { pasteboard.releaseGlobally() }
        let sentinel = "clipboard sentinel"
        XCTAssertTrue(pasteboard.setString(sentinel, forType: .string))
        let changeCount = pasteboard.changeCount

        let original = makeImage(width: 20, height: 20)
        let matchedAnalysis = analysis()
        func prepare(_ result: Analysis) -> StillCapturePublication {
            StillCapturePublication.prepare(original, protect: true, copyRequested: true, terms: [],
                scan: { _, _ in result }, render: { Renderer.flatten(base: $0, annotations: $1, crop: nil) })
        }
        let noMatch = prepare(Analysis(lines: matchedAnalysis.lines, sensitive: []))
        XCTAssertFalse(try noMatch.copy { try Clipboard.writeCapturePNG($0, to: pasteboard) })
        XCTAssertEqual(pasteboard.changeCount, changeCount)
        XCTAssertEqual(pasteboard.string(forType: .string), sentinel)
        XCTAssertTrue(noMatch.needsReview(copied: false))

        let matched = prepare(matchedAnalysis)
        let rect = try XCTUnwrap(matched.annotations.first).rect
        XCTAssertTrue(try matched.copy { try Clipboard.writeCapturePNG($0, to: pasteboard) })
        // AppKit can expose compatibility aliases and a TIFF conversion for PNG.
        let imageFormats: Set<NSPasteboard.PasteboardType> = [.png, .tiff, .init("Apple PNG pasteboard type"), .init("NeXT TIFF v4.0 pasteboard type")]
        let advertised = Set(pasteboard.types ?? [])
        XCTAssertTrue(advertised.contains(.png))
        XCTAssertTrue(advertised.isSubset(of: imageFormats))
        for type in advertised.intersection([.png, .tiff]) {
            let data = try XCTUnwrap(pasteboard.data(forType: type))
            let pixels = try XCTUnwrap(NSBitmapImageRep(data: data))
            let maskedPixel = try XCTUnwrap(pixels.colorAt(x: Int(rect.minX) + 1, y: Int(rect.minY) + 1))
            XCTAssertEqual(maskedPixel.brightnessComponent, 0, accuracy: 0.01)
            XCTAssertEqual(maskedPixel.alphaComponent, 1)
        }
        XCTAssertNotEqual(pasteboard.data(forType: .png), ImageFiles.encode(original))
    }

    func testProtectedStripScanKeepsDetectionsFromBothSidesOfOverlap() throws {
        let original = makeImage(width: 20, height: 1500)
        let results = [analysis(CGRect(x: 5, y: 1140, width: 4, height: 4)),
                       analysis(CGRect(x: 5, y: 40, width: 4, height: 4))]
        var strips = 0
        let result = StillCapturePublication.prepare(original, protect: true, copyRequested: true, terms: []) { image, _ in
            try Analyzer.analyzeStrips(image, keepOverlap: true) { strip in
                defer { strips += 1 }
                return results[strip.height == 1200 ? 0 : 1]
            }
        } render: { Renderer.flatten(base: $0, annotations: $1, crop: nil) }
        XCTAssertEqual(strips, 2)
        XCTAssertEqual(result.annotations.map(\.rect.minY), [1137, 1037])
        XCTAssertTrue(try result.copy { image in
            let pixels = NSBitmapImageRep(cgImage: image)
            for y in [1141, 1041] {
                let pixel = try XCTUnwrap(pixels.colorAt(x: 6, y: y))
                XCTAssertEqual(pixel.brightnessComponent, 0, accuracy: 0.01)
                XCTAssertEqual(pixel.alphaComponent, 1)
            }
        })
    }

    func testProtectedImportAndSettingOffControls() async {
        let original = makeImage(width: 20, height: 20)
        for protect in [true, false] {
            for copy in [true, false] where !protect || !copy {
                var clipboard = 0, provider = 0
                let result = StillCapturePublication.prepare(original, protect: protect, copyRequested: copy, terms: []) { _, _ in
                    XCTAssertTrue(protect); return self.analysis()
                } render: { image, masks in
                    XCTAssertTrue(protect); return Renderer.flatten(base: image, annotations: masks, crop: nil)
                }
                XCTAssertEqual(result.copy { image in XCTAssertTrue(image === original); clipboard += 1 }, copy)
                await result.nameWithAI { image in XCTAssertTrue(image === original); provider += 1 }
                XCTAssertEqual(clipboard, copy ? 1 : 0)
                XCTAssertEqual(provider, protect ? 0 : 1)
                XCTAssertFalse(result.needsReview(copied: copy))
            }
        }
    }
}
