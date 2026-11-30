import AppKit

/// A small countdown shown before a delayed screenshot or recording. Esc, a click on it, or `cancel()` stops it.
@MainActor
enum Countdown {
    private static var panel: CountdownPanel?
    private static var timer: Timer?
    private static var remaining = 0
    private static var continuation: CheckedContinuation<Bool, Never>?

    static var isRunning: Bool { continuation != nil }

    /// Returns true when the countdown reached zero, false when it was cancelled.
    static func run(seconds: Int, on screen: NSScreen) async -> Bool {
        guard seconds > 0 else { return true }
        cancel()
        return await withCheckedContinuation { c in
            continuation = c
            remaining = seconds
            let p = CountdownPanel(screen: screen) { Countdown.cancel() }
            p.show(remaining)
            panel = p
            let t = Timer(timeInterval: 1, repeats: true) { _ in
                MainActor.assumeIsolated { Countdown.tick() }
            }
            RunLoop.main.add(t, forMode: .common)
            timer = t
        }
    }

    static func cancel() { end(false) }

    private static func tick() {
        remaining -= 1
        if remaining <= 0 { end(true) } else { panel?.show(remaining) }
    }

    private static func end(_ completed: Bool) {
        timer?.invalidate(); timer = nil
        panel?.orderOut(nil); panel = nil
        let c = continuation
        continuation = nil
        c?.resume(returning: completed)
    }
}

private final class CountdownPanel: NSPanel {
    private let view: CountdownView

    init(screen: NSScreen, onCancel: @escaping () -> Void) {
        let size = CGSize(width: 180, height: 180)
        let origin = CGPoint(x: screen.frame.midX - size.width / 2, y: screen.frame.midY - size.height / 2)
        view = CountdownView(frame: CGRect(origin: .zero, size: size))
        view.onCancel = onCancel
        super.init(contentRect: CGRect(origin: origin, size: size), styleMask: [.borderless, .nonactivatingPanel],
                   backing: .buffered, defer: false)
        level = .screenSaver
        isOpaque = false
        backgroundColor = .clear
        hasShadow = true
        isReleasedWhenClosed = false
        hidesOnDeactivate = false
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        contentView = view
    }

    override var canBecomeKey: Bool { true }

    func show(_ seconds: Int) {
        view.seconds = seconds
        view.needsDisplay = true
        if !isVisible { orderFrontRegardless(); makeKey(); makeFirstResponder(view) }
        NSAccessibility.post(element: view, notification: .announcementRequested,
                             userInfo: [.announcement: "\(seconds)", .priority: NSAccessibilityPriorityLevel.high.rawValue])
    }
}

private final class CountdownView: NSView {
    var seconds = 0
    var onCancel: (() -> Void)?

    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with event: NSEvent) { onCancel?() }
    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { onCancel?() } else { super.keyDown(with: event) }
    }

    override func isAccessibilityElement() -> Bool { true }
    override func accessibilityLabel() -> String? { "Capture countdown, \(seconds) seconds. Press Escape or click to cancel." }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.black.withAlphaComponent(0.72).setFill()
        NSBezierPath(roundedRect: bounds, xRadius: 28, yRadius: 28).fill()
        let big: [NSAttributedString.Key: Any] = [.font: NSFont.monospacedDigitSystemFont(ofSize: 84, weight: .bold), .foregroundColor: NSColor.white]
        let n = "\(seconds)" as NSString
        let ns = n.size(withAttributes: big)
        n.draw(at: CGPoint(x: bounds.midX - ns.width / 2, y: bounds.midY - ns.height / 2 + 12), withAttributes: big)
        let small: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12, weight: .medium),
                                                    .foregroundColor: NSColor.white.withAlphaComponent(0.8)]
        let hint = "Esc or click to cancel" as NSString
        let hs = hint.size(withAttributes: small)
        hint.draw(at: CGPoint(x: bounds.midX - hs.width / 2, y: 18), withAttributes: small)
    }
}
