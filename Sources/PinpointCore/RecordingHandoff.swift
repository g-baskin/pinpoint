import CoreGraphics
import Foundation

/// One line of what was said in a recording, in seconds from the start.
public struct TranscriptSegment: Codable, Equatable, Sendable {
    public var start: Double
    public var end: Double
    public var text: String
    public init(start: Double, end: Double, text: String) { self.start = start; self.end = end; self.text = text }
}

/// A saved still from a recording: its time and its file name inside the handoff's frames folder.
public struct KeyFrame: Codable, Equatable, Sendable {
    public var time: Double
    public var file: String
    public init(time: Double, file: String) { self.time = time; self.file = file }
}

/// One recognised word with its timing, as the speech recognizer reports it.
public struct TranscriptWord: Equatable, Sendable {
    public var text: String
    public var start: Double
    public var duration: Double
    public init(text: String, start: Double, duration: Double) { self.text = text; self.start = start; self.duration = duration }
}

/// A tiny grayscale sample of a frame, used to tell when the screen changed.
public struct FrameSample: Equatable, Sendable {
    public var time: Double
    public var signature: [UInt8]
    public init(time: Double, signature: [UInt8]) { self.time = time; self.signature = signature }
}

/// Everything needed to write (or rewrite) a recording's handoff.md. Stored as handoff.json.
public struct HandoffRecord: Codable, Equatable, Sendable {
    public var name: String
    public var app: String?
    public var duration: Double
    public var segments: [TranscriptSegment]
    public var frames: [KeyFrame]
    /// Why there is no transcript (nil when there is one, or when nothing was said).
    public var transcriptNote: String?
    public init(name: String, app: String?, duration: Double, segments: [TranscriptSegment], frames: [KeyFrame], transcriptNote: String?) {
        self.name = name; self.app = app; self.duration = duration
        self.segments = segments; self.frames = frames; self.transcriptNote = transcriptNote
    }
}

/// Turns a recording's words and frames into a handoff a coding agent can read: a time-ordered markdown
/// timeline of key frames and what was said.
public enum RecordingHandoff {
    public static let maxGap = 1.2
    public static let maxLineLength = 12.0
    public static let changeThreshold = 0.06
    public static let minSpacing = 2.0
    public static let maxFrames = 24
    public static let signatureSize = 16
    /// Long edge of saved frames; a size coding agents accept without resizing.
    public static let frameMaxDimension = 1568

    /// Joins words into lines, starting a new line after a pause longer than `maxGap` or once a line runs `maxLength` seconds.
    public static func segments(words: [TranscriptWord], maxGap: Double = maxGap, maxLength: Double = maxLineLength) -> [TranscriptSegment] {
        var out: [TranscriptSegment] = []
        var current: TranscriptSegment?
        for w in words.sorted(by: { $0.start < $1.start }) {
            let text = w.text.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !text.isEmpty else { continue }
            let end = w.start + max(0, w.duration)
            if var c = current, w.start - c.end <= maxGap, end - c.start <= maxLength {
                c.text += " " + text
                c.end = max(c.end, end)
                current = c
            } else {
                if let c = current { out.append(c) }
                current = TranscriptSegment(start: w.start, end: end, text: text)
            }
        }
        if let c = current { out.append(c) }
        return out
    }

    /// A `size`×`size` grayscale sample of the image.
    public static func signature(_ image: CGImage, size: Int = signatureSize) -> [UInt8] {
        var pixels = [UInt8](repeating: 0, count: size * size)
        let drawn = pixels.withUnsafeMutableBytes { buf -> Bool in
            guard let ctx = CGContext(data: buf.baseAddress, width: size, height: size, bitsPerComponent: 8, bytesPerRow: size,
                                      space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue) else { return false }
            ctx.interpolationQuality = .medium
            ctx.draw(image, in: CGRect(x: 0, y: 0, width: size, height: size))
            return true
        }
        return drawn ? pixels : []
    }

    /// Mean absolute difference of two signatures, 0 (same) to 1 (opposite). Mismatched or empty signatures count as fully different.
    public static func distance(_ a: [UInt8], _ b: [UInt8]) -> Double {
        guard a.count == b.count, !a.isEmpty else { return 1 }
        var sum = 0
        for i in a.indices { sum += abs(Int(a[i]) - Int(b[i])) }
        return Double(sum) / Double(a.count) / 255
    }

