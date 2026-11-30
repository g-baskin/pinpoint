import AppKit
import PinpointCore

/// A red frame around what is being recorded, plus a Stop control with the elapsed time just outside it.
/// Both are Pinpoint windows, so recordings and screenshots leave them out.
@MainActor
final class RecordingOutline {
    private static let border: CGFloat = 3
    private let panel: NSPanel
    private let controls: RecordingControls
    private var timer: Timer?
    private var clock: Timer?

    init(_ target: CaptureService.RecordTarget, startedAt: Date, onStop: @escaping () -> Void) {
        controls = RecordingControls(startedAt: startedAt, onStop: onStop)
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
        let c = Timer(timeInterval: 0.5, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.controls.tick() }
        }
        RunLoop.main.add(c, forMode: .common)
        clock = c
    }

    func close() {
        timer?.invalidate()
        timer = nil
        clock?.invalidate()
        clock = nil
        panel.orderOut(nil)
        panel.close()
        controls.close()
    }

    /// Draws just outside the rect so it doesn't cover the content; at a screen edge it stays on screen.
    private func place(_ rect: CGRect, within bounds: CGRect?) {
        var frame = rect.insetBy(dx: -Self.border, dy: -Self.border)
        if let bounds { frame = frame.intersection(bounds) }
        guard !frame.isNull, frame.width > 0, frame.height > 0 else { panel.orderOut(nil); return }
        panel.setFrame(frame, display: true)
        if !panel.isVisible { panel.orderFrontRegardless() }
        let screen = NSScreen.screens.first { $0.frame.intersects(frame) } ?? NSScreen.main
        controls.place(around: frame, in: screen?.visibleFrame ?? frame)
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

/// The floating Stop button and elapsed time shown next to a recording.
@MainActor
private final class RecordingControls {
    private let panel: NSPanel
    private let time = NSTextField(labelWithString: "0:00")
    private let startedAt: Date
    private let onStop: () -> Void

    init(startedAt: Date, onStop: @escaping () -> Void) {
        self.startedAt = startedAt
        self.onStop = onStop
        panel = NSPanel(contentRect: CGRect(x: 0, y: 0, width: 150, height: 36), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .statusBar
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.sharingType = .none
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.becomesKeyOnlyIfNeeded = true
        panel.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenAuxiliary]

        let bg = NSVisualEffectView()
        bg.material = .hudWindow
        bg.blendingMode = .behindWindow
        bg.state = .active
        bg.wantsLayer = true
        bg.layer?.cornerRadius = 10
        bg.layer?.masksToBounds = true

        let dot = NSImageView(image: NSImage(systemSymbolName: "record.circle.fill", accessibilityDescription: nil) ?? NSImage())
        dot.contentTintColor = .systemRed
        time.font = .monospacedDigitSystemFont(ofSize: 13, weight: .semibold)
        time.textColor = .labelColor
        time.setAccessibilityLabel("Elapsed recording time")
        let stop = FirstClickButton()
        stop.title = "Stop"
        stop.bezelStyle = .rounded
        stop.controlSize = .regular
        stop.image = NSImage(systemSymbolName: "stop.fill", accessibilityDescription: nil)
        stop.imagePosition = .imageLeading
        stop.contentTintColor = .systemRed
        stop.setAccessibilityLabel("Stop Recording")
        stop.toolTip = "Stop recording"
        stop.onPress = { [weak self] in self?.onStop() }

        let row = NSStackView(views: [dot, time, stop])
        row.orientation = .horizontal
        row.spacing = 8
        row.edgeInsets = NSEdgeInsets(top: 5, left: 10, bottom: 5, right: 6)
        row.translatesAutoresizingMaskIntoConstraints = false
        bg.addSubview(row)
        NSLayoutConstraint.activate([
            row.leadingAnchor.constraint(equalTo: bg.leadingAnchor), row.trailingAnchor.constraint(equalTo: bg.trailingAnchor),
            row.topAnchor.constraint(equalTo: bg.topAnchor), row.bottomAnchor.constraint(equalTo: bg.bottomAnchor),
        ])
        panel.contentView = bg
        panel.setContentSize(row.fittingSize)
    }

    func tick() { time.stringValue = RecordingHandoff.timestamp(Date().timeIntervalSince(startedAt)) }

    /// Puts the controls just outside the outline (below, else above, else inside its bottom edge).
    func place(around outline: CGRect, in visible: CGRect) {
        let origin = RecordingGeometry.controlOrigin(around: outline, size: panel.frame.size, in: visible)
        panel.setFrameOrigin(origin)
        if !panel.isVisible { tick(); panel.orderFrontRegardless() }
    }

    func close() {
        panel.orderOut(nil)
        panel.close()
    }
}

/// Works on the first click even though Pinpoint isn't the active app while recording.
private final class FirstClickButton: NSButton {
    var onPress: (() -> Void)?

    override init(frame: NSRect) {
        super.init(frame: frame)
        target = self
        action = #selector(press)
    }

    required init?(coder: NSCoder) { nil }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    @objc private func press() { onPress?() }
}
