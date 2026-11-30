import AppKit
import CoreGraphics
import XCTest
@testable import PinpointCore

final class SensitiveTests: XCTestCase {
    func testFindsCommonSecretsAndPII() {
        // Split so GitHub push protection does not flag this fake key.
        let fakeAWSKey = "AKIA" + "ABCDEFGHIJKLMNOP"
        let text = "Contact jane.doe@example.com or +1 (555) 123-4567. Key \(fakeAWSKey), token sk-proj-abcdefghijklmnop1234 card 4242 4242 4242 4242 ip 192.168.1.20"
        let kinds = Set(SensitiveDetector.findMatches(in: text).map(\.kind))
        XCTAssertEqual(kinds, [.email, .phone, .apiKey, .creditCard, .ipAddress])
    }

    func testRejectsNonLuhnNumbers() {
        XCTAssertTrue(SensitiveDetector.findMatches(in: "order 1234 5678 9012 3456").allSatisfy { $0.kind != .creditCard })
    }

    func testPlainTextHasNoMatches() {
        XCTAssertTrue(SensitiveDetector.findMatches(in: "Click Save to keep your changes").isEmpty)
    }
}

final class JSONTests: XCTestCase {
    func testRoundTripAndAccessors() throws {
        let v: JSONValue = ["a": 1, "b": ["x", true], "c": nil]
        let back = try JSONValue.parse(v.data())
        XCTAssertEqual(back, v)
        XCTAssertEqual(back["a"]?.doubleValue, 1)
        XCTAssertEqual(back["b"]?[0]?.stringValue, "x")
    }

    func testExtractJSONFromProse() {
        let j = extractJSONObject(from: "Sure! ```json\n{\"name\": \"Login {page}\", \"tags\": [\"auth\"]}\n``` done")
        XCTAssertEqual(j?["name"]?.stringValue, "Login {page}")
    }
}

func makeImage(width: Int = 800, height: Int = 600, text: [(String, CGPoint)] = []) -> CGImage {
    let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                        space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.setFillColor(.white); ctx.fill(CGRect(x: 0, y: 0, width: width, height: height))
    ctx.translateBy(x: 0, y: CGFloat(height)); ctx.scaleBy(x: 1, y: -1)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: true)
    for (s, p) in text {
        (s as NSString).draw(at: p, withAttributes: [.font: NSFont.systemFont(ofSize: 28), .foregroundColor: NSColor.black])
    }
    NSGraphicsContext.restoreGraphicsState()
    return ctx.makeImage()!
}

final class RenderTests: XCTestCase {
    func testFlattenDrawsRedactionAndCrops() throws {
        let base = makeImage()
        let red = Annotation(kind: .redact, start: CGPoint(x: 10, y: 10), end: CGPoint(x: 110, y: 60), color: .black)
        let out = try XCTUnwrap(Renderer.flatten(base: base, annotations: [red], crop: nil))
        XCTAssertEqual(out.width, 800)
        // Pixel inside the redaction (top-left origin) should be black.
        let rep = NSBitmapImageRep(cgImage: out)
        let c = try XCTUnwrap(rep.colorAt(x: 50, y: 30))
        XCTAssertLessThan(c.brightnessComponent, 0.1)
        let white = try XCTUnwrap(rep.colorAt(x: 400, y: 400))
        XCTAssertGreaterThan(white.brightnessComponent, 0.9)

        let cropped = try XCTUnwrap(Renderer.flatten(base: base, annotations: [], crop: CGRect(x: 0, y: 0, width: 200, height: 100)))
        XCTAssertEqual(cropped.width, 200); XCTAssertEqual(cropped.height, 100)
    }

    func testAllKindsRenderWithoutCrashing() throws {
        let base = makeImage()
        let items = AnnotationKind.allCases.map { Annotation(kind: $0, start: CGPoint(x: 100, y: 100), end: CGPoint(x: 300, y: 200), text: "Hi") }
        XCTAssertNotNil(Renderer.flatten(base: base, annotations: items, crop: nil))
    }

    func testHitTesting() {
        let a = Annotation(kind: .arrow, start: .zero, end: CGPoint(x: 100, y: 100), lineWidth: 4)
        XCTAssertTrue(a.hitTest(CGPoint(x: 50, y: 52), tolerance: 4))
        XCTAssertFalse(a.hitTest(CGPoint(x: 90, y: 10), tolerance: 4))
    }
}

