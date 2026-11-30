import CoreGraphics

/// A grab point on an adjustable selection, in a top-left-origin (flipped) view.
public enum SelectionHandle: CaseIterable, Sendable {
    case topLeft, top, topRight, right, bottomRight, bottom, bottomLeft, left
}

/// Pure geometry for resizing and moving a selected area before recording starts.
public enum SelectionAdjust {
    /// Smallest side a resized area can have, in points.
    public static let minSide: CGFloat = 16

    public static func point(_ h: SelectionHandle, of r: CGRect) -> CGPoint {
        switch h {
        case .topLeft: return CGPoint(x: r.minX, y: r.minY)
        case .top: return CGPoint(x: r.midX, y: r.minY)
        case .topRight: return CGPoint(x: r.maxX, y: r.minY)
        case .right: return CGPoint(x: r.maxX, y: r.midY)
        case .bottomRight: return CGPoint(x: r.maxX, y: r.maxY)
        case .bottom: return CGPoint(x: r.midX, y: r.maxY)
        case .bottomLeft: return CGPoint(x: r.minX, y: r.maxY)
        case .left: return CGPoint(x: r.minX, y: r.midY)
        }
    }

    /// The handle under `p`: corners first, then anywhere along an edge, within `tolerance` points.
    public static func handle(at p: CGPoint, in r: CGRect, tolerance: CGFloat = 8) -> SelectionHandle? {
        let corners: [SelectionHandle] = [.topLeft, .topRight, .bottomRight, .bottomLeft]
        for h in corners {
            let c = point(h, of: r)
            if abs(p.x - c.x) <= tolerance, abs(p.y - c.y) <= tolerance { return h }
        }
        let inX = p.x >= r.minX - tolerance && p.x <= r.maxX + tolerance
        let inY = p.y >= r.minY - tolerance && p.y <= r.maxY + tolerance
        if inX, abs(p.y - r.minY) <= tolerance { return .top }
        if inX, abs(p.y - r.maxY) <= tolerance { return .bottom }
        if inY, abs(p.x - r.minX) <= tolerance { return .left }
        if inY, abs(p.x - r.maxX) <= tolerance { return .right }
        return nil
    }

    /// Moves the dragged edges to `p` (clamped to `bounds`); the opposite edges stay put and each side keeps at least `minSide`.
    public static func resize(_ r: CGRect, handle: SelectionHandle, to p: CGPoint, bounds: CGRect, minSide: CGFloat = minSide) -> CGRect {
        let x = min(max(p.x, bounds.minX), bounds.maxX)
        let y = min(max(p.y, bounds.minY), bounds.maxY)
        var minX = r.minX, maxX = r.maxX, minY = r.minY, maxY = r.maxY
        switch handle {
        case .topLeft, .left, .bottomLeft: minX = min(x, maxX - minSide)
        case .topRight, .right, .bottomRight: maxX = max(x, minX + minSide)
        case .top, .bottom: break
        }
        switch handle {
        case .topLeft, .top, .topRight: minY = min(y, maxY - minSide)
        case .bottomLeft, .bottom, .bottomRight: maxY = max(y, minY + minSide)
        case .left, .right: break
        }
        return CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY).intersection(bounds)
    }

    /// `r` shifted by `d`, kept inside `bounds` without changing its size.
    public static func move(_ r: CGRect, by d: CGSize, within bounds: CGRect) -> CGRect {
        let x = min(max(r.minX + d.width, bounds.minX), max(bounds.minX, bounds.maxX - r.width))
        let y = min(max(r.minY + d.height, bounds.minY), max(bounds.minY, bounds.maxY - r.height))
        return CGRect(x: x, y: y, width: r.width, height: r.height)
    }
}
