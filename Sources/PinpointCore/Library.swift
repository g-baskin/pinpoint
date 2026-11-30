import CoreGraphics
import Foundation
import UniformTypeIdentifiers

/// Everything Pinpoint knows about one capture. Stored as meta.json next to the images.
public struct CaptureMeta: Codable, Identifiable, Equatable, Sendable {
    public var id: UUID
    public var created: Date
    public var modified: Date
    public var name: String
    public var tags: [String]
    public var ocrText: String
    public var summary: String?
    public var sourceApp: String?
    public var width: Int
    public var height: Int
    public var annotations: [Annotation]
    public var crop: CGRect?
    public var aiNamed: Bool
    /// File name of a screen recording in the capture folder; nil for screenshots (and older meta.json files).
    public var video: String?

    public init(id: UUID = UUID(), created: Date = Date(), name: String, tags: [String] = [], ocrText: String = "",
                summary: String? = nil, sourceApp: String? = nil, width: Int, height: Int,
                annotations: [Annotation] = [], crop: CGRect? = nil, aiNamed: Bool = false, video: String? = nil) {
        self.id = id; self.created = created; self.modified = created; self.name = name; self.tags = tags
        self.ocrText = ocrText; self.summary = summary; self.sourceApp = sourceApp; self.width = width
        self.height = height; self.annotations = annotations; self.crop = crop; self.aiNamed = aiNamed
        self.video = video
    }

    public var isRecording: Bool { video != nil }
}

public struct LibraryError: LocalizedError, Sendable {
    public let message: String
    public init(_ message: String) { self.message = message }
    public var errorDescription: String? { message }
}

/// Folder-per-capture library: <root>/<uuid>/{original.png, rendered.png, thumb.jpg, meta.json[, recording.mp4]}
public final class LibraryStore: @unchecked Sendable {
    public let root: URL
    private let fm = FileManager.default
    private let lock = NSLock()