final class AnalyzerTests: XCTestCase {
    func testOCRFindsTextAndEmailBox() throws {
        let img = makeImage(width: 1000, height: 400, text: [("Save Changes", CGPoint(x: 60, y: 60)), ("Email: test.user@example.com", CGPoint(x: 60, y: 220))])
        let a = try Analyzer.analyze(img, faces: false)
        XCTAssertTrue(a.fullText.contains("Save"), a.fullText)
        let save = try XCTUnwrap(Analyzer.find("save", in: a.lines).first)
        XCTAssertLessThan(save.rect.minY, 150, "top-left origin conversion")
        let email = try XCTUnwrap(a.sensitive.first { $0.kind == .email })
        XCTAssertGreaterThan(email.rect.minY, 180)
        XCTAssertGreaterThan(email.rect.minX, 100, "box should cover the address, not the 'Email:' label")
    }

    func testTallImageIsReadInStripsWithoutDuplicates() throws {
        // 600 wide → 1200 px strips overlapping 1000–1200; the middle line sits in that overlap.
        let img = makeImage(width: 600, height: 5000, text: [("First line here", CGPoint(x: 40, y: 80)),
                                                            ("Overlap line", CGPoint(x: 40, y: 1090)),
                                                            ("Mail bottom@example.com", CGPoint(x: 40, y: 4850))])
        let a = try Analyzer.analyze(img, faces: false)
        XCTAssertEqual(Analyzer.find("overlap line", in: a.lines).count, 1, a.fullText)
        XCTAssertLessThan(try XCTUnwrap(Analyzer.find("first line", in: a.lines).first).rect.minY, 200)
        let email = try XCTUnwrap(a.sensitive.first { $0.kind == .email }, a.fullText)
        XCTAssertGreaterThan(email.rect.minY, 4800)
        XCTAssertEqual(a.sensitive.filter { $0.kind == .email }.count, 1)
    }
}

final class LibraryTests: XCTestCase {
    func testCreateSaveLoadSearch() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("pinpoint-test-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }
        let store = LibraryStore(root: dir)
        var m = try store.create(image: makeImage(), name: "First", sourceApp: "Safari")
        m.tags = ["billing"]; m.ocrText = "Invoice total 42"
        m.annotations = [Annotation(kind: .step, start: CGPoint(x: 20, y: 20), end: CGPoint(x: 20, y: 20), text: "1")]
        try store.save(m, rendered: makeImage())
        _ = try store.create(image: makeImage(), name: "Second")
        let all = store.loadAll()
        XCTAssertEqual(all.count, 2)
        XCTAssertEqual(store.meta(m.id)?.annotations.count, 1)
        XCTAssertEqual(LibraryStore.search(all, query: "invoice safari").map(\.name), ["First"])
        XCTAssertEqual(LibraryStore.search(all, query: "#billing").count, 1)
        XCTAssertNotNil(store.bestImage(m.id))
        XCTAssertEqual(store.bestURL(m.id), store.renderedURL(m.id))
        let plain = try XCTUnwrap(all.first { $0.name == "Second" })
        XCTAssertEqual(store.bestURL(plain.id), store.originalURL(plain.id), "no markup saved yet: share the original")
        XCTAssertTrue(FileManager.default.fileExists(atPath: store.thumbURL(m.id).path))
    }
}

final class AgentToolboxTests: XCTestCase {
    let analysis = Analysis(
        lines: [OCRLine(text: "Save", rect: CGRect(x: 600, y: 500, width: 60, height: 24)),
                OCRLine(text: "Cancel", rect: CGRect(x: 500, y: 500, width: 70, height: 24))],
        sensitive: [SensitiveRegion(kind: .email, text: "a@b.co", rect: CGRect(x: 10, y: 10, width: 100, height: 20)),
                    SensitiveRegion(kind: .face, text: nil, rect: CGRect(x: 300, y: 100, width: 80, height: 80))])

    func box(scale: CGFloat = 1) -> AgentToolbox {
        AgentToolbox(state: AgentState(annotations: [], crop: nil, name: "x", tags: [], imageSize: CGSize(width: 1000, height: 800)),
                     analysis: analysis, scale: scale)
    }

