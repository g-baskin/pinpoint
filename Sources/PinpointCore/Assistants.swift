import CoreGraphics
import Foundation
import Security

/// One-shot AI helpers built on any LLMClient.
public struct Assistants: Sendable {
    public let client: LLMClient
    public init(client: LLMClient) { self.client = client }

    public func summarize(image: CGImage, ocrText: String) async throws -> String {
        let img = ImageFiles.forModel(image, maxDimension: 1280).data
        return try await client.ask(
            system: "You summarise screenshots. Be concise and factual.",
            prompt: "Summarise what this screenshot shows in 2-4 sentences, then list any key facts, numbers or action items as short bullets.\n\nOCR text:\n\(ocrText.prefix(6000))",
            images: [img], maxTokens: 800)
    }

    public func nameAndTags(image: CGImage, ocrText: String, app: String?) async throws -> (name: String, tags: [String]) {
        let img = ImageFiles.forModel(image, maxDimension: 1024).data
        let text = try await client.ask(
            system: "You label screenshots for a searchable library. Reply with JSON only.",
            prompt: """
            Give this screenshot a short descriptive file name (3-7 words, no extension, no dates) and 3-6 lowercase search tags.
            Never put secrets, emails or personal data in the name or tags.
            App: \(app ?? "unknown")
            OCR text: \(ocrText.prefix(2000))
            Reply exactly as {"name": "...", "tags": ["...", "..."]}
            """,
            images: [img], maxTokens: 200)
        guard let j = extractJSONObject(from: text), let name = j["name"]?.stringValue, !name.isEmpty else {
            throw LLMError("The model didn't return a name")
        }
        let tags = (j["tags"]?.arrayValue ?? []).compactMap { $0.stringValue?.lowercased().trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        return (String(name.prefix(80)), Array(tags.prefix(8)))
    }

    /// Writes a step-by-step guide. The model places {{image N}} where screenshot N belongs.
    public func writeGuide(steps: [GuideStep], title: String?) async throws -> String {
        let imgs = steps.map { ImageFiles.forModel($0.image, maxDimension: 1024).data }
        let listing = steps.enumerated().map { i, s in "Screenshot \(i + 1): \(s.name)\nOCR: \(s.ocrText.prefix(800))" }.joined(separator: "\n\n")
        return try await client.ask(
            system: "You write clear, friendly step-by-step how-to guides from ordered screenshots. Output Markdown only.",
            prompt: """
            Write a how-to guide from these \(steps.count) screenshots, in order\(title.map { ", titled \"\($0)\"" } ?? "").
            Start with a "# " title and one sentence of intro. Then one "## Step N: ..." section per screenshot with 1-3 sentences of
            instructions in the imperative, mentioning exact button and menu names you can see. Put the line {{image N}} on its own
            line in step N where screenshot N belongs. End with a short "## Tips" section only if genuinely useful.

            \(listing)
            """,
            images: imgs, maxTokens: 3000)
    }
}

// MARK: - Guides

public struct GuideStep: Sendable {
    public var image: CGImage
    public var name: String
    public var ocrText: String
    public init(image: CGImage, name: String, ocrText: String) { self.image = image; self.name = name; self.ocrText = ocrText }
}

public enum GuideBuilder {
    /// Offline guide: one section per screenshot.
    public static func fallbackMarkdown(steps: [GuideStep], title: String) -> String {
        var md = "# \(title)\n\n"
        for (i, s) in steps.enumerated() { md += "## Step \(i + 1): \(s.name)\n\n{{image \(i + 1)}}\n\n" }
        return md
    }

    /// Writes guide.md, guide.html and images/ into a new folder under `parent`. Returns the folder.
    public static func write(markdown: String, steps: [GuideStep], title: String, to parent: URL) throws -> URL {
        let fm = FileManager.default
        let stamp = ISO8601DateFormatter().string(from: Date()).prefix(19).replacingOccurrences(of: ":", with: "-")
        let safe = title.components(separatedBy: CharacterSet(charactersIn: "/:\\?%*|\"<>")).joined(separator: "-")
        let folder = parent.appendingPathComponent("\(safe.prefix(60)) \(stamp)", isDirectory: true)
        try fm.createDirectory(at: folder.appendingPathComponent("images"), withIntermediateDirectories: true)
        for (i, s) in steps.enumerated() {
            try ImageFiles.write(s.image, to: folder.appendingPathComponent("images/step-\(i + 1).png"))
        }
        var md = markdown
        var used = Set<Int>()
        for i in 1...max(1, steps.count) where i <= steps.count {
            let token = "{{image \(i)}}"
            if md.contains(token) { used.insert(i) }
            md = md.replacingOccurrences(of: token, with: "![Step \(i)](images/step-\(i).png)")
        }
        // Append any screenshot the model forgot to place.
        for i in 1...max(1, steps.count) where i <= steps.count && !used.contains(i) {
            md += "\n\n![Step \(i)](images/step-\(i).png)\n"
        }
        try md.write(to: folder.appendingPathComponent("guide.md"), atomically: true, encoding: .utf8)
        let html = """
        <!doctype html><html><head><meta charset="utf-8"><title>\(Markdown.escape(title))</title>
        <style>body{font:16px/1.6 -apple-system,system-ui,sans-serif;max-width:860px;margin:40px auto;padding:0 20px;color:#1d1d1f}
        img{max-width:100%;border-radius:10px;box-shadow:0 4px 18px rgba(0,0,0,.15);margin:8px 0 20px}
        h1{font-size:2em}h2{margin-top:1.8em}code{background:#f2f2f5;padding:2px 5px;border-radius:4px}</style></head>
        <body>\(Markdown.toHTML(md))</body></html>
        """
        try html.write(to: folder.appendingPathComponent("guide.html"), atomically: true, encoding: .utf8)
        return folder
    }
}

/// Tiny Markdown -> HTML converter covering what guides use: headings, paragraphs, lists, images, bold, italics, code.
public enum Markdown {
    public static func escape(_ s: String) -> String {
        s.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;").replacingOccurrences(of: ">", with: "&gt;")
            .replacingOccurrences(of: "\"", with: "&quot;")
    }