    public static var defaultRoot: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Pictures/Pinpoint", isDirectory: true)
    }

    public init(root: URL = LibraryStore.defaultRoot) {
        self.root = root
        try? fm.createDirectory(at: root, withIntermediateDirectories: true)
    }

    public func folder(_ id: UUID) -> URL { root.appendingPathComponent(id.uuidString, isDirectory: true) }
    public func originalURL(_ id: UUID) -> URL { folder(id).appendingPathComponent("original.png") }
    public func renderedURL(_ id: UUID) -> URL { folder(id).appendingPathComponent("rendered.png") }
    public func thumbURL(_ id: UUID) -> URL { folder(id).appendingPathComponent("thumb.jpg") }
    public func metaURL(_ id: UUID) -> URL { folder(id).appendingPathComponent("meta.json") }
    static let recordingFile = "recording.mp4"
    /// A recording's handoff for coding agents: frames/, transcript.json, handoff.json and handoff.md.
    public func handoffFolder(_ id: UUID) -> URL { folder(id).appendingPathComponent("handoff", isDirectory: true) }
    public func handoffMarkdownURL(_ id: UUID) -> URL { handoffFolder(id).appendingPathComponent("handoff.md") }
    public func handoffRecordURL(_ id: UUID) -> URL { handoffFolder(id).appendingPathComponent("handoff.json") }

    static let encoder: JSONEncoder = {
        let e = JSONEncoder(); e.outputFormatting = [.prettyPrinted, .sortedKeys]; e.dateEncodingStrategy = .iso8601; return e
    }()
    static let decoder: JSONDecoder = { let d = JSONDecoder(); d.dateDecodingStrategy = .iso8601; return d }()

    @discardableResult
    public func create(image: CGImage, name: String = "Capture", sourceApp: String? = nil) throws -> CaptureMeta {
        let meta = CaptureMeta(name: name, sourceApp: sourceApp, width: image.width, height: image.height)
        try fm.createDirectory(at: folder(meta.id), withIntermediateDirectories: true)
        try ImageFiles.write(image, to: originalURL(meta.id))
        try writeThumb(image, id: meta.id)
        try writeMeta(meta)
        return meta
    }

    /// Saves metadata and, if given, the flattened (annotated) image.
    public func save(_ meta: CaptureMeta, rendered: CGImage? = nil) throws {
        var m = meta
        m.modified = Date()
        try fm.createDirectory(at: folder(m.id), withIntermediateDirectories: true)
        if let r = rendered {
            try ImageFiles.write(r, to: renderedURL(m.id))
            try writeThumb(r, id: m.id)
        }
        try writeMeta(m)
    }

    public func writeMeta(_ meta: CaptureMeta) throws {
        lock.lock(); defer { lock.unlock() }
        try Self.encoder.encode(meta).write(to: metaURL(meta.id), options: .atomic)
    }

    func writeThumb(_ image: CGImage, id: UUID) throws { try Self.writeThumb(image, to: thumbURL(id)) }

    static func writeThumb(_ image: CGImage, to url: URL) throws {
        let (t, _) = ImageFiles.downscaled(image, maxDimension: 480)
        try ImageFiles.write(t, to: url, type: .jpeg, quality: 0.8)
    }

    /// Adds a screen recording. The capture is built in a hidden staging folder and only renamed into place
    /// once every file is written, so a failure never leaves a half-made capture. The poster frame (or a
    /// placeholder when `poster` is nil) becomes original.png so search, naming and guides keep working.
    @discardableResult
    public func createRecording(movingVideoAt source: URL, poster: CGImage?, width: Int, height: Int,
                                name: String = "Recording", sourceApp: String? = nil) throws -> CaptureMeta {
        let size = (try? fm.attributesOfItem(atPath: source.path)[.size] as? NSNumber)?.intValue
        guard let size else { throw LibraryError("The recording file is missing.") }
        guard size > 0 else { throw LibraryError("The recording file is empty.") }
        guard let image = poster ?? RecordingGeometry.placeholderPoster(width: width, height: height) else {
            throw LibraryError("Couldn't make a preview image for the recording.")
        }
        let meta = CaptureMeta(name: name, sourceApp: sourceApp, width: image.width, height: image.height, video: Self.recordingFile)
        let staging = root.appendingPathComponent(".staging-\(UUID().uuidString)", isDirectory: true)
        let stagedVideo = staging.appendingPathComponent(Self.recordingFile)
        var moved = false
        do {
            try fm.createDirectory(at: staging, withIntermediateDirectories: true)
            try fm.moveItem(at: source, to: stagedVideo)
            moved = true
            try ImageFiles.write(image, to: staging.appendingPathComponent("original.png"))
            try Self.writeThumb(image, to: staging.appendingPathComponent("thumb.jpg"))
            try Self.encoder.encode(meta).write(to: staging.appendingPathComponent("meta.json"), options: .atomic)
            try fm.moveItem(at: staging, to: folder(meta.id))
        } catch {
            // Give the video back so the caller can still report or retry, then drop the partial folder.
            if moved { try? fm.moveItem(at: stagedVideo, to: source) }
            try? fm.removeItem(at: staging)
            throw error
        }
        return meta
    }

    public func meta(_ id: UUID) -> CaptureMeta? {
        guard let d = try? Data(contentsOf: metaURL(id)) else { return nil }
        return try? Self.decoder.decode(CaptureMeta.self, from: d)
    }

    public func loadAll() -> [CaptureMeta] {
        let dirs = (try? fm.contentsOfDirectory(at: root, includingPropertiesForKeys: nil)) ?? []
        return dirs.compactMap { UUID(uuidString: $0.lastPathComponent).flatMap(meta) }
            .sorted { $0.created > $1.created }
    }

    public func original(_ id: UUID) -> CGImage? { ImageFiles.load(originalURL(id)) }

    /// The best file to share: the annotated render if there is one, else the original.
    public func bestURL(_ id: UUID) -> URL {
        fm.fileExists(atPath: renderedURL(id).path) ? renderedURL(id) : originalURL(id)
    }

    public func bestImage(_ id: UUID) -> CGImage? { ImageFiles.load(bestURL(id)) }

    /// The recording's video file, if this capture is a recording and the file is there.
    public func videoURL(_ id: UUID) -> URL? {
        guard let name = meta(id)?.video, !name.isEmpty, !name.contains("/") else { return nil }
        let url = folder(id).appendingPathComponent(name)
        return fm.fileExists(atPath: url.path) ? url : nil
    }

    /// The file to hand to other apps (drag-out, copied path): the video for recordings, else `bestURL`.
    public func shareURL(_ id: UUID) -> URL { videoURL(id) ?? bestURL(id) }

    @discardableResult
    public func delete(_ id: UUID) throws -> URL? {
        var trashed: NSURL?
        try fm.trashItem(at: folder(id), resultingItemURL: &trashed)
        return trashed as URL?
    }

    /// Every word in the query must appear in the name, tags, app, summary or recognised text.
    public static func search(_ metas: [CaptureMeta], query: String) -> [CaptureMeta] {
        let words = query.lowercased().split(separator: " ").map(String.init).filter { !$0.isEmpty }
        guard !words.isEmpty else { return metas }
        return metas.filter { m in
            let hay = ([m.name, m.sourceApp ?? "", m.summary ?? "", m.ocrText] + m.tags.map { "#" + $0 + " " + $0 })
                .joined(separator: " ").lowercased()
            return words.allSatisfy { hay.contains($0) }
        }
    }
}