    func testMarkTextArrowPointsAtButton() {
        var b = box()
        let (out, err) = b.execute("mark_text", ["query": "save", "style": "arrow", "label": "Click here"])
        XCTAssertFalse(err, out)
        let arrow = b.state.annotations.first { $0.kind == .arrow }!
        let target = CGRect(x: 600, y: 500, width: 60, height: 24).insetBy(dx: -20, dy: -20)
        XCTAssertTrue(target.contains(arrow.end), "arrow head \(arrow.end) should be at the Save button")
        XCTAssertTrue(b.state.annotations.contains { $0.kind == .text && $0.text == "Click here" })
    }

    func testScaleConvertsModelCoordinates() {
        var b = box(scale: 0.5)
        b.execute("add_annotation", ["kind": "rectangle", "x1": 50, "y1": 50, "x2": 100, "y2": 100])
        XCTAssertEqual(b.state.annotations[0].rect, CGRect(x: 100, y: 100, width: 100, height: 100))
        b.execute("crop", ["x": 0, "y": 0, "width": 250, "height": 200])
        XCTAssertEqual(b.state.crop, CGRect(x: 0, y: 0, width: 500, height: 400))
    }

    func testRedactSensitiveByKind() {
        var b = box()
        b.execute("redact_sensitive", ["style": "redact", "kinds": ["face"]])
        XCTAssertEqual(b.state.annotations.count, 1)
        XCTAssertEqual(b.state.annotations[0].kind, .redact)
        b.execute("redact_sensitive", ["style": "blur"])
        XCTAssertEqual(b.state.annotations.count, 3)
    }

    func testStepsNumberThemselvesAndRemove() {
        var b = box()
        b.execute("add_annotation", ["kind": "step", "x1": 10, "y1": 10])
        b.execute("mark_text", ["query": "cancel", "style": "step"])
        XCTAssertEqual(b.state.annotations.compactMap(\.text), ["1", "2"])
        b.execute("remove_annotations", ["all": true])
        XCTAssertTrue(b.state.annotations.isEmpty)
    }

    func testMissingTextReportsError() {
        var b = box()
        let (out, err) = b.execute("mark_text", ["query": "Publish", "style": "rectangle"])
        XCTAssertTrue(err); XCTAssertTrue(out.contains("No on-screen text"))
    }
}

/// Scripted model: proves the agent loop wires tool calls -> toolbox -> results -> final reply.
struct ScriptedClient: LLMClient {
    final class Box: @unchecked Sendable { var calls = 0; var lastMessages: [ChatMessage] = [] }
    let box = Box()
    func send(system: String, messages: [ChatMessage], tools: [ToolSpec], maxTokens: Int) async throws -> ChatResponse {
        box.calls += 1
        box.lastMessages = messages
        if box.calls == 1 {
            return ChatResponse(parts: [.toolUse(id: "t1", name: "mark_text", input: ["query": "Save", "style": "rectangle"]),
                                        .toolUse(id: "t2", name: "set_name_and_tags", input: ["name": "Save dialog", "tags": ["dialog"]])], stopReason: "tool_use")
        }
        return ChatResponse(parts: [.text("Outlined the Save button.")], stopReason: "end_turn")
    }
}

final class AgentLoopTests: XCTestCase {
    func testLoopAppliesToolsAndReturnsReply() async throws {
        let img = makeImage(width: 1000, height: 800)
        let client = ScriptedClient()
        let analysis = Analysis(lines: [OCRLine(text: "Save", rect: CGRect(x: 600, y: 500, width: 60, height: 24))], sensitive: [])
        let state = AgentState(annotations: [], crop: nil, name: "Capture", tags: [], imageSize: CGSize(width: 1000, height: 800))
        let r = try await EditAgent(client: client).run(instruction: "outline save", image: img, analysis: analysis, state: state)
        XCTAssertEqual(r.reply, "Outlined the Save button.")
        XCTAssertEqual(r.state.annotations.map(\.kind), [.rectangle])
        XCTAssertEqual(r.state.name, "Save dialog")
        XCTAssertEqual(client.box.calls, 2)
        // Second request must carry both tool results.
        let results = client.box.lastMessages.last!.parts.filter { if case .toolResult = $0 { return true }; return false }
        XCTAssertEqual(results.count, 2)
    }
}