    static func inline(_ s: String) -> String {
        // Browsers ignore control characters in URLs, which would let "\u{01}javascript:" slip past the scheme check.
        var t = escape(s.replacingOccurrences(of: #"[\x{00}-\x{1F}\x{7F}]"#, with: "", options: .regularExpression))
        // Guide text comes from the model, so links may only be relative, http(s) or mailto (no javascript: etc.).
        let url = #"((?:https?://|mailto:|(?![\w+.-]+:))[^)\s]+)"#
        let rules: [(String, String)] = [
            (#"!\[([^\]]*)\]\("# + url + #"\)"#, "<img alt=\"$1\" src=\"$2\">"),
            (#"\[([^\]]+)\]\("# + url + #"\)"#, "<a href=\"$2\">$1</a>"),
            (#"\*\*([^*]+)\*\*"#, "<strong>$1</strong>"),
            (#"(?<![*\w])\*([^*]+)\*(?![*\w])"#, "<em>$1</em>"),
            (#"`([^`]+)`"#, "<code>$1</code>"),
        ]
        for (p, r) in rules { t = t.replacingOccurrences(of: p, with: r, options: .regularExpression) }
        return t
    }

    public static func toHTML(_ md: String) -> String {
        var out: [String] = []
        var para: [String] = []
        var list: String? = nil
        func flushPara() { if !para.isEmpty { out.append("<p>" + inline(para.joined(separator: " ")) + "</p>"); para = [] } }
        func closeList() { if let l = list { out.append("</\(l)>"); list = nil } }
        for raw in md.components(separatedBy: "\n") {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.isEmpty { flushPara(); closeList(); continue }
            if let m = line.range(of: #"^#{1,6} "#, options: .regularExpression) {
                flushPara(); closeList()
                let level = line[m].filter { $0 == "#" }.count
                out.append("<h\(level)>" + inline(String(line[m.upperBound...])) + "</h\(level)>")
            } else if let m = line.range(of: #"^[-*] "#, options: .regularExpression) {
                flushPara(); if list != "ul" { closeList(); out.append("<ul>"); list = "ul" }
                out.append("<li>" + inline(String(line[m.upperBound...])) + "</li>")
            } else if let m = line.range(of: #"^\d+[.)] "#, options: .regularExpression) {
                flushPara(); if list != "ol" { closeList(); out.append("<ol>"); list = "ol" }
                out.append("<li>" + inline(String(line[m.upperBound...])) + "</li>")
            } else {
                closeList(); para.append(line)
            }
        }
        flushPara(); closeList()
        return out.joined(separator: "\n")
    }
}

// MARK: - Keychain

/// Raw keychain items: one generic password per (service, account).
public enum SecretRead: Equatable { case found(Data), missing, failed }

public protocol SecretItems: Sendable {
    func read(_ account: String, service: String) -> SecretRead
    @discardableResult func write(_ data: Data, for account: String, service: String) -> Bool
    func delete(_ account: String, service: String)
}

public struct SystemKeychainItems: SecretItems {
    public init() {}

    public func read(_ account: String, service: String) -> SecretRead {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
                                kSecAttrAccount as String: account, kSecReturnData as String: true, kSecMatchLimit as String: kSecMatchLimitOne]
        var out: CFTypeRef?
        switch SecItemCopyMatching(q as CFDictionary, &out) {
        case errSecSuccess: return (out as? Data).map { .found($0) } ?? .failed
        case errSecItemNotFound: return .missing
        default: return .failed   // denied, cancelled or locked: not the same as having no keys
        }
    }

    /// Updates in place and adds only when there's nothing yet, so a failed write never removes the old item.
    public func write(_ data: Data, for account: String, service: String) -> Bool {
        let query: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account]
        let status = SecItemUpdate(query as CFDictionary, [kSecValueData as String: data] as CFDictionary)
        guard status == errSecItemNotFound else { return status == errSecSuccess }
        var add = query
        add[kSecValueData as String] = data
        return SecItemAdd(add as CFDictionary, nil) == errSecSuccess
    }

    public func delete(_ account: String, service: String) {
        let base: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account]
        SecItemDelete(base as CFDictionary)
    }
}

/// All saved secrets in one keychain item, read once per launch. Builds without an Apple team ID count as a new app
/// to the keychain after every update, so one item means one access prompt per update instead of one per key.
/// Older versions kept one item per key; those are read once, copied in and then removed.
public final class KeyVault: @unchecked Sendable {
    public static let account = "pinpoint-vault"
    public static let corruptAccount = "pinpoint-vault-corrupt"

    private struct Contents: Codable {
        var keys: [String: String] = [:]
        var migrated: Set<String> = []   // accounts whose old separate item was already checked
    }

    private let items: SecretItems
    private let service: String
    private let lock = NSLock()
    private var cache: Contents?

    public init(items: SecretItems = SystemKeychainItems(), service: String) {
        self.items = items
        self.service = service
    }

    public func get(_ account: String) -> String {
        lock.lock(); defer { lock.unlock() }
        guard var c = load() else { return "" }
        if let v = c.keys[account] { return v }
        guard !c.migrated.contains(account) else { return "" }
        let old: String
        switch items.read(account, service: service) {
        case .found(let d): old = String(decoding: d, as: UTF8.self)
        case .missing: old = ""
        case .failed: return ""   // try again next time rather than forgetting the old key
        }
        if !old.isEmpty { c.keys[account] = old }
        c.migrated.insert(account)
        if save(c), !old.isEmpty { items.delete(account, service: service) }
        return old
    }

    @discardableResult
    public func set(_ value: String, for account: String) -> Bool {
        lock.lock(); defer { lock.unlock() }
        // If the saved keys can't be read, writing now would replace them all.
        guard var c = load() else { return false }
        if value.isEmpty { c.keys[account] = nil } else { c.keys[account] = value }
        let wasChecked = c.migrated.contains(account)
        c.migrated.insert(account)
        let ok = save(c)
        // Remove an old separate item so a cleared key can't come back from it.
        if ok, !wasChecked { items.delete(account, service: service) }
        return ok
    }

    private func load() -> Contents? {
        if let cache { return cache }
        switch items.read(Self.account, service: service) {
        case .found(let d):
            if let c = try? JSONDecoder().decode(Contents.self, from: d) {
                cache = c
            } else {
                // Unreadable vault: keep its bytes aside, then start fresh so keys can be saved again.
                // If the backup can't be written, stop rather than lose the only copy.
                guard items.write(d, for: Self.corruptAccount, service: service) else { return nil }
                cache = Contents()
            }
        case .missing: cache = Contents()
        case .failed: return nil
        }
        return cache
    }

    private func save(_ c: Contents) -> Bool {
        guard let data = try? JSONEncoder().encode(c), items.write(data, for: Self.account, service: service) else { return false }
        cache = c
        return true
    }
}

/// Which accounts hold a saved secret, noted outside the keychain (no secret values) so checking "is AI set up?"
/// at launch doesn't open the keychain, which asks for access after every update of a build without an Apple team ID.
public final class KeyPresence: @unchecked Sendable {
    private let defaults: UserDefaults
    private let key: String
    private let lock = NSLock()

    public init(defaults: UserDefaults = .standard, key: String = "savedSecretAccounts") {
        self.defaults = defaults
        self.key = key
    }

    /// nil when this account was never noted (an older install), so the caller has to look in the keychain once.
    public func has(_ account: String) -> Bool? {
        lock.lock(); defer { lock.unlock() }
        return (defaults.dictionary(forKey: key) as? [String: Bool])?[account]
    }

    public func note(_ account: String, saved: Bool) {
        lock.lock(); defer { lock.unlock() }
        var all = (defaults.dictionary(forKey: key) as? [String: Bool]) ?? [:]
        guard all[account] != saved else { return }
        all[account] = saved
        defaults.set(all, forKey: key)
    }
}

public enum Keychain {
    public static let service = "app.pinpoint.apikeys"
    private static let vault = KeyVault(service: service)
    private static let presence = KeyPresence()

    public static func get(_ account: String) -> String {
        let v = vault.get(account)
        // An empty result can also mean access was denied, so only a found key updates the note here.
        if !v.isEmpty { presence.note(account, saved: true) }
        return v
    }

    @discardableResult
    public static func set(_ value: String, for account: String) -> Bool {
        let ok = vault.set(value, for: account)
        if ok { presence.note(account, saved: !value.isEmpty) }
        return ok
    }

    /// Whether a secret is saved, without touching the keychain once it has been noted.
    public static func has(_ account: String) -> Bool {
        if let known = presence.has(account) { return known }
        let found = !get(account).isEmpty
        presence.note(account, saved: found)
        return found
    }
}
