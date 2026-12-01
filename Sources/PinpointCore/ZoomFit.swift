import CoreGraphics

/// The editor's "Fit" zoom. Long captures (scrolling ones) fit their short side and scroll along the long one,
/// instead of shrinking until the text can't be read.
public enum ZoomFit {
    /// `available` is the viewport in the units the scale applies to; `maxScale` caps it (Fit never enlarges past it).
    public static func scale(image: CGSize, available: CGSize, maxScale: CGFloat) -> CGFloat {
        guard image.width > 0, image.height > 0, available.width > 0, available.height > 0 else { return maxScale }
        let byWidth = min(available.width / image.width, maxScale)
        let byHeight = min(available.height / image.height, maxScale)
        let whole = min(byWidth, byHeight)
        // Showing the whole image would make it less than half as big as fitting its short side: scroll instead.
        if whole < byWidth / 2 { return byWidth }
        if whole < byHeight / 2 { return byHeight }
        return whole
    }
}