final class ProviderWireTests: XCTestCase {
    let msgs: [ChatMessage] = [
        .user("hi", images: [Data([1, 2, 3])]),
        ChatMessage(role: .assistant, parts: [.text("ok"), .toolUse(id: "c1", name: "crop", input: ["x": 1])]),
        ChatMessage(role: .user, parts: [.toolResult(id: "c1", content: "done", isError: false)]),
    ]
    let tools = [ToolSpec(name: "crop", description: "d", parameters: ["type": "object"])]

    func testAnthropicRequestShape() throws {
        let c = AnthropicClient(apiKey: "k", model: "m", baseURL: URL(string: "https://api.anthropic.com")!)
        let req = c.makeRequest(system: "sys", messages: msgs, tools: tools, maxTokens: 100)
        XCTAssertEqual(req.url?.absoluteString, "https://api.anthropic.com/v1/messages")
        XCTAssertEqual(req.value(forHTTPHeaderField: "x-api-key"), "k")
        let j = try JSONValue.parse(req.httpBody!)
        XCTAssertEqual(j["system"]?.stringValue, "sys")
        XCTAssertEqual(j["messages"]?[0]?["content"]?[0]?["type"]?.stringValue, "image")
        XCTAssertEqual(j["messages"]?[2]?["content"]?[0]?["tool_use_id"]?.stringValue, "c1")
        XCTAssertEqual(j["tools"]?[0]?["input_schema"]?["type"]?.stringValue, "object")
    }

