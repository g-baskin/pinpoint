import AppKit
import AVFoundation
import ScreenCaptureKit
import PinpointCore

/// One recording: an SCStream whose SCRecordingOutput writes video, system audio and the microphone to an .mp4.
/// Callbacks arrive on ScreenCaptureKit's queues and are forwarded to the controller on the main actor.
@available(macOS 15, *)
final class ScreenRecorder: NSObject, SCStreamDelegate, SCStreamOutput, SCRecordingOutputDelegate, @unchecked Sendable {
    let url: URL
    let width: Int
    let height: Int
    private let filter: SCContentFilter
    private let config: SCStreamConfiguration
    private weak var controller: RecordingController?
    private var stream: SCStream?
    private let frames = DispatchQueue(label: "pinpoint.recorder.frames")

    init(filter: SCContentFilter, config: SCStreamConfiguration, url: URL, width: Int, height: Int, controller: RecordingController) {
        self.filter = filter; self.config = config; self.url = url
        self.width = width; self.height = height; self.controller = controller
    }

    func start() async throws {
        let s = SCStream(filter: filter, configuration: config, delegate: self)
        // Some setups fail to record without a stream output attached, so add no-op ones.
        try s.addStreamOutput(self, type: .screen, sampleHandlerQueue: frames)
        if config.capturesAudio { try s.addStreamOutput(self, type: .audio, sampleHandlerQueue: frames) }
        if config.captureMicrophone { try s.addStreamOutput(self, type: .microphone, sampleHandlerQueue: frames) }
        let rc = SCRecordingOutputConfiguration()
        rc.outputURL = url
        rc.outputFileType = .mp4
        rc.videoCodecType = .h264
        try s.addRecordingOutput(SCRecordingOutput(configuration: rc, delegate: self))
        stream = s
        try await s.startCapture()
    }

    /// Stops the stream; the file is finalised when `recordingOutputDidFinishRecording` arrives.
    func stop() async {
        do { try await stream?.stopCapture() } catch {
            PinpointLog.capture.notice("stopCapture: \(error.localizedDescription, privacy: .public)")
        }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {}

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        let ns = error as NSError
        Task { @MainActor [weak controller] in controller?.recorderStopped(ns) }
    }

    func recordingOutputDidStartRecording(_ recordingOutput: SCRecordingOutput) {
        PinpointLog.capture.notice("recording started")
    }

    func recordingOutput(_ recordingOutput: SCRecordingOutput, didFailWithError error: Error) {
        let ns = error as NSError
        Task { @MainActor [weak controller] in controller?.recorderStopped(ns) }
    }

    func recordingOutputDidFinishRecording(_ recordingOutput: SCRecordingOutput) {
        Task { @MainActor [weak controller] in controller?.recorderFileFinished() }
    }
}

/// The single source of truth for recording state. Every way a recording ends goes through `finish(_:)`.
@available(macOS 15, *)
@MainActor
final class RecordingController {
    enum State { case idle, countdown, starting, recording, finishing }
    enum FinishReason { case user, quit, failed(NSError) }

    private(set) var state = State.idle { didSet { onChange?() } }
    private(set) var startedAt: Date?
    private var recorder: ScreenRecorder?
    private var outline: RecordingOutline?
    private var fileFinished = false
    private var finishWaiter: CheckedContinuation<Void, Never>?
    private var quitWhenStarted: (() -> Void)?
    private var app: String?
    private let library: LibraryStore

    var onChange: (() -> Void)?
    var onImported: ((CaptureMeta, CGImage?) -> Void)?
    var onNotice: ((String) -> Void)?
    var onError: ((Error) -> Void)?

    init(library: LibraryStore) { self.library = library }

    /// Starting, recording or finishing: a file may exist that must be saved before quitting.
    var holdsRecording: Bool { state == .starting || state == .recording || state == .finishing }