    /// Picks the times worth saving: the first and last frame, frames where the screen changed past `threshold`
    /// (measured against the last change, so slow scrolling still counts), and the frame nearest each spoken line's
    /// start. Frames sit at least `minSpacing` apart, at most `maxCount` of them, keeping the largest changes.
    public static func pickKeyFrames(samples: [FrameSample], speechStarts: [Double], threshold: Double = changeThreshold,
                                     minSpacing: Double = minSpacing, maxCount: Int = maxFrames) -> [Double] {
        let s = samples.sorted { $0.time < $1.time }
        guard let first = s.first, let last = s.last, maxCount > 0 else { return [] }
        var score: [Double: Double] = [first.time: .infinity, last.time: .infinity]
        func offer(_ t: Double, _ v: Double) { score[t] = max(score[t] ?? 0, v) }
        var reference = first.signature
        for sample in s.dropFirst() {
            let d = distance(sample.signature, reference)
            if d > threshold { offer(sample.time, d); reference = sample.signature }
        }
        // Speech anchors rank just under real changes, so each spoken line tends to keep its screen.
        for start in speechStarts {
            guard let near = s.min(by: { abs($0.time - start) < abs($1.time - start) }) else { continue }
            offer(near.time, threshold)
        }
        let ranked = score.sorted { $0.value != $1.value ? $0.value > $1.value : $0.key < $1.key }
        var kept: [Double] = []
        for (t, _) in ranked where kept.count < maxCount {
            if kept.allSatisfy({ abs($0 - t) >= minSpacing }) { kept.append(t) }
        }
        return kept.sorted()
    }

    /// `m:ss`, or `h:mm:ss` from an hour on.
    public static func timestamp(_ seconds: Double) -> String {
        let total = max(0, Int(seconds.isFinite ? seconds.rounded(.down) : 0))
        let h = total / 3600, m = (total % 3600) / 60, s = total % 60
        return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%d:%02d", m, s)
    }

    /// File name for a saved frame: `NNNN-m-ss.jpg`.
    public static func frameFileName(index: Int, time: Double) -> String {
        String(format: "%04d-", index + 1) + timestamp(time).replacingOccurrences(of: ":", with: "-") + ".jpg"
    }

    /// The handoff as markdown. `frameDirectory` and `videoPath` may be absolute (copy to clipboard) or relative (exported folder).
    public static func markdown(_ record: HandoffRecord, frameDirectory: String, videoPath: String) -> String {
        var lines = ["# Screen recording: \(record.name)", ""]
        if let app = record.app, !app.isEmpty { lines.append("- App: \(app)") }
        lines.append("- Length: \(timestamp(record.duration))")
        lines.append("- Video: `\(videoPath)`")
        lines.append("- \(record.frames.count) key frames, \(record.segments.count) spoken lines")
        lines += ["", "Read the timeline in order. Each image is what was on screen at that time; each quote is what the person said.", ""]
        if let note = record.transcriptNote { lines += ["> No transcript: \(note)", ""] }
        lines += ["## Timeline", ""]
        enum Entry { case frame(KeyFrame), speech(TranscriptSegment) }
        let entries = record.frames.map { (time: $0.time, order: 0, entry: Entry.frame($0)) }
            + record.segments.map { (time: $0.start, order: 1, entry: Entry.speech($0)) }
        for e in entries.sorted(by: { $0.time != $1.time ? $0.time < $1.time : $0.order < $1.order }) {
            switch e.entry {
            case .frame(let f):
                let stamp = timestamp(f.time)
                lines += ["**\(stamp)** ![Screen at \(stamp)](\(linkTarget(join(frameDirectory, f.file))))", ""]
            case .speech(let seg):
                let text = seg.text.replacingOccurrences(of: "\n", with: " ")
                lines += ["**\(timestamp(seg.start))–\(timestamp(seg.end))** \"\(text)\"", ""]
            }
        }
        if record.segments.isEmpty, record.transcriptNote == nil { lines += ["_Nothing was said in this recording._", ""] }
        return lines.joined(separator: "\n")
    }

    static func join(_ dir: String, _ file: String) -> String {
        dir.isEmpty ? file : (dir.hasSuffix("/") ? dir + file : dir + "/" + file)
    }

    /// Markdown link targets can't hold spaces unless wrapped in angle brackets.
    static func linkTarget(_ path: String) -> String {
        path.contains(" ") || path.contains("(") || path.contains(")") ? "<\(path)>" : path
    }
}
