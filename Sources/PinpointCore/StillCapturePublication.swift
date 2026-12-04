import CoreGraphics
import Foundation

public struct StillCapturePublication: Sendable {
    public let isProtected: Bool
    public let annotations: [Annotation]
    public let image: CGImage?
    private let copyRequested: Bool

    private init(isProtected: Bool, annotations: [Annotation], image: CGImage?, copyRequested: Bool) {
        self.isProtected = isProtected
        self.annotations = annotations
        self.image = image
        self.copyRequested = copyRequested
    }

    public static func unprotected(_ image: CGImage, copyRequested: Bool = false) -> Self {
        Self(isProtected: false, annotations: [], image: image, copyRequested: copyRequested)
    }

    public static func prepare(_ original: CGImage, protect: Bool, copyRequested: Bool, terms: [String],
                               scan: (CGImage, [String]) throws -> Analysis?,
                               render: (CGImage, [Annotation]) throws -> CGImage?) -> Self {
        guard protect else { return unprotected(original, copyRequested: copyRequested) }
        let blocked = Self(isProtected: true, annotations: [], image: nil, copyRequested: copyRequested)
        guard let analysis = try? scan(original, terms), !analysis.sensitive.isEmpty,
              analysis.lines.contains(where: { !$0.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty })
        else { return blocked }

        let bounds = CGRect(x: 0, y: 0, width: original.width, height: original.height)
        var annotations: [Annotation] = []
        for region in analysis.sensitive {
            let r = region.rect
            guard [r.origin.x, r.origin.y, r.size.width, r.size.height, r.maxX, r.maxY].allSatisfy(\.isFinite),
                  r.size.width > 0, r.size.height > 0, !r.intersection(bounds).isEmpty else { return blocked }
            let pad = max(3, r.height * 0.15)
            let box = r.insetBy(dx: -pad, dy: -pad).integral.intersection(bounds)
            guard !box.isEmpty, !box.isInfinite else { return blocked }
            annotations.append(Annotation(kind: .redact, start: box.origin,
                                          end: CGPoint(x: box.maxX, y: box.maxY), color: .black, lineWidth: 0))
        }
        guard let rendered = try? render(original, annotations), rendered !== original,
              rendered.width == original.width, rendered.height == original.height else { return blocked }
        return Self(isProtected: true, annotations: annotations, image: rendered, copyRequested: copyRequested)
    }

    public func copy(_ write: (CGImage) throws -> Void) rethrows -> Bool {
        guard copyRequested, let image else { return false }
        try write(image)
        return true
    }

    public func needsReview(copied: Bool) -> Bool { isProtected && (image == nil || (copyRequested && !copied)) }

    public func nameWithAI(_ name: (CGImage) async throws -> Void) async rethrows {
        guard !isProtected, let image else { return }
        try await name(image)
    }
}
