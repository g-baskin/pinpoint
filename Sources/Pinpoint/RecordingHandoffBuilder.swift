import AVFoundation
import Foundation
import Speech
import PinpointCore

/// Builds a recording's handoff for coding agents, entirely on this Mac: an on-device transcript, key frames
/// as JPEGs, and handoff.md interleaving both by time. One build runs per capture at a time.
@available(macOS 15, *)
@MainActor
final class RecordingHandoffBuilder {
    static let shared = RecordingHandoffBuilder()
    private var running: [UUID: Task<URL, Error>] = [:]

    func isBuilding(_ id: UUID) -> Bool { running[id] != nil }

    /// Starts a build (or joins the one already running) and returns it; the value is handoff.md's URL.
    @discardableResult
    func build(_ id: UUID, store: LibraryStore) -> Task<URL, Error> {
        if let t = running[id] { return t }
        let t = Task.detached(priority: .utility) { try await Self.run(id, store: store) }
        running[id] = t
        Task { [weak self] in
            do { _ = try await t.value } catch {
                PinpointLog.storage.error("handoff build failed: \(error.localizedDescription, privacy: .public)")
            }
            self?.running[id] = nil
            NotificationCenter.default.post(name: .pinpointLibraryChanged, object: nil)
        }
        return t
    }

    /// handoff.md for the capture, building it first if it's missing or a build is still running.
    func markdownURL(_ id: UUID, store: LibraryStore) async throws -> URL {
        let url = store.handoffMarkdownURL(id)
        if running[id] == nil, FileManager.default.fileExists(atPath: url.path) { return url }
        return try await build(id, store: store).value
    }

    // MARK: Build

    nonisolated private static func run(_ id: UUID, store: LibraryStore) async throws -> URL {
        let fm = FileManager.default
        guard let meta = store.meta(id), let video = store.videoURL(id) else { throw LibraryError("The recording's video is missing.") }
        let asset = AVURLAsset(url: video)
        let duration = try await asset.load(.duration).seconds
        guard duration.isFinite, duration > 0 else { throw LibraryError("The recording has no length.") }

        let final = store.handoffFolder(id)
        let staging = store.folder(id).appendingPathComponent("handoff.tmp-\(UUID().uuidString)", isDirectory: true)
        let framesDir = staging.appendingPathComponent("frames", isDirectory: true)
        try fm.createDirectory(at: framesDir, withIntermediateDirectories: true)
        do {
            let (words, note) = await transcribe(asset)
            let segments = RecordingHandoff.segments(words: words)
            let frames = try await saveKeyFrames(asset, duration: duration, speechStarts: segments.map(\.start), to: framesDir)
            let record = HandoffRecord(name: meta.name, app: meta.sourceApp, duration: duration, segments: segments,
                                       frames: frames, transcriptNote: note)
            let enc = JSONEncoder()
            enc.outputFormatting = [.prettyPrinted, .sortedKeys]
            try enc.encode(segments).write(to: staging.appendingPathComponent("transcript.json"), options: .atomic)
            try enc.encode(record).write(to: staging.appendingPathComponent("handoff.json"), options: .atomic)
            let md = RecordingHandoff.markdown(record, frameDirectory: final.appendingPathComponent("frames").path, videoPath: video.path)
            try md.write(to: staging.appendingPathComponent("handoff.md"), atomically: true, encoding: .utf8)
            if fm.fileExists(atPath: final.path) { try fm.removeItem(at: final) }
            try fm.moveItem(at: staging, to: final)
        } catch {
            try? fm.removeItem(at: staging)
            throw error
        }
        PinpointLog.storage.notice("handoff built")
        return store.handoffMarkdownURL(id)
    }

    // MARK: Transcript