    func record(_ target: CaptureService.RecordTarget, app: String?, delay: Int) async {
        guard state == .idle else { return }
        if delay > 0 {
            state = .countdown
            let ok = await Countdown.run(seconds: delay, on: target.screen)
            guard state == .countdown else { return }
            guard ok else { state = .idle; return }
        }
        state = .starting
        self.app = app
        let settings = AppSettings.shared
        var mic = settings.recordMicrophone
        var micDenied = false
        if mic, !(await Self.microphoneAllowed()) { mic = false; micDenied = true }
        let options = CaptureService.RecordingOptions(pointer: settings.showPointerInRecordings, systemAudio: settings.recordSystemAudio, microphone: mic)
        let url = FileManager.default.temporaryDirectory
            .appendingPathComponent("pinpoint-\(UUID().uuidString)", isDirectory: true)
            .appendingPathComponent(RecordingGeometry.fileName(date: Date()))
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            let setup = try await CaptureService.recordingSetup(target, options: options)
            let rec = ScreenRecorder(filter: setup.filter, config: setup.config, url: url, width: setup.width, height: setup.height, controller: self)
            recorder = rec
            fileFinished = false
            try await rec.start()
        } catch {
            PinpointLog.capture.error("recording failed to start: \(String(describing: error), privacy: .public)")
            reset(removing: url)
            if let q = quitWhenStarted { quitWhenStarted = nil; q(); return }
            if CaptureService.isPermissionError(error) { CaptureService.showPermissionHelp() } else { onError?(error) }
            return
        }
        // A stop that arrived while starting (stream error or quit) has already moved state on.
        guard state == .starting else { return }
        startedAt = Date()
        state = .recording
        outline = RecordingOutline(target, startedAt: startedAt ?? Date()) { [weak self] in self?.stop() }
        if let q = quitWhenStarted {
            quitWhenStarted = nil
            await finish(.quit)
            q()
            return
        }
        if micDenied {
            onNotice?("Recording without the microphone: Pinpoint isn't allowed to use it. You can allow it in System Settings → Privacy & Security → Microphone.")
        }
    }

    func stop() { Task { await finish(.user) } }

    /// Saves any recording in progress, then calls `done` (used when the app quits).
    func stopForQuit(_ done: @escaping () -> Void) {
        switch state {
        case .idle: done()
        case .countdown: Countdown.cancel(); done()
        case .starting: quitWhenStarted = done
        case .recording, .finishing: Task { await finish(.quit); await waitUntilIdle(); done() }
        }
    }

    func recorderStopped(_ error: NSError) {
        PinpointLog.capture.error("recording stopped: \(error.domain, privacy: .public) \(error.code, privacy: .public) \(error.localizedDescription, privacy: .public)")
        switch state {
        case .recording: Task { await finish(.failed(error)) }
        case .finishing: recorderFileFinished()
        default: break
        }
    }

    func recorderFileFinished() {
        fileFinished = true
        let w = finishWaiter
        finishWaiter = nil
        w?.resume()
    }

    /// The one place a recording ends. Runs once; later calls while finishing are ignored.
    func finish(_ reason: FinishReason) async {
        guard state == .recording, let rec = recorder else { return }
        state = .finishing
        hideOutline()
        if case .failed = reason {} else { await rec.stop() }
        await waitForFile(timeout: 5)
        let url = rec.url
        var imported: CaptureMeta?
        var poster: CGImage?
        var after: (() -> Void)?
        if await Self.isPlayable(url) {
            poster = await Self.posterFrame(url)
            let name = "\(app ?? "Screen") recording \(Date().formatted(date: .abbreviated, time: .shortened))"
            do {
                imported = try library.createRecording(movingVideoAt: url, poster: poster, width: rec.width, height: rec.height,
                                                       name: name, sourceApp: app)
                if case .failed(let e) = reason {
                    let text = "Recording stopped early: \(Self.describe(e)). Saved what was recorded."
                    after = { [weak self] in self?.onNotice?(text) }
                }
            } catch {
                PinpointLog.storage.error("couldn't save recording: \(error.localizedDescription, privacy: .public)")
                if case .quit = reason {} else { after = { [weak self] in self?.onError?(error) } }
            }
        } else if case .quit = reason {
            PinpointLog.capture.error("recording produced no playable video on quit")
        } else if case .failed(let e) = reason {
            if CaptureService.isPermissionError(e) { after = { CaptureService.showPermissionHelp() } }
            else { after = { [weak self] in self?.onError?(LibraryError("Recording stopped: \(Self.describe(e)). Nothing was saved.")) } }
        } else {
            after = { [weak self] in self?.onError?(LibraryError("The recording didn't produce a playable video, so nothing was saved.")) }
        }
        // Reset before any alert, so a modal dialog never holds the recorder in the finishing state.
        reset(removing: imported == nil ? url : nil)
        if let imported { onImported?(imported, poster) }
        after?()
    }

    private func waitForFile(timeout: Double) async {
        guard !fileFinished else { return }
        await withCheckedContinuation { (c: CheckedContinuation<Void, Never>) in
            finishWaiter = c
            Task { @MainActor [weak self] in
                try? await Task.sleep(for: .seconds(timeout))
                guard let self, let w = self.finishWaiter else { return }
                self.finishWaiter = nil
                w.resume()
            }
        }
    }

    private func waitUntilIdle() async {
        for _ in 0..<100 where state != .idle { try? await Task.sleep(for: .milliseconds(100)) }
    }

    private func reset(removing url: URL?) {
        if let url {
            try? FileManager.default.removeItem(at: url)
            try? FileManager.default.removeItem(at: url.deletingLastPathComponent())
        } else if let dir = recorder?.url.deletingLastPathComponent() {
            try? FileManager.default.removeItem(at: dir)
        }
        hideOutline()
        recorder = nil
        startedAt = nil
        fileFinished = false
        app = nil
        state = .idle
    }

    private func hideOutline() {
        outline?.close()
        outline = nil
    }

    private static func describe(_ e: NSError) -> String {
        let text = e.localizedDescription.trimmingCharacters(in: CharacterSet(charactersIn: ". "))
        return text.isEmpty ? "error \(e.code)" : text
    }

    private static func microphoneAllowed() async -> Bool {
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized: return true
        case .notDetermined: return await AVCaptureDevice.requestAccess(for: .audio)
        default: return false
        }
    }

    /// True when the file has a video track with some length, i.e. worth keeping.
    static func isPlayable(_ url: URL) async -> Bool {
        guard FileManager.default.fileExists(atPath: url.path) else { return false }
        let asset = AVURLAsset(url: url)
        guard let tracks = try? await asset.loadTracks(withMediaType: .video), !tracks.isEmpty,
              let duration = try? await asset.load(.duration), duration.seconds > 0 else { return false }
        return true
    }

    /// The first frame (or the one at 0.5 s) as the library preview; nil when neither can be read.
    static func posterFrame(_ url: URL) async -> CGImage? {
        let gen = AVAssetImageGenerator(asset: AVURLAsset(url: url))
        gen.appliesPreferredTrackTransform = true
        for t in [CMTime.zero, CMTime(seconds: 0.5, preferredTimescale: 600)] {
            if let r = try? await gen.image(at: t) { return r.image }
        }
        return nil
    }
}
