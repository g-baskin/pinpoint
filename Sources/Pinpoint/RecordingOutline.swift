import AppKit
import PinpointCore

/// A red frame around what is being recorded. It is a Pinpoint window, so recordings and screenshots leave it out.
@MainActor
final class RecordingOutline {
    private static let border: CGFloat = 3
    private let panel: NSPanel
    private var timer: Timer?

    init(_ target: CaptureService.RecordTarget) {
        panel = NSPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .statusBar
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.ignoresMouseEvents = true
        panel.sharingType = .none
        panel.isReleasedWhenClosed = false
        panel.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenAuxiliary]
        panel.contentView = OutlineView(border: Self.border)

        switch target {
        case .area(let px, let screen):
            let rect = RecordingGeometry.screenRect(pixelRect: px, scale: screen.backingScaleFactor, screenFrame: screen.frame)
            place(rect, within: screen.frame)
        case .screen(let screen):
            place(screen.frame, within: screen.frame)
        case .window(let info, _):
            follow(info.id, initial: info.frame)
        }
    }

    func close() {
        timer?.invalidate()
        timer = nil
        panel.orderOut(nil)
        panel.close()
    }

    /// Draws just outside the rect so it doesn't cover the content; at a screen edge it stays on screen.
    private func place(_ rect: CGRect, within bounds: CGRect?) {
        var frame = rect.insetBy(dx: -Self.border, dy: -Self.border)
        if let bounds { frame = frame.intersection(bounds) }
        guard !frame.isNull, frame.width > 0, frame.height > 0 else { panel.orderOut(nil); return }
        panel.setFrame(frame, display: true)
        if !panel.isVisible { panel.orderFrontRegardless() }
    }

    /// Recorded windows can move or resize, so track their position.
    private func follow(_ id: CGWindowID, initial: CGRect) {
        placeWindow(initial)
        let t = Timer(timeInterval: 0.2, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.updateWindow(id) }
        }
        RunLoop.main.add(t, forMode: .common)
        timer = t
    }

    private func updateWindow(_ id: CGWindowID) {
        guard let list = CGWindowListCopyWindowInfo([.optionIncludingWindow], id) as? [[String: Any]],
              let info = list.first, (info[kCGWindowIsOnscreen as String] as? Bool) == true,
              let bounds = info[kCGWindowBounds as String] as? NSDictionary,
              let rect = CGRect(dictionaryRepresentation: bounds as CFDictionary) else {
            panel.orderOut(nil)
            return
        }
        placeWindow(rect)
    }

    private func placeWindow(_ cgRect: CGRect) {
        let mainHeight = NSScreen.screens.first?.frame.height ?? 0
        let rect = RecordingGeometry.appKitRect(cgRect: cgRect, mainScreenHeight: mainHeight)
        if !panel.isVisible || panel.frame != rect.insetBy(dx: -Self.border, dy: -Self.border) { place(rect, within: nil) }
    }
}

private final class OutlineView: NSView {
    private let border: CGFloat

    init(border: CGFloat) {
        self.border = border
        super.init(frame: .zero)
    }

    required init?(coder: NSCoder) { nil }

    override func draw(_ dirtyRect: NSRect) {
        let path = NSBezierPath(rect: bounds.insetBy(dx: border / 2, dy: border / 2))
        path.lineWidth = border
        NSColor.systemRed.setStroke()
        path.stroke()
    }
}