    /// Recognised words, or none plus a note saying why there's no transcript.
    nonisolated private static func transcribe(_ asset: AVURLAsset) async -> ([TranscriptWord], String?) {
        let tracks = (try? await asset.loadTracks(withMediaType: .audio)) ?? []
        guard !tracks.isEmpty else { return ([], "the recording has no audio. Turn on Record Microphone in the menu bar menu to record your voice.") }
        guard await speechAllowed() else {
            return ([], "speech recognition is off for Pinpoint (System Settings → Privacy & Security → Speech Recognition).")
        }
        guard let recognizer = SFSpeechRecognizer(locale: Locale.current) ?? SFSpeechRecognizer(locale: Locale(identifier: "en-US")),
              recognizer.supportsOnDeviceRecognition else {
            return ([], "on-device speech recognition isn't available for this Mac's language.")
        }
        let audio = FileManager.default.temporaryDirectory.appendingPathComponent("pinpoint-handoff-\(UUID().uuidString).m4a")
        defer { try? FileManager.default.removeItem(at: audio) }
        do { try await mixAudio(asset, tracks: tracks, to: audio) } catch {
            PinpointLog.capture.error("handoff audio mix failed: \(error.localizedDescription, privacy: .public)")
            return ([], "the recording's audio couldn't be read.")
        }
        let loud = FileManager.default.temporaryDirectory.appendingPathComponent("pinpoint-handoff-\(UUID().uuidString).caf")
        defer { try? FileManager.default.removeItem(at: loud) }
        let source: URL
        do { source = try normalize(audio, to: loud) ? loud : audio } catch {
            PinpointLog.capture.notice("handoff audio boost skipped: \(error.localizedDescription, privacy: .public)")
            source = audio
        }
        let req = SFSpeechURLRecognitionRequest(url: source)
        req.requiresOnDeviceRecognition = true
        req.addsPunctuation = true
        req.shouldReportPartialResults = false
        let collector = WordCollector()
        let (words, error) = await collector.run(recognizer: recognizer, request: req)
        if words.isEmpty, let error {
            PinpointLog.capture.notice("handoff transcript: \(error.localizedDescription, privacy: .public)")
        }
        return (words, nil)
    }

    nonisolated private static func speechAllowed() async -> Bool {
        switch SFSpeechRecognizer.authorizationStatus() {
        case .authorized: return true
        case .notDetermined:
            return await withCheckedContinuation { c in SFSpeechRecognizer.requestAuthorization { c.resume(returning: $0 == .authorized) } }
        default: return false
        }
    }

    /// System audio and the microphone may be separate tracks; exporting them together mixes them into one file.
    nonisolated private static func mixAudio(_ asset: AVURLAsset, tracks: [AVAssetTrack], to url: URL) async throws {
        let comp = AVMutableComposition()
        for track in tracks {
            let range = try await track.load(.timeRange)
            guard let t = comp.addMutableTrack(withMediaType: .audio, preferredTrackID: kCMPersistentTrackID_Invalid) else { continue }
            try t.insertTimeRange(range, of: track, at: range.start)
        }
        guard let session = AVAssetExportSession(asset: comp, presetName: AVAssetExportPresetAppleM4A) else {
            throw LibraryError("Couldn't prepare the audio for transcription.")
        }
        try await session.export(to: url, as: .m4a)
    }

