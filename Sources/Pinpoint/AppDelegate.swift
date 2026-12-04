import AppKit
import Carbon
import SwiftUI
import PinpointCore

enum CaptureMode {
    case area, window, screen, allScreens, scrolling, recordArea, recordScreen
    var isRecording: Bool { self == .recordArea || self == .recordScreen }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    static weak var shared: AppDelegate?

    let library = LibraryStore()
    private var statusItem: NSStatusItem!
    lazy var workspace = Workspace(store: library)
    private var mainWindow: MainWindowController?
    private var settingsWindow: NSWindow?
    private var overlays: [SelectionOverlay] = []
    private var capturing = false
    private var importingImages = false
    private var scrollSession: ScrollCaptureSession?
    // Stored untyped because RecordingController needs macOS 15 and stored properties can't be availability-gated.
    private var recordingBox: AnyObject?
    private var stopRecordingItem: NSMenuItem?
    private var stopRecordingSeparator: NSMenuItem?
    private var microphoneItem: NSMenuItem?
    private var recordingTimer: Timer?

    @available(macOS 15, *)
    private var recorder: RecordingController {
        if let r = recordingBox as? RecordingController { return r }
        let r = RecordingController(library: library)
        r.onChange = { [weak self] in self?.updateRecordingUI() }
        r.onImported = { [weak self] meta, poster in self?.recordingImported(meta, poster: poster) }
        r.onNotice = { [weak self] text in self?.showNotice(text) }
        r.onError = { [weak self] error in self?.showError(error) }
        recordingBox = r
        return r
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        AppDelegate.shared = self
        NSApp.setActivationPolicy(.accessory)
        buildMainMenu()
        buildStatusItem()
        let mods = controlKey | shiftKey
        HotKeyCenter.shared.register(keyCode: kVK_ANSI_1, modifiers: mods, id: 1) { [weak self] in self?.capture(.area) }
        HotKeyCenter.shared.register(keyCode: kVK_ANSI_2, modifiers: mods, id: 2) { [weak self] in self?.capture(.window) }
        HotKeyCenter.shared.register(keyCode: kVK_ANSI_3, modifiers: mods, id: 3) { [weak self] in self?.capture(.screen) }
        HotKeyCenter.shared.register(keyCode: kVK_ANSI_4, modifiers: mods, id: 5) { [weak self] in self?.capture(.allScreens) }
        HotKeyCenter.shared.register(keyCode: kVK_ANSI_5, modifiers: mods, id: 6) { [weak self] in self?.capture(.scrolling) }
        HotKeyCenter.shared.register(keyCode: kVK_ANSI_6, modifiers: mods, id: 7) { [weak self] in self?.capture(.recordArea) }
        HotKeyCenter.shared.register(keyCode: kVK_ANSI_7, modifiers: mods, id: 8) { [weak self] in self?.capture(.recordScreen) }
        HotKeyCenter.shared.register(keyCode: kVK_ANSI_L, modifiers: mods, id: 4) { [weak self] in self?.showLibrary() }
        // No nagging at launch: the preflight check can report false even when access works. We only ask if a capture fails.
        PinpointLog.app.notice("launched; screen capture preflight = \(CaptureService.hasPermission(), privacy: .public)")
        // Opening Pinpoint shows its editor/library window, like any normal app; it keeps running in the menu bar after you close it.
        DispatchQueue.main.async { self.showMain() }
    }