    func testAnthropicParse() throws {
        let data = Data(#"{"content":[{"type":"text","text":"hey"},{"type":"tool_use","id":"x","name":"crop","input":{"x":2}}],"stop_reason":"tool_use"}"#.utf8)
        let r = try AnthropicClient.parse(data)
        XCTAssertEqual(r.text, "hey")
        XCTAssertEqual(r.toolCalls, [ToolCall(id: "x", name: "crop", input: ["x": 2])])
    }

    func testOpenAIRequestShape() throws {
        let c = OpenAICompatibleClient(apiKey: "k", model: "m", baseURL: URL(string: "https://api.openai.com/v1")!)
        let req = c.makeRequest(system: "sys", messages: msgs, tools: tools, maxTokens: 100)
        XCTAssertEqual(req.url?.absoluteString, "https://api.openai.com/v1/chat/completions")
        XCTAssertEqual(req.value(forHTTPHeaderField: "authorization"), "Bearer k")
        let j = try JSONValue.parse(req.httpBody!)
        let m = j["messages"]!.arrayValue!
        XCTAssertEqual(m.map { $0["role"]?.stringValue }, ["system", "user", "assistant", "tool"])
        XCTAssertTrue(m[1]["content"]?[0]?["image_url"]?["url"]?.stringValue?.hasPrefix("data:image/png;base64,") ?? false)
        XCTAssertEqual(m[2]["tool_calls"]?[0]?["function"]?["arguments"]?.stringValue, #"{"x":1}"#)
        XCTAssertEqual(m[3]["tool_call_id"]?.stringValue, "c1")
        XCTAssertEqual(j["tools"]?[0]?["function"]?["name"]?.stringValue, "crop")
    }

    func testOpenAIParse() throws {
        let data = Data(#"{"choices":[{"message":{"content":null,"tool_calls":[{"id":"q","type":"function","function":{"name":"crop","arguments":"{\"x\":3}"}}]},"finish_reason":"tool_calls"}]}"#.utf8)
        let r = try OpenAICompatibleClient.parse(data)
        XCTAssertEqual(r.toolCalls, [ToolCall(id: "q", name: "crop", input: ["x": 3])])
    }
}

final class GuideTests: XCTestCase {
    func testWritesGuideWithAllImages() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("pinpoint-guide-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }
        let steps = [GuideStep(image: makeImage(), name: "Open", ocrText: ""), GuideStep(image: makeImage(), name: "Save", ocrText: "")]
        let folder = try GuideBuilder.write(markdown: "# T\n\n## Step 1: **Open**\n\n{{image 1}}\n", steps: steps, title: "T", to: dir)
        let md = try String(contentsOf: folder.appendingPathComponent("guide.md"), encoding: .utf8)
        XCTAssertTrue(md.contains("images/step-1.png") && md.contains("images/step-2.png"), "forgotten image 2 appended")
        let html = try String(contentsOf: folder.appendingPathComponent("guide.html"), encoding: .utf8)
        XCTAssertTrue(html.contains("<h2>Step 1: <strong>Open</strong></h2>"))
        XCTAssertTrue(html.contains(#"<img alt="Step 2" src="images/step-2.png">"#))
    }
}

final class AccountIDTests: XCTestCase {
    func kinds(_ s: String, custom: [String] = []) -> [SensitiveKind] { SensitiveDetector.findMatches(in: s, customTerms: custom).map(\.kind) }

    func testMetaAdAccountFromUsersScreenshot() {
        let line = "act_637806241957561. It last synced successfully at 18:00 today. TapSonar uses this"
        let m = SensitiveDetector.findMatches(in: line)
        XCTAssertEqual(m.map(\.kind), [.accountID])
        XCTAssertEqual(m.first?.value, "act_637806241957561")
    }

    func testOtherPlatformIDs() {
        XCTAssertEqual(kinds("Pixel ID 1234567890123456 is live"), [.accountID])
        XCTAssertEqual(kinds("token EAAGm0PX4ZCpsBAKZB2zxyzLongTokenValue123"), [.apiKey])
        XCTAssertEqual(kinds("Stripe acct_1NAbcDEfGhIjKlMn"), [.accountID])
        XCTAssertEqual(kinds("GA: G-ABC123XYZ9 and GTM-5XK2P7"), [.accountID, .accountID])
        XCTAssertTrue(kinds("Customer ID: 123-456-7890").contains(.accountID))
    }

    func testShortNumbersAndCardsStillCorrect() {
        XCTAssertTrue(kinds("Order 12345 shipped at 18:00").isEmpty)
        XCTAssertEqual(kinds("card 4242424242424242"), [.creditCard], "a real (Luhn-valid) card number stays a card")
    }

    func testCustomTerms() {
        let m = SensitiveDetector.findMatches(in: "Meta Ads connection \"Storewren\" for StoreWren BlackFriday", customTerms: ["storewren"])
        XCTAssertEqual(m.filter { $0.kind == .custom }.count, 2)
    }
}

final class RecordingTests: XCTestCase {
    private func tempStore() -> (LibraryStore, URL) {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("pinpoint-rec-\(UUID().uuidString)")
        addTeardownBlock { try? FileManager.default.removeItem(at: dir) }
        return (LibraryStore(root: dir), dir)
    }

    private func fakeVideo(bytes: Int = 64) throws -> URL {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("pinpoint-rec-src-\(UUID().uuidString).mp4")
        try Data(repeating: 7, count: bytes).write(to: url)
        addTeardownBlock { try? FileManager.default.removeItem(at: url) }
        return url
    }

    private func entries(_ dir: URL) -> [String] {
        ((try? FileManager.default.contentsOfDirectory(atPath: dir.path)) ?? []).sorted()
    }

    func testSourceRectConvertsPixelsToPoints() {
        XCTAssertEqual(RecordingGeometry.sourceRect(pixelRect: CGRect(x: 200, y: 100, width: 800, height: 600), scale: 2),
                       CGRect(x: 100, y: 50, width: 400, height: 300))
        XCTAssertEqual(RecordingGeometry.sourceRect(pixelRect: CGRect(x: 10, y: 20, width: 30, height: 40), scale: 1),
                       CGRect(x: 10, y: 20, width: 30, height: 40))
    }

    func testOutlineRectsConvertToAppKitPoints() {
        // A second screen to the right of a 1440x900 main screen, 2x scale.
        let frame = CGRect(x: 1440, y: 0, width: 1920, height: 1080)
        XCTAssertEqual(RecordingGeometry.screenRect(pixelRect: CGRect(x: 200, y: 100, width: 800, height: 600), scale: 2, screenFrame: frame),
                       CGRect(x: 1540, y: 730, width: 400, height: 300))
        XCTAssertEqual(RecordingGeometry.appKitRect(cgRect: CGRect(x: 10, y: 20, width: 300, height: 200), mainScreenHeight: 900),
                       CGRect(x: 10, y: 680, width: 300, height: 200))
    }

    func testEvenPixelSize() {
        XCTAssertTrue(RecordingGeometry.evenPixelSize(width: 801, height: 600.7) == (800, 600))
        XCTAssertTrue(RecordingGeometry.evenPixelSize(width: 1, height: .nan) == (2, 2))
        XCTAssertTrue(RecordingGeometry.evenPixelSize(width: 3024, height: 1964) == (3024, 1964))
    }

    func testFileNameAndDelayOptions() {
        let d = Date(timeIntervalSince1970: 0)
        XCTAssertEqual(RecordingGeometry.fileName(date: d, timeZone: TimeZone(identifier: "UTC")!), "Recording 1970-01-01 at 00.00.00.mp4")
        XCTAssertEqual(CaptureDelay.options, [0, 3, 5, 10])
        XCTAssertEqual(CaptureDelay.normalized(7), 0)
        XCTAssertEqual(CaptureDelay.normalized(5), 5)
    }

    func testOldMetaWithoutVideoStillDecodes() throws {
        let m = CaptureMeta(name: "Old", width: 10, height: 10)
        var obj = try JSONSerialization.jsonObject(with: LibraryStore.encoder.encode(m)) as! [String: Any]
        obj.removeValue(forKey: "video")
        let back = try LibraryStore.decoder.decode(CaptureMeta.self, from: JSONSerialization.data(withJSONObject: obj))
        XCTAssertNil(back.video)
        XCTAssertFalse(back.isRecording)
    }

    func testCreateRecordingMovesVideoAndWritesPoster() throws {
        let (store, dir) = tempStore()
        let src = try fakeVideo()
        let meta = try store.createRecording(movingVideoAt: src, poster: makeImage(width: 320, height: 200), width: 640, height: 400,
                                             name: "Demo", sourceApp: "Finder")
        XCTAssertFalse(FileManager.default.fileExists(atPath: src.path))
        XCTAssertEqual(meta.video, "recording.mp4")
        XCTAssertEqual(meta.width, 320)
        XCTAssertNotNil(store.original(meta.id))
        XCTAssertNotNil(ImageFiles.load(store.thumbURL(meta.id)))
        XCTAssertEqual(store.meta(meta.id)?.video, "recording.mp4")
        XCTAssertEqual(store.videoURL(meta.id)?.lastPathComponent, "recording.mp4")
        XCTAssertEqual(store.loadAll().map(\.id), [meta.id])
        XCTAssertEqual(entries(dir), [meta.id.uuidString])
    }

    func testCreateRecordingWithoutPosterWritesPlaceholder() throws {
        let (store, _) = tempStore()
        let meta = try store.createRecording(movingVideoAt: try fakeVideo(), poster: nil, width: 640, height: 400)
        let original = try XCTUnwrap(store.original(meta.id))
        XCTAssertEqual(original.width, 640)
        XCTAssertEqual(original.height, 400)
        XCTAssertNotNil(ImageFiles.load(store.thumbURL(meta.id)))
    }

    func testCreateRecordingRejectsMissingOrEmptySource() throws {
        let (store, dir) = tempStore()
        let missing = FileManager.default.temporaryDirectory.appendingPathComponent("pinpoint-none-\(UUID().uuidString).mp4")
        XCTAssertThrowsError(try store.createRecording(movingVideoAt: missing, poster: nil, width: 10, height: 10))
        XCTAssertThrowsError(try store.createRecording(movingVideoAt: try fakeVideo(bytes: 0), poster: nil, width: 10, height: 10))
        XCTAssertEqual(entries(dir), [])
        XCTAssertTrue(store.loadAll().isEmpty)
    }

    func testShareURLPicksVideoForRecordings() throws {
        let (store, _) = tempStore()
        let shot = try store.create(image: makeImage(width: 50, height: 50))
        let rec = try store.createRecording(movingVideoAt: try fakeVideo(), poster: nil, width: 20, height: 20)
        XCTAssertEqual(store.shareURL(shot.id), store.originalURL(shot.id))
        XCTAssertNil(store.videoURL(shot.id))
        XCTAssertEqual(store.shareURL(rec.id).lastPathComponent, "recording.mp4")
    }
}

final class KeyVaultTests: XCTestCase {
    private final class FakeItems: SecretItems, @unchecked Sendable {
        var store: [String: Data] = [:]
        var reads: [String] = []
        var denied = false
        func read(_ account: String, service: String) -> SecretRead {
            reads.append(account)
            if denied { return .failed }
            return store[service + "/" + account].map { .found($0) } ?? .missing
        }
        var failWrites = false
        func write(_ data: Data, for account: String, service: String) -> Bool {
            if failWrites { return false }
            store[service + "/" + account] = data
            return true
        }
        func delete(_ account: String, service: String) { store[service + "/" + account] = nil }
    }

    func testAllKeysLiveInOneItemReadOncePerLaunch() {
        let items = FakeItems()
        let v = KeyVault(items: items, service: "s")
        XCTAssertTrue(v.set("one", for: "openai"))
        XCTAssertTrue(v.set("two", for: "anthropic"))
        XCTAssertEqual(Array(items.store.keys), ["s/" + KeyVault.account])

        items.reads = []
        let next = KeyVault(items: items, service: "s")
        XCTAssertEqual(next.get("openai"), "one")
        XCTAssertEqual(next.get("anthropic"), "two")
        XCTAssertEqual(next.get("gemini"), "")
        XCTAssertEqual(next.get("gemini"), "")
        XCTAssertEqual(items.reads.filter { $0 == KeyVault.account }.count, 1)
    }

    func testOldSeparateItemsAreMovedInOnce() {
        let items = FakeItems()
        items.store["s/openai"] = Data("legacy".utf8)
        let v = KeyVault(items: items, service: "s")
        XCTAssertEqual(v.get("openai"), "legacy")
        XCTAssertNil(items.store["s/openai"])
        XCTAssertEqual(KeyVault(items: items, service: "s").get("openai"), "legacy")
    }

    func testClearingAKeyRemovesItsOldItemSoItCannotReturn() {
        let items = FakeItems()
        items.store["s/openai"] = Data("legacy".utf8)
        let v = KeyVault(items: items, service: "s")
        XCTAssertTrue(v.set("", for: "openai"))
        XCTAssertNil(items.store["s/openai"])
        XCTAssertEqual(KeyVault(items: items, service: "s").get("openai"), "")
    }

    func testDeniedAccessNeverOverwritesSavedKeys() {
        let items = FakeItems()
        XCTAssertTrue(KeyVault(items: items, service: "s").set("one", for: "openai"))
        items.denied = true
        let v = KeyVault(items: items, service: "s")
        XCTAssertEqual(v.get("openai"), "")
        XCTAssertFalse(v.set("two", for: "anthropic"))
        items.denied = false
        XCTAssertEqual(v.get("openai"), "one")
        XCTAssertEqual(v.get("anthropic"), "")
    }

    func testFailedWriteKeepsEarlierVaultAndCache() {
        let items = FakeItems()
        let v = KeyVault(items: items, service: "s")
        XCTAssertTrue(v.set("one", for: "openai"))
        items.failWrites = true
        XCTAssertFalse(v.set("two", for: "anthropic"))
        XCTAssertFalse(v.set("", for: "openai"))
        XCTAssertEqual(v.get("openai"), "one")
        XCTAssertEqual(v.get("anthropic"), "")
        items.failWrites = false
        let next = KeyVault(items: items, service: "s")
        XCTAssertEqual(next.get("openai"), "one")
        XCTAssertEqual(next.get("anthropic"), "")
    }

    func testCorruptVaultIsBackedUpAndSavingWorksAgain() {
        let items = FakeItems()
        let junk = Data("not json".utf8)
        items.store["s/" + KeyVault.account] = junk
        let v = KeyVault(items: items, service: "s")
        XCTAssertEqual(v.get("openai"), "")
        XCTAssertEqual(items.store["s/" + KeyVault.corruptAccount], junk)
        XCTAssertTrue(v.set("one", for: "openai"))
        XCTAssertEqual(KeyVault(items: items, service: "s").get("openai"), "one")
        XCTAssertEqual(items.store["s/" + KeyVault.corruptAccount], junk)
    }

    func testCorruptVaultIsLeftAloneWhenBackupFails() {
        let items = FakeItems()
        let junk = Data("not json".utf8)
        items.store["s/" + KeyVault.account] = junk
        items.failWrites = true
        let v = KeyVault(items: items, service: "s")
        XCTAssertEqual(v.get("openai"), "")
        XCTAssertFalse(v.set("one", for: "openai"))
        XCTAssertEqual(items.store["s/" + KeyVault.account], junk)
    }
}