    /// Quiet microphones (built-in ones often peak around -24 dB) make the recognizer report no speech, so raise the peak to about -1 dB.
    /// Returns false when the audio is already loud enough or silent; reads in one-second chunks so long recordings stay small in memory.
    nonisolated private static func normalize(_ input: URL, to output: URL) throws -> Bool {
        let file = try AVAudioFile(forReading: input)
        let format = file.processingFormat
        let chunk = AVAudioFrameCount(max(1, format.sampleRate))
        guard let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: chunk) else { return false }
        var peak: Float = 0
        while file.framePosition < file.length {
            try file.read(into: buffer, frameCount: chunk)
            guard let data = buffer.floatChannelData else { return false }
            for ch in 0..<Int(format.channelCount) {
                for i in 0..<Int(buffer.frameLength) { peak = max(peak, abs(data[ch][i])) }
            }
        }
        guard peak > 0.0005 else { return false }
        let gain = min(0.9 / peak, 30)
        PinpointLog.capture.notice("handoff audio peak \(peak, privacy: .public), gain \(gain, privacy: .public)")
        guard gain > 1.5 else { return false }
        file.framePosition = 0
        let out = try AVAudioFile(forWriting: output, settings: format.settings, commonFormat: .pcmFormatFloat32, interleaved: false)
        while file.framePosition < file.length {
            try file.read(into: buffer, frameCount: chunk)
            guard let data = buffer.floatChannelData else { return false }
            for ch in 0..<Int(format.channelCount) {
                for i in 0..<Int(buffer.frameLength) { data[ch][i] *= gain }
            }
            try out.write(from: buffer)
        }
        return true
    }

    // MARK: Frames

    /// Samples about once a second (at most 600 samples), picks the key frames and writes them as JPEGs.
    nonisolated private static func saveKeyFrames(_ asset: AVURLAsset, duration: Double, speechStarts: [Double], to dir: URL) async throws -> [KeyFrame] {
        let step = max(1, duration / 600)
        var times = Array(stride(from: 0.0, to: duration, by: step))
        let lastTime = max(0, duration - 0.1)
        if let l = times.last, lastTime - l > 0.3 { times.append(lastTime) }

        let sampler = AVAssetImageGenerator(asset: asset)
        sampler.appliesPreferredTrackTransform = true
        sampler.maximumSize = CGSize(width: 64, height: 64)
        let tol = CMTime(seconds: min(0.5, step / 2), preferredTimescale: 600)
        sampler.requestedTimeToleranceBefore = tol
        sampler.requestedTimeToleranceAfter = tol
        var samples: [FrameSample] = []
        for await result in sampler.images(for: times.map { CMTime(seconds: $0, preferredTimescale: 600) }) {
            guard let image = try? result.image else { continue }
            samples.append(FrameSample(time: result.requestedTime.seconds, signature: RecordingHandoff.signature(image)))
        }
        let picked = RecordingHandoff.pickKeyFrames(samples: samples, speechStarts: speechStarts)

        let grabber = AVAssetImageGenerator(asset: asset)
        grabber.appliesPreferredTrackTransform = true
        let edge = CGFloat(RecordingHandoff.frameMaxDimension)
        grabber.maximumSize = CGSize(width: edge, height: edge)
        let fine = CMTime(seconds: 0.1, preferredTimescale: 600)
        grabber.requestedTimeToleranceBefore = fine
        grabber.requestedTimeToleranceAfter = fine
        var frames: [KeyFrame] = []
        for t in picked {
            guard let image = try? await grabber.image(at: CMTime(seconds: t, preferredTimescale: 600)).image else { continue }
            let name = RecordingHandoff.frameFileName(index: frames.count, time: t)
            try ImageFiles.write(image, to: dir.appendingPathComponent(name), type: .jpeg, quality: 0.8)
            frames.append(KeyFrame(time: t, file: name))
        }
        return frames
    }
}

/// Gathers the words of every final result until recognition ends (long audio can give several).
@available(macOS 15, *)
private final class WordCollector: NSObject, SFSpeechRecognitionTaskDelegate, @unchecked Sendable {
    private let lock = NSLock()
    private var words: [TranscriptWord] = []
    private var continuation: CheckedContinuation<([TranscriptWord], Error?), Never>?
    private var task: SFSpeechRecognitionTask?

    func run(recognizer: SFSpeechRecognizer, request: SFSpeechURLRecognitionRequest) async -> ([TranscriptWord], Error?) {
        await withCheckedContinuation { c in
            lock.lock(); continuation = c; lock.unlock()
            let q = OperationQueue()
            q.maxConcurrentOperationCount = 1
            recognizer.queue = q
            let t = recognizer.recognitionTask(with: request, delegate: self)
            lock.lock(); task = t; lock.unlock()
        }
    }

    func speechRecognitionTask(_ task: SFSpeechRecognitionTask, didFinishRecognition result: SFSpeechRecognitionResult) {
        let new = result.bestTranscription.segments.map {
            TranscriptWord(text: $0.substring, start: $0.timestamp, duration: $0.duration)
        }
        lock.lock(); words += new; lock.unlock()
    }

    func speechRecognitionTask(_ task: SFSpeechRecognitionTask, didFinishSuccessfully successfully: Bool) {
        lock.lock()
        let c = continuation
        continuation = nil
        let out = words
        self.task = nil
        lock.unlock()
        c?.resume(returning: (out, successfully ? nil : task.error))
    }
}