    /// A recording in progress is stopped and saved to the library before Pinpoint quits.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        if Countdown.isRunning { Countdown.cancel() }
        guard #available(macOS 15, *), recordingBox != nil, recorder.holdsRecording else { return .terminateNow }
        recorder.stopForQuit { NSApp.reply(toApplicationShouldTerminate: true) }
        return .terminateLater
    }

    func applicationWillTerminate(_ notification: Notification) {
        workspace.saveCurrent()
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag { showMain() }
        return true
    }

    // MARK: Menus

    private func buildStatusItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let b = statusItem.button {
            b.image = NSImage(systemSymbolName: "camera.viewfinder", accessibilityDescription: "Pinpoint")
            b.image?.isTemplate = true
        }
        let menu = NSMenu()
        menu.autoenablesItems = false
        menu.delegate = self
        @discardableResult
        func item(_ title: String, _ action: Selector, _ key: String = "", _ mods: NSEvent.ModifierFlags = []) -> NSMenuItem {
            let i = NSMenuItem(title: title, action: action, keyEquivalent: key)
            i.keyEquivalentModifierMask = mods
            i.target = self
            menu.addItem(i)
            return i
        }
        let stop = item("Stop Recording", #selector(stopRecordingAction))
        stop.image = NSImage(systemSymbolName: "stop.circle.fill", accessibilityDescription: nil)
        stop.isHidden = true
        let stopSep = NSMenuItem.separator()
        stopSep.isHidden = true
        menu.addItem(stopSep)
        stopRecordingItem = stop
        stopRecordingSeparator = stopSep
        item("Capture Area or Window", #selector(captureArea), "1", [.control, .shift])
        item("Capture Window", #selector(captureWindow), "2", [.control, .shift])
        item("Capture Full Screen", #selector(captureScreen), "3", [.control, .shift])
        item("Capture All Screens", #selector(captureAllScreens), "4", [.control, .shift])
        item("Scrolling Capture", #selector(captureScrolling), "5", [.control, .shift])
        menu.addItem(.separator())
        let recArea = item("Record Area or Window", #selector(recordArea), "6", [.control, .shift])
        let recScreen = item("Record Full Screen", #selector(recordScreen), "7", [.control, .shift])
        let mic = item("Record Microphone", #selector(toggleRecordMicrophone))
        mic.state = AppSettings.shared.recordMicrophone ? .on : .off
        microphoneItem = mic
        if #unavailable(macOS 15) {
            for i in [recArea, recScreen, mic] { i.isEnabled = false }
            for i in [recArea, recScreen] { i.title += " (Needs macOS 15)" }
        }
        let delayItem = NSMenuItem(title: "Capture Delay", action: nil, keyEquivalent: "")
        let delayMenu = NSMenu(title: "Capture Delay")
        delayMenu.autoenablesItems = false
        delayMenu.delegate = self
        for seconds in CaptureDelay.options {
            let i = NSMenuItem(title: CaptureDelay.label(seconds), action: #selector(setCaptureDelay(_:)), keyEquivalent: "")
            i.target = self
            i.tag = seconds
            delayMenu.addItem(i)
        }
        delayItem.submenu = delayMenu
        menu.addItem(delayItem)
        menu.addItem(.separator())
        item("Open Pinpoint", #selector(showMainAction))
        item("Open Image…", #selector(openImage))
        item("Library", #selector(showLibraryAction), "l", [.control, .shift])
        item("Settings…", #selector(showSettingsAction), ",", [.command])
        menu.addItem(.separator())
        item("Quit Pinpoint", #selector(quit), "q", [.command])
        statusItem.menu = menu
    }

    /// Standard menu bar (visible while an editor/library is open) so ⌘Z, ⌘C, ⌘S etc. work.
    private func buildMainMenu() {
        let main = NSMenu()
        func sub(_ title: String, _ items: [NSMenuItem]) {
            let top = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            let m = NSMenu(title: title)
            items.forEach { m.addItem($0) }
            top.submenu = m
            main.addItem(top)
        }
        func mi(_ t: String, _ a: Selector?, _ k: String, _ mods: NSEvent.ModifierFlags = [.command], target: AnyObject? = nil) -> NSMenuItem {
            let i = NSMenuItem(title: t, action: a, keyEquivalent: k); i.keyEquivalentModifierMask = mods; i.target = target; return i
        }
        sub("Pinpoint", [mi("About Pinpoint", #selector(NSApplication.orderFrontStandardAboutPanel(_:)), ""),
                        .separator(), mi("Settings…", #selector(showSettingsAction), ",", target: self),
                        .separator(), mi("Quit Pinpoint", #selector(quit), "q", target: self)])
        sub("File", [mi("Capture Area or Window", #selector(captureArea), "1", [.control, .shift], target: self),
                     mi("Scrolling Capture", #selector(captureScrolling), "5", [.control, .shift], target: self),
                     mi("Record Area or Window", #selector(recordArea), "6", [.control, .shift], target: self),
                     mi("Record Full Screen", #selector(recordScreen), "7", [.control, .shift], target: self),
                     mi("Open Image…", #selector(openImage), "o", target: self),
                     mi("Library", #selector(showLibraryAction), "l", [.control, .shift], target: self),
                     .separator(),
                     mi("Save to Library", #selector(NSDocument.save(_:)), "s"),
                     mi("Export…", Selector(("exportDocument:")), "e", [.command, .shift]),
                     mi("Close", #selector(NSWindow.performClose(_:)), "w")])
        sub("Edit", [mi("Undo", Selector(("undo:")), "z"), mi("Redo", Selector(("redo:")), "z", [.command, .shift]),
                     .separator(),
                     mi("Cut", #selector(NSText.cut(_:)), "x"), mi("Copy", #selector(NSText.copy(_:)), "c"),
                     mi("Paste", #selector(NSText.paste(_:)), "v"), mi("Delete", #selector(NSText.delete(_:)), ""),
                     mi("Select All", #selector(NSText.selectAll(_:)), "a")])
        sub("Window", [mi("Minimize", #selector(NSWindow.performMiniaturize(_:)), "m")])
        NSApp.mainMenu = main
    }

    @objc func captureArea() { capture(.area) }
    @objc func captureWindow() { capture(.window) }
    @objc func captureScreen() { capture(.screen) }
    @objc func captureAllScreens() { capture(.allScreens) }
    @objc func captureScrolling() { capture(.scrolling) }
    @objc func recordArea() { capture(.recordArea) }
    @objc func recordScreen() { capture(.recordScreen) }
    @objc func stopRecordingAction() {
        if #available(macOS 15, *), recordingBox != nil, recorder.state == .recording { recorder.stop() }
    }
    @objc func setCaptureDelay(_ sender: NSMenuItem) { AppSettings.shared.captureDelay = CaptureDelay.normalized(sender.tag) }
    @objc func toggleRecordMicrophone() { AppSettings.shared.recordMicrophone.toggle() }

    func menuNeedsUpdate(_ menu: NSMenu) {
        if menu === statusItem?.menu {
            microphoneItem?.state = AppSettings.shared.recordMicrophone ? .on : .off
            return
        }
        let current = AppSettings.shared.captureDelay
        for i in menu.items { i.state = i.tag == current ? .on : .off }
    }
    @objc func showLibraryAction() { showLibrary() }
    @objc func showMainAction() { showMain() }
    @objc func showSettingsAction() { showSettings() }
    @objc func quit() { NSApp.terminate(nil) }

    // MARK: Capture flow

    func capture(_ mode: CaptureMode) {
        // Any capture or record shortcut during a countdown cancels it and starts nothing new.
        if Countdown.isRunning { Countdown.cancel(); return }
        if mode.isRecording {
            guard #available(macOS 15, *) else { showError(LibraryError("Screen recording needs macOS 15 or later.")); return }
            switch recorder.state {
            case .recording: recorder.stop(); return
            case .starting, .finishing, .countdown: return
            case .idle: break
            }
        }
        // During a scrolling capture its shortcut means "Done"; other captures wait until it ends.
        if let session = scrollSession { if mode == .scrolling { session.finish() }; return }
        guard !capturing else { return }
        if mode == .recordScreen {
            startRecording(.screen(CaptureService.screenUnderMouse()), app: NSWorkspace.shared.frontmostApplication?.localizedName)
            return
        }
        capturing = true
        // Recordings count down after the area is picked; screenshots before the screen is grabbed.
        let delay = mode.isRecording ? 0 : AppSettings.shared.captureDelay
        Task {
            if delay > 0, !(await Countdown.run(seconds: delay, on: CaptureService.screenUnderMouse())) {
                capturing = false
                return
            }
            let mouseScreen = CaptureService.screenUnderMouse()
            let frontRunning = NSWorkspace.shared.frontmostApplication
            let frontApp = frontRunning?.localizedName
            let windows = CaptureService.visibleWindows()
            do {
                if mode == .screen {
                    await finishCapture(try await CaptureService.captureScreen(mouseScreen), app: frontApp)
                    return
                }
                if mode == .allScreens {
                    await finishCapture(try await CaptureService.captureAllScreens(), app: frontApp)
                    return
                }
                // Freeze every display and show the picker on all of them at once.
                var frozenShots: [(NSScreen, CGImage)] = []
                for s in NSScreen.screens { frozenShots.append((s, try await CaptureService.captureScreen(s))) }
                overlays = frozenShots.map { screen, frozen in
                    SelectionOverlay(screen: screen, frozen: frozen, windows: windows, preferWindow: mode == .window,
                                     scrolling: mode == .scrolling, recording: mode == .recordArea) { [weak self] result in
                        guard let self else { return }
                        self.overlays.forEach { $0.dismiss() }
                        self.overlays.removeAll()
                        Task { @MainActor in
                            await self.handleSelection(result, frozen: frozen, mode: mode, screen: screen, app: frontApp, frontRunning: frontRunning)
                        }
                    }
                }
                for o in overlays where o.targetScreen != mouseScreen { o.present(makeKey: false) }
                overlays.first { $0.targetScreen == mouseScreen }?.present(makeKey: true)
            } catch {
                capturing = false
                PinpointLog.capture.error("capture failed: \(String(describing: error), privacy: .public) preflight=\(CaptureService.hasPermission(), privacy: .public)")
                if CaptureService.isPermissionError(error) { CaptureService.showPermissionHelp() } else { showError(error) }
            }
        }
    }

    private func handleSelection(_ result: SelectionResult, frozen: CGImage, mode: CaptureMode, screen: NSScreen, app: String?,
                                 frontRunning: NSRunningApplication?) async {
        let scale = screen.backingScaleFactor
        if mode.isRecording {
            capturing = false
            switch result {
            case .region(let r): startRecording(.area(r, screen), app: app)
            case .window(let w, _): startRecording(.window(w, screen), app: w.owner)
            case .cancelled, .allScreens, .scrolling: break
            }
            return
        }
        switch result {
        case .cancelled:
            capturing = false
        case .allScreens:
            do { await finishCapture(try await CaptureService.captureAllScreens(), app: app) }
            catch { capturing = false; showError(error) }
        case .region(let r):
            if let img = frozen.cropping(to: r) { await finishCapture(img, app: app) } else { capturing = false }
        case .window(let w, let r):
            // Window mode grabs the window itself (even the parts hidden behind others); area mode keeps what was on screen.
            if mode == .window, let img = try? await CaptureService.captureWindow(w.id, scale: scale) {
                await finishCapture(img, app: w.owner)
            } else if let img = frozen.cropping(to: r) {
                await finishCapture(img, app: w.owner)
            } else { capturing = false }
        case .scrolling(let r):
            await startScrolling(CGRect(x: r.minX / scale, y: r.minY / scale, width: r.width / scale, height: r.height / scale),
                                 screen: screen, app: app, frontRunning: frontRunning)
        }
    }

    private func startScrolling(_ rect: CGRect, screen: NSScreen, app: String?, frontRunning: NSRunningApplication?) async {
        let session = ScrollCaptureSession(screen: screen, rect: rect, scale: screen.backingScaleFactor, previousApp: frontRunning) { [weak self] image in
            guard let self else { return }
            self.scrollSession = nil
            if let image { Task { await self.finishCapture(image, app: app) } } else { self.capturing = false }
        }
        scrollSession = session
        do { try await session.start() } catch {
            // A session finished during start() may already have been replaced by a newer one.
            guard scrollSession === session else { return }
            scrollSession = nil
            capturing = false
            PinpointLog.capture.error("scrolling capture failed: \(String(describing: error), privacy: .public)")
            if CaptureService.isPermissionError(error) { CaptureService.showPermissionHelp() } else { showError(error) }
        }
    }

    private func finishCapture(_ image: CGImage, app: String?) async {
        defer { capturing = false }
        let settings = AppSettings.shared
        let openEditor = settings.openEditorAfterCapture
        let copy = settings.copyAfterCapture
        do {
            let (meta, review) = try await publishStill(
                image, name: "\(app ?? "Screen") \(Date().formatted(date: .abbreviated, time: .shortened))", app: app,
                protect: settings.autoRedactOnCapture, copy: copy, terms: settings.redactTerms)
            if openEditor || review { self.openEditor(meta: meta, image: image) }
            if review { showRedactionReview(copyRequested: copy) }
        } catch { showError(error) }
    }

    private func publishStill(_ image: CGImage, name: String, app: String?, protect: Bool, copy: Bool,
                              terms: [String]) async throws -> (CaptureMeta, Bool) {
        let store = library
        let (meta, publication, saveFailed) = try await Task.detached(priority: .userInitiated) {
            let publication = StillCapturePublication.prepare(image, protect: protect, copyRequested: copy, terms: terms,
                scan: { try Analyzer.analyzeForPublication($0, customTerms: $1) },
                render: { Renderer.flatten(base: $0, annotations: $1, crop: nil) })
            let original = try store.create(image: image, name: name, sourceApp: app)
            if protect, let rendered = publication.image {
                var marked = original
                marked.annotations = publication.annotations
                do { try store.save(marked, rendered: rendered); return (marked, publication, false) }
                catch { PinpointLog.storage.error("Couldn't save automatic redactions") }
                return (original, publication, true)
            }
            return (original, publication, false)
        }.value
        var copied = false
        if !saveFailed {
            do { copied = try publication.copy { try Clipboard.writeCapturePNG($0) } }
            catch { PinpointLog.capture.error("Couldn't write capture to clipboard") }
        }
        NotificationCenter.default.post(name: .pinpointLibraryChanged, object: nil)
        postProcess(meta: meta, image: image, publication: publication)
        return (meta, saveFailed || publication.needsReview(copied: copied))
    }

    private func showRedactionReview(copyRequested: Bool) {
        let alert = NSAlert()
        alert.messageText = copyRequested ? "Capture not copied" : "Image needs redaction review"
        alert.informativeText = "The original was kept in your library. Review the image in the editor before sharing."
        activate()
        alert.runModal()
    }

    // MARK: Recording

    private func startRecording(_ target: CaptureService.RecordTarget, app: String?) {
        guard #available(macOS 15, *) else { return }
        let rc = recorder
        let delay = AppSettings.shared.captureDelay
        Task { await rc.record(target, app: app, delay: delay) }
    }

    @available(macOS 15, *)
    private func recordingImported(_ meta: CaptureMeta, poster: CGImage?) {
        NotificationCenter.default.post(name: .pinpointLibraryChanged, object: nil)
        if AppSettings.shared.openEditorAfterCapture, let url = library.videoURL(meta.id) { NSWorkspace.shared.open(url) }
        if let poster { postProcess(meta: meta, image: poster, publication: .unprotected(poster)) }
        RecordingHandoffBuilder.shared.build(meta.id, store: library)
    }

    /// Red icon with elapsed time and a Stop item while a recording runs.
    private func updateRecordingUI() {
        guard #available(macOS 15, *), let button = statusItem.button else { return }
        let state = recorder.state
        let active = state == .recording || state == .finishing
        stopRecordingItem?.isHidden = !active
        stopRecordingSeparator?.isHidden = !active
        stopRecordingItem?.title = state == .finishing ? "Saving Recording…" : "Stop Recording"
        stopRecordingItem?.isEnabled = state == .recording
        if active {
            statusItem.length = NSStatusItem.variableLength
            button.image = NSImage(systemSymbolName: "record.circle", accessibilityDescription: "Pinpoint is recording")
            button.image?.isTemplate = false
            button.contentTintColor = .systemRed
            button.imagePosition = .imageLeading
            updateElapsed()
            if recordingTimer == nil {
                let t = Timer(timeInterval: 1, repeats: true) { _ in MainActor.assumeIsolated { AppDelegate.shared?.updateElapsed() } }
                RunLoop.main.add(t, forMode: .common)
                recordingTimer = t
            }
        } else {
            recordingTimer?.invalidate(); recordingTimer = nil
            statusItem.length = NSStatusItem.squareLength
            button.title = ""
            button.contentTintColor = nil
            button.imagePosition = .imageOnly
            button.image = NSImage(systemSymbolName: "camera.viewfinder", accessibilityDescription: "Pinpoint")
            button.image?.isTemplate = true
        }
    }

    private func updateElapsed() {
        guard #available(macOS 15, *), let start = recorder.startedAt else { statusItem.button?.title = ""; return }
        let secs = max(0, Int(Date().timeIntervalSince(start)))
        statusItem.button?.title = String(format: " %d:%02d", secs / 60, secs % 60)
    }

    /// Background: OCR for search + offline name, then optional AI name & tags.
    private func postProcess(meta: CaptureMeta, image: CGImage, publication: StillCapturePublication) {
        let store = library
        let useAI = !publication.isProtected && AppSettings.shared.autoNameWithAI && AppSettings.shared.isAIConfigured
        var aiClient: LLMClient?
        if useAI {
            do { aiClient = try AppSettings.shared.makeClient(fast: true) } catch { PinpointLog.ai.error("AI naming unavailable: \(error.localizedDescription, privacy: .public)") }
        }
        let client = aiClient
        Task.detached(priority: .utility) {
            guard var m = store.meta(meta.id) else { return }
            let analysis = (try? Analyzer.analyze(image, faces: false)) ?? Analysis(lines: [], sensitive: [])
            m.ocrText = analysis.fullText
            m.name = Analyzer.suggestedName(from: analysis.lines, app: meta.sourceApp)
            if meta.isRecording {
                let fallback = Analyzer.suggestedName(from: [], app: meta.sourceApp)
                m.name = m.name == fallback ? meta.name : "Recording: \(m.name)"
            }
            if let client {
                do {
                    try await publication.nameWithAI { allowedImage in
                        let r = try await Assistants(client: client).nameAndTags(image: allowedImage, ocrText: m.ocrText, app: m.sourceApp)
                        m.name = r.name; m.tags = r.tags; m.aiNamed = true
                    }
                } catch { PinpointLog.ai.error("AI naming failed: \(error.localizedDescription, privacy: .public)") }
            }
            let final = m
            await MainActor.run {
                // Don't clobber edits the user made in an open editor meanwhile.
                var toWrite = final
                if let ed = self.workspace.editor, ed.meta.id == final.id {
                    if ed.meta.name == meta.name { ed.meta.name = final.name }
                    if ed.meta.tags.isEmpty { ed.meta.tags = final.tags }
                    ed.meta.ocrText = final.ocrText
                    ed.meta.aiNamed = final.aiNamed
                    toWrite = ed.meta
                }
                do { try store.writeMeta(toWrite) }
                catch { PinpointLog.storage.error("couldn't save capture info: \(error.localizedDescription, privacy: .public)") }
                NotificationCenter.default.post(name: .pinpointLibraryChanged, object: nil)
            }
        }
    }

    // MARK: Windows

    /// Opens a capture in the single Pinpoint window.
    @discardableResult
    func openEditor(meta: CaptureMeta, image: CGImage) -> EditorModel? {
        workspace.open(meta: meta, image: image)
        showMain()
        return workspace.editor
    }

    func openEditor(id: UUID) {
        workspace.open(id: id)
        showMain()
    }

    func showMain(mode: Workspace.Mode? = nil) {
        if mainWindow == nil { mainWindow = MainWindowController(ws: workspace) }
        if let mode { workspace.mode = mode }
        workspace.library.reload()
        mainWindow?.showWindow(nil)
        activate()
    }

    func mainWindowClosed() {
        DispatchQueue.main.async { self.updateActivationPolicy() }
    }

    @objc func openImage() {
        guard !importingImages else { return }
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.image]
        panel.allowsMultipleSelection = true
        activate()
        guard panel.runModal() == .OK else { return }
        importingImages = true
        let protect = AppSettings.shared.autoRedactOnCapture
        let terms = AppSettings.shared.redactTerms
        let urls = panel.urls
        Task {
            defer { importingImages = false }
            var failed: [String] = []
            var reviewTarget: UUID?
            for url in urls {
                guard let img = ImageFiles.load(url) else { failed.append("\(url.lastPathComponent): not a readable image"); continue }
                do {
                    let (meta, review) = try await publishStill(img, name: url.deletingPathExtension().lastPathComponent,
                                                                app: nil, protect: protect, copy: false, terms: terms)
                    if review { reviewTarget = meta.id }
                    openEditor(meta: meta, image: img)
                } catch { failed.append("\(url.lastPathComponent): \(error.localizedDescription)") }
            }
            if let id = reviewTarget {
                if workspace.editor?.meta.id != id { openEditor(id: id) }
                showRedactionReview(copyRequested: false)
            }
            if !failed.isEmpty { showError(LLMError("Couldn't open \(failed.count == 1 ? "1 file" : "\(failed.count) files"):\n" + failed.joined(separator: "\n"))) }
        }
    }

    func showLibrary() { showMain(mode: .library) }

    func showSettings() {
        if settingsWindow == nil {
            let w = NSWindow(contentRect: CGRect(x: 0, y: 0, width: 520, height: 560), styleMask: [.titled, .closable], backing: .buffered, defer: false)
            w.title = "Pinpoint Settings"
            w.isReleasedWhenClosed = false
            w.contentView = NSHostingView(rootView: SettingsView())
            w.center()
            NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: w, queue: .main) { [weak self] _ in
                Task { @MainActor in self?.updateActivationPolicy() }
            }
            settingsWindow = w
        }
        settingsWindow?.makeKeyAndOrderFront(nil)
        activate()
    }

    /// Show in the Dock / ⌘-Tab only while a real window is open; otherwise live in the menu bar.
    private func activate() {
        if NSApp.activationPolicy() != .regular { NSApp.setActivationPolicy(.regular) }
        NSApp.activate(ignoringOtherApps: true)
    }

    private func updateActivationPolicy() {
        let anyOpen = (mainWindow?.window?.isVisible ?? false) || (settingsWindow?.isVisible ?? false)
        if !anyOpen { NSApp.setActivationPolicy(.accessory) }
    }

    private func showNotice(_ text: String) {
        let a = NSAlert()
        a.messageText = "Recording"
        a.informativeText = text
        activate()
        a.runModal()
    }

    private func showError(_ error: Error) {
        let a = NSAlert(error: error)
        activate()
        a.runModal()
    }
}
