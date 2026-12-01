import CoreGraphics
import XCTest
@testable import PinpointCore

final class ZoomFitTests: XCTestCase {
    private let view = CGSize(width: 1000, height: 700)

    func testOrdinaryScreenshotFitsWhole() {
        XCTAssertEqual(ZoomFit.scale(image: CGSize(width: 2000, height: 1200), available: view, maxScale: 1), 0.5, accuracy: 0.0001)
    }

    func testSmallImageIsNotEnlargedPastTheCap() {
        XCTAssertEqual(ZoomFit.scale(image: CGSize(width: 300, height: 200), available: view, maxScale: 1), 1)
    }

    func testTallScrollingCaptureFitsItsWidthAndScrolls() {
        // A 1200 x 9000 page would shrink to 7.8% to fit whole; fitting the width keeps it readable.
        XCTAssertEqual(ZoomFit.scale(image: CGSize(width: 1200, height: 9000), available: view, maxScale: 1), 1000.0 / 1200, accuracy: 0.0001)
    }

    func testNarrowTallCaptureKeepsActualPixels() {
        XCTAssertEqual(ZoomFit.scale(image: CGSize(width: 800, height: 6000), available: view, maxScale: 0.5), 0.5)
    }

    func testWideCaptureFitsItsHeightAndScrollsSideways() {
        XCTAssertEqual(ZoomFit.scale(image: CGSize(width: 12000, height: 900), available: view, maxScale: 1), 700.0 / 900, accuracy: 0.0001)
    }

    func testSomewhatTallImageStillFitsWhole() {
        // 1.5x taller than the window's shape: not a strip, so it still fits whole.
        XCTAssertEqual(ZoomFit.scale(image: CGSize(width: 1000, height: 1050), available: view, maxScale: 1), 700.0 / 1050, accuracy: 0.0001)
    }

    func testEmptySizesFallBackToTheCap() {
        XCTAssertEqual(ZoomFit.scale(image: .zero, available: view, maxScale: 1), 1)
        XCTAssertEqual(ZoomFit.scale(image: CGSize(width: 10, height: 10), available: .zero, maxScale: 1), 1)
    }
}
