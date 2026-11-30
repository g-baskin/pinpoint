using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Pinpoint.Core;

namespace Pinpoint.Core.Tests;

public class AgentToolboxTests
{
    private readonly Analysis _analysis = new(
        [new OcrLine("Save", new RectD(600, 500, 60, 24)), new OcrLine("Cancel", new RectD(500, 500, 70, 24))],
        [new SensitiveRegion(SensitiveKind.Email, "a@b.co", new RectD(10, 10, 100, 20)),
         new SensitiveRegion(SensitiveKind.Face, null, new RectD(300, 100, 80, 80))]);

    private AgentToolbox Box(double scale = 1) =>
        new(new AgentState([], null, "x", [], new SizeD(1000, 800)), _analysis, scale);

    [Fact]
    public void MarkTextArrowPointsAtButton()
    {
        var b = Box();
        var (o, err) = b.Execute("mark_text", JsonValue.Obj(("query", "save"), ("style", "arrow"), ("label", "Click here")));
        Assert.False(err, o);
        var arrow = b.State.Annotations.First(a => a.Kind == AnnotationKind.Arrow);
        Assert.True(new RectD(600, 500, 60, 24).Inset(-20, -20).Contains(arrow.End), $"arrow head {arrow.End}");
        Assert.Contains(b.State.Annotations, a => a.Kind == AnnotationKind.Text && a.Text == "Click here");
    }

    [Fact]
    public void ScaleConvertsModelCoordinates()
    {
        var b = Box(0.5);
        b.Execute("add_annotation", JsonValue.Obj(("kind", "rectangle"), ("x1", 50), ("y1", 50), ("x2", 100), ("y2", 100)));
        Assert.Equal(new RectD(100, 100, 100, 100), b.State.Annotations[0].Rect);
        b.Execute("crop", JsonValue.Obj(("x", 0), ("y", 0), ("width", 250), ("height", 200)));
        Assert.Equal(new RectD(0, 0, 500, 400), b.State.Crop);
    }

    [Fact]
    public void RedactSensitiveByKind()
    {
        var b = Box();
        b.Execute("redact_sensitive", JsonValue.Obj(("style", "redact"), ("kinds", JsonValue.Arr("face"))));
        Assert.Equal(AnnotationKind.Redact, Assert.Single(b.State.Annotations).Kind);
        b.Execute("redact_sensitive", JsonValue.Obj(("style", "blur")));
        Assert.Equal(3, b.State.Annotations.Count);
    }

    [Fact]
    public void StepsNumberThemselvesAndRemove()
    {
        var b = Box();
        b.Execute("add_annotation", JsonValue.Obj(("kind", "step"), ("x1", 10), ("y1", 10)));
        b.Execute("mark_text", JsonValue.Obj(("query", "cancel"), ("style", "step")));
        Assert.Equal(["1", "2"], b.State.Annotations.Select(a => a.Text));
        b.Execute("remove_annotations", JsonValue.Obj(("all", true)));
        Assert.Empty(b.State.Annotations);
    }

    [Fact]
    public void RemoveByShortIdAndNotesKeepTheirText()
    {
        var b = Box();
        b.Execute("add_annotation", JsonValue.Obj(("kind", "note"), ("x1", 10), ("y1", 10), ("text", "Broken since Tuesday")));
        var note = Assert.Single(b.State.Annotations);
        Assert.Equal("Broken since Tuesday", note.Note);
        Assert.Null(note.Text);
        b.Execute("remove_annotations", JsonValue.Obj(("ids", JsonValue.Arr(note.Id.ToString("D")[..6]))));
        Assert.Empty(b.State.Annotations);
    }

    [Fact]
    public void MissingTextReportsError()
    {
        var (o, err) = Box().Execute("mark_text", JsonValue.Obj(("query", "Publish"), ("style", "rectangle")));
        Assert.True(err);
        Assert.Contains("No on-screen text", o);
    }

    [Fact]
    public void ToolboxDoesNotChangeTheCallersState()
    {
        var state = new AgentState([], null, "x", [], new SizeD(100, 100));
        new AgentToolbox(state, Analysis.Empty).Execute("add_annotation", JsonValue.Obj(("kind", "step"), ("x1", 1), ("y1", 1)));
        Assert.Empty(state.Annotations);
    }

    [Fact]
    public void ToolSchemasListEverySensitiveKind()
    {
        var redact = AgentToolbox.Tools.Single(t => t.Name == "redact_sensitive");
        var kinds = redact.Parameters["properties"]?["kinds"]?["items"]?["enum"]?.ArrayValue;
        Assert.Equal(9, kinds?.Count);
        Assert.Contains(kinds!, k => k.StringValue == "accountID");
    }
}

/// <summary>Scripted model: proves the agent loop wires tool calls to the toolbox, results back, then the final reply.</summary>
internal sealed class ScriptedClient : ILLMClient
{
    public int Calls { get; private set; }
    public IReadOnlyList<ChatMessage> LastMessages { get; private set; } = [];

    public Task<ChatResponse> SendAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools, int maxTokens, CancellationToken ct = default)
    {
        Calls++;
        LastMessages = messages.ToList();
        if (Calls == 1)
            return Task.FromResult(new ChatResponse([
                new ChatPart.ToolUse("t1", "mark_text", JsonValue.Obj(("query", "Save"), ("style", "rectangle"))),
                new ChatPart.ToolUse("t2", "set_name_and_tags", JsonValue.Obj(("name", "Save dialog"), ("tags", JsonValue.Arr("dialog")))),
            ], "tool_use"));
        return Task.FromResult(new ChatResponse([new ChatPart.Text("Outlined the Save button.")], "end_turn"));
    }
}

internal sealed class LoopingClient(bool fail = false) : ILLMClient
{
    public Task<ChatResponse> SendAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools, int maxTokens, CancellationToken ct = default)
    {
        if (fail) throw new LLMException("boom");
        return Task.FromResult(new ChatResponse([new ChatPart.ToolUse(Guid.NewGuid().ToString(), "add_annotation",
            JsonValue.Obj(("kind", "step"), ("x1", 10), ("y1", 10)))], "tool_use"));
    }
}

public class AgentLoopTests
{
    private static readonly AgentState Small = new([], null, "x", [], new SizeD(400, 300));

    [Fact]
    public async Task LoopAppliesToolsAndReturnsReply()
    {
        var client = new ScriptedClient();
        var analysis = new Analysis([new OcrLine("Save", new RectD(600, 500, 60, 24))], []);
        var state = new AgentState([], null, "Capture", [], new SizeD(1000, 800));
        var r = await new EditAgent(client).RunAsync("outline save", TestImages.White(1000, 800), analysis, state);
        Assert.Equal("Outlined the Save button.", r.Reply);
        Assert.Equal([AnnotationKind.Rectangle], r.State.Annotations.Select(a => a.Kind));
        Assert.Equal("Save dialog", r.State.Name);
        Assert.Equal(2, client.Calls);
        Assert.Equal(2, client.LastMessages[^1].Parts.OfType<ChatPart.ToolResult>().Count());
    }

    [Fact]
    public async Task StopsAfterMaxSteps()
    {
        var r = await new EditAgent(new LoopingClient(), 3).RunAsync("go", TestImages.White(400, 300), Analysis.Empty, Small);
        Assert.Equal("Stopped after 3 steps.", r.Reply);
        Assert.Equal(3, r.State.Annotations.Count);
    }

    [Fact]
    public async Task ClientErrorPropagates()
    {
        var e = await Assert.ThrowsAsync<LLMException>(() => new EditAgent(new LoopingClient(fail: true)).RunAsync("go", TestImages.White(400, 300), Analysis.Empty, Small));
        Assert.Contains("boom", e.Message);
    }

    [Fact]
    public async Task CancellationStopsTheLoop()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new EditAgent(new LoopingClient()).RunAsync("go", TestImages.White(400, 300), Analysis.Empty, Small, ct: cts.Token));
    }
}

public class ProviderWireTests
{
    private static readonly IReadOnlyList<ChatMessage> Msgs =
    [
        ChatMessage.User("hi", [new byte[] { 1, 2, 3 }]),
        new(ChatRole.Assistant, [new ChatPart.Text("ok"), new ChatPart.ToolUse("c1", "crop", JsonValue.Obj(("x", 1)))]),
        new(ChatRole.User, [new ChatPart.ToolResult("c1", "done", false)]),
    ];

    private static readonly IReadOnlyList<ToolSpec> Tools = [new("crop", "d", JsonValue.Obj(("type", "object")))];

    private static JsonValue Body(HttpRequestMessage req) => JsonValue.Parse(req.Content!.ReadAsByteArrayAsync().Result);

    [Fact]
    public void AnthropicRequestShape()
    {
        using var req = new AnthropicClient("k", "m", new Uri("https://api.anthropic.com")).MakeRequest("sys", Msgs, Tools, 100);
        Assert.Equal("https://api.anthropic.com/v1/messages", req.RequestUri!.AbsoluteUri);
        Assert.Equal("k", req.Headers.GetValues("x-api-key").Single());
        var j = Body(req);
        Assert.Equal("sys", j["system"]?.StringValue);
        Assert.Equal("image", j["messages"]?[0]?["content"]?[0]?["type"]?.StringValue);
        Assert.Equal("c1", j["messages"]?[2]?["content"]?[0]?["tool_use_id"]?.StringValue);
        Assert.Equal("object", j["tools"]?[0]?["input_schema"]?["type"]?.StringValue);
    }

    [Fact]
    public void AnthropicParse()
    {
        var r = AnthropicClient.Parse(Encoding.UTF8.GetBytes("""{"content":[{"type":"text","text":"hey"},{"type":"tool_use","id":"x","name":"crop","input":{"x":2}}],"stop_reason":"tool_use"}"""));
        Assert.Equal("hey", r.Text);
        Assert.Equal([new ToolCall("x", "crop", JsonValue.Obj(("x", 2)))], r.ToolCalls);
    }

    [Fact]
    public void OpenAIRequestShape()
    {
        using var req = new OpenAICompatibleClient("k", "m", new Uri("https://api.openai.com/v1")).MakeRequest("sys", Msgs, Tools, 100);
        Assert.Equal("https://api.openai.com/v1/chat/completions", req.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer k", req.Headers.GetValues("authorization").Single());
        var m = Body(req)["messages"]!.ArrayValue!;
        Assert.Equal(["system", "user", "assistant", "tool"], m.Select(x => x["role"]?.StringValue));
        Assert.StartsWith("data:image/png;base64,", m[1]["content"]?[0]?["image_url"]?["url"]?.StringValue);
        Assert.Equal("""{"x":1}""", m[2]["tool_calls"]?[0]?["function"]?["arguments"]?.StringValue);
        Assert.Equal("c1", m[3]["tool_call_id"]?.StringValue);
        Assert.Equal("crop", Body(req)["tools"]?[0]?["function"]?["name"]?.StringValue);
    }

    [Fact]
    public void OpenAIParse()
    {
        var r = OpenAICompatibleClient.Parse(Encoding.UTF8.GetBytes("""{"choices":[{"message":{"content":null,"tool_calls":[{"id":"q","type":"function","function":{"name":"crop","arguments":"{\"x\":3}"}}]},"finish_reason":"tool_calls"}]}"""));
        Assert.Equal([new ToolCall("q", "crop", JsonValue.Obj(("x", 3)))], r.ToolCalls);
    }
}

public class ClientNetworkTests
{
    [Fact]
    public async Task AnthropicSendRoundTrip()
    {
        var stub = new StubHandler(req =>
        {
            Assert.Equal("/v1/messages", req.RequestUri!.AbsolutePath);
            return (200, """{"content":[{"type":"text","text":"hello"}],"stop_reason":"end_turn"}""");
        });
        var c = new AnthropicClient("k", "m", new Uri("https://api.example.test")) { Http = new HttpClient(stub) };
        Assert.Equal("hello", await c.AskAsync("s", "hi"));
    }

    [Fact]
    public async Task OpenAISendRoundTrip()
    {
        var stub = new StubHandler(_ => (200, """{"choices":[{"message":{"role":"assistant","content":"hey"},"finish_reason":"stop"}]}"""));
        var c = new OpenAICompatibleClient("k", "m", new Uri("https://api.example.test/v1")) { Http = new HttpClient(stub) };
        Assert.Equal("hey", await c.AskAsync("s", "hi"));
    }

    [Fact]
    public async Task HttpErrorSurfacesProviderMessage()
    {
        var c = new AnthropicClient("k", "m", new Uri("https://api.example.test")) { Http = new HttpClient(new StubHandler(_ => (401, """{"error":{"message":"invalid x-api-key"}}"""))) };
        var e = await Assert.ThrowsAsync<LLMException>(() => c.AskAsync("", "hi"));
        Assert.Contains("HTTP 401: invalid x-api-key", e.Message);
    }

    [Fact]
    public async Task HttpErrorWithPlainBodyKeepsBody()
    {
        var c = new OpenAICompatibleClient("k", "m", new Uri("https://api.example.test/v1")) { Http = new HttpClient(new StubHandler(_ => (503, "upstream down"))) };
        var e = await Assert.ThrowsAsync<LLMException>(() => c.AskAsync("", "hi"));
        Assert.Contains("HTTP 503: upstream down", e.Message);
    }

    [Fact]
    public async Task ListModelsStripsGeminiPrefix()
    {
        var stub = new StubHandler(_ => (200, """{"data":[{"id":"models/gemini-2.5-flash"},{"id":"a-model"}]}"""));
        var models = await new ProviderSettings(ProviderKind.Gemini).ListModelsAsync("key", new HttpClient(stub));
        Assert.Equal(["a-model", "gemini-2.5-flash"], models);
        Assert.Equal("Bearer key", stub.Requests[0].Headers.GetValues("authorization").Single());
    }
}

public class ChatGPTPlanTests
{
    private static Dictionary<string, string> Query(Uri u) => LoopbackListener.ParseQuery(u.Query.TrimStart('?'));

    [Fact]
    public void PkceChallengeIsSha256OfVerifier()
    {
        var (v, c) = ChatGPTOAuth.Pkce();
        Assert.Equal(ChatGPTOAuth.Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(v))), c);
        Assert.DoesNotContain('=', v);
        Assert.DoesNotContain('+', v);
        Assert.DoesNotContain('/', v);
        Assert.True(v.Length >= 43);
    }

    [Fact]
    public void AuthorizeUrlForFirstSignInRegistersPinpoint()
    {
        var url = ChatGPTOAuth.AuthorizeRequestUrl(null, "urn:uuid:x", null, "http://127.0.0.1:1455/auth/callback", "s", "n", "c");
        var q = Query(url);
        Assert.Equal("auth.openai.com", url.Host);
        Assert.Equal("dynamic_agent_client", q["client_id"]);
        Assert.Equal("Pinpoint", q["agent_name_hint"]);
        Assert.Contains("chatgpt.tokens.use.direct", q["scope"]);
        Assert.Equal("https://api.openai.com/v1", q["resource"]);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.Equal("http://127.0.0.1:1455/auth/callback", q["redirect_uri"]);
    }

    [Fact]
    public void AuthorizeUrlForReturningUserUsesIssuedClient()
    {
        var s = ChatGPTOAuth.AuthorizeRequestUrl("app_123", "h", "a@b.co", "r", "s", "n", "c").AbsoluteUri;
        Assert.Contains("client_id=app_123", s);
        Assert.DoesNotContain("agent_name_hint", s);
        Assert.Contains("login_hint=a@b.co", s);
    }

    [Fact]
    public void JwtClaims()
    {
        var payload = ChatGPTOAuth.Base64Url(Encoding.UTF8.GetBytes("""{"sub":"user-1","email":"me@x.com","nonce":"abc"}"""));
        var claims = ChatGPTOAuth.JwtClaims($"e30.{payload}.sig");
        Assert.Equal("user-1", claims?["sub"]?.StringValue);
        Assert.Equal("abc", claims?["nonce"]?.StringValue);
        Assert.Null(ChatGPTOAuth.JwtClaims("nope"));
    }

    [Fact]
    public void FormBodyIsSortedAndEncoded() =>
        Assert.Equal("a=1%202&b=x%2By", ChatGPTOAuth.FormBody(new Dictionary<string, string> { ["b"] = "x+y", ["a"] = "1 2" }));

    [Fact]
    public void ResponsesBodyShape()
    {
        var msgs = new List<ChatMessage>
        {
            ChatMessage.User("hi", [new byte[] { 1, 2 }]),
            new(ChatRole.Assistant, [new ChatPart.Text("ok"), new ChatPart.ToolUse("call_1", "crop", JsonValue.Obj(("x", 1)))]),
            new(ChatRole.User, [new ChatPart.ToolResult("call_1", "done", false)]),
        };
        var body = ChatGPTPlanClient.MakeBody("gpt-5.6-sol", "sys", msgs, [new ToolSpec("crop", "d", JsonValue.Obj(("type", "object")))]);
        Assert.Equal(JsonValue.True, body["stream"]);
        Assert.Equal(JsonValue.False, body["store"]);
        Assert.Equal("sys", body["instructions"]?.StringValue);
        Assert.Equal("low", body["reasoning"]?["effort"]?.StringValue);
        var input = body["input"]!.ArrayValue!;
        Assert.Equal(["message", "message", "function_call", "function_call_output"], input.Select(i => i["type"]?.StringValue));
        Assert.Equal("input_image", input[0]["content"]?[0]?["type"]?.StringValue);
        Assert.Equal("output_text", input[1]["content"]?[0]?["type"]?.StringValue);
        Assert.Equal("pinpoint", input[2]["namespace"]?.StringValue);
        Assert.Equal("""{"x":1}""", input[2]["arguments"]?.StringValue);
        Assert.Equal("namespace", body["tools"]?[0]?["type"]?.StringValue);
        Assert.Equal("crop", body["tools"]?[0]?["tools"]?[0]?["name"]?.StringValue);
    }

    [Fact]
    public void CollectStreamEvents()
    {
        var events = new[]
        {
            JsonValue.Obj(("type", "response.output_text.delta"), ("delta", "Hel")),
            JsonValue.Obj(("type", "response.output_text.delta"), ("delta", "lo")),
            JsonValue.Obj(("type", "response.output_item.done"), ("item", JsonValue.Obj(("type", "function_call"), ("call_id", "c1"), ("name", "pinpoint.crop"), ("arguments", """{"x":5}""")))),
            JsonValue.Obj(("type", "response.completed"), ("response", JsonValue.Obj(("output", JsonValue.Arr(JsonValue.Obj(("type", "function_call"), ("call_id", "c1"), ("name", "crop"), ("arguments", "{}"))))))),
        };
        var r = ChatGPTPlanClient.Collect(events);
        Assert.Equal("Hello", r.Text);
        Assert.Equal([new ToolCall("c1", "crop", JsonValue.Obj(("x", 5)))], r.ToolCalls);
    }

    [Fact]
    public void CollectThrowsOnFailure() =>
        Assert.Throws<LLMException>(() => ChatGPTPlanClient.Collect([JsonValue.Obj(("type", "response.failed"), ("response", JsonValue.Obj(("error", JsonValue.Obj(("message", "limit"))))))]));

    [Fact]
    public async Task LoopbackListenerCapturesTheRedirect()
    {
        using var l = LoopbackListener.Start("st", allowAnyPort: true);
        Assert.Equal(("400 Bad Request", "State mismatch"), l.Respond("GET /auth/callback?state=wrong HTTP/1.1\r\n"));
        Assert.Equal("404 Not Found", l.Respond("GET /other HTTP/1.1\r\n").Status);
        using (var client = new TcpClient())
        {
            await client.ConnectAsync("127.0.0.1", l.Port);
            var s = client.GetStream();
            await s.WriteAsync(Encoding.ASCII.GetBytes("GET /auth/callback?code=abc%20d&state=st HTTP/1.1\r\nHost: x\r\n\r\n"));
            var buf = new byte[4096];
            int n = await s.ReadAsync(buf);
            Assert.StartsWith("HTTP/1.1 200 OK", Encoding.UTF8.GetString(buf, 0, n));
        }
        var p = await l.WaitForCallbackAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal("abc d", p["code"]);
    }

    [Fact]
    public async Task LoopbackListenerTimesOut()
    {
        using var l = LoopbackListener.Start("st", allowAnyPort: true);
        var e = await Assert.ThrowsAsync<LLMException>(() => l.WaitForCallbackAsync(TimeSpan.FromMilliseconds(50), CancellationToken.None));
        Assert.Contains("timed out", e.Message);
    }

    [Fact]
    public void SignedOutAccountRefusesToMakeAClient()
    {
        var saved = ChatGPTAccount.Shared;
        try
        {
            using var dir = new TempDir();
            ChatGPTAccount.Shared = new ChatGPTAccount(new MemorySecretStore(), new KeyValueStore(Path.Combine(dir.Path, "s.json")));
            Assert.Throws<LLMException>(() => new ProviderSettings(ProviderKind.Chatgpt).MakeClient(""));
        }
        finally { ChatGPTAccount.Shared = saved; }
    }
}

public class OtherProviderTests
{
    [Fact]
    public void OpenRouterHeadersAndDefaults()
    {
        var s = new ProviderSettings(ProviderKind.Openrouter);
        Assert.Equal("https://openrouter.ai/api/v1", s.BaseUrl);
        var c = Assert.IsType<OpenAICompatibleClient>(s.MakeClient("or-key"));
        using var req = c.MakeRequest("", [ChatMessage.User("hi")], [], 10);
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", req.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer or-key", req.Headers.GetValues("authorization").Single());
        Assert.Equal("Pinpoint", req.Headers.GetValues("X-Title").Single());
    }

    [Fact]
    public void OpenRouterNeedsKey() => Assert.Throws<LLMException>(() => new ProviderSettings(ProviderKind.Openrouter).MakeClient(""));

    [Fact]
    public void RejectsNonHttpBaseUrl() =>
        Assert.Throws<LLMException>(() => new ProviderSettings(ProviderKind.Custom, "m", "file:///etc/passwd").MakeClient(""));

    [Fact]
    public void CodexToolProtocol()
    {
        var prompt = CodexClient.BuildPrompt("S", [ChatMessage.User("do it", [new byte[] { 1 }])], [new ToolSpec("crop", "Crop", JsonValue.Obj(("type", "object")))]);
        Assert.Contains("- crop: Crop", prompt);
        Assert.Contains("[attached image 1]", prompt);
        var r = CodexClient.Parse("""{"reply":"ok","tool_calls":[{"name":"crop","arguments_json":"{\"x\":2}"}]}""", expectTools: true);
        Assert.Equal("ok", r.Text);
        Assert.Equal("crop", r.ToolCalls[0].Name);
        Assert.Equal(JsonValue.Obj(("x", 2)), r.ToolCalls[0].Input);
    }

    [Fact]
    public void CodexExplicitPathMustExist() => Assert.Null(CodexClient.Locate(Path.Combine(Path.GetTempPath(), "no-such-codex-binary")));

    [Fact]
    public void ProviderSettingsUseTheMacJsonKeys()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new ProviderSettings(ProviderKind.Ollama), StoreJson.Compact);
        Assert.Equal("""{"kind":"ollama","model":"qwen2.5vl","baseURL":"http://localhost:11434/v1"}""", json);
    }
}

public class ModelPickerTests
{
    private static readonly string[] Plan = ["gpt-5.6-sol", "gpt-5.6-mini", "gpt-5.5", "gpt-5.6-pro", "gpt-5.1-codex", "gpt-5-nano", "gpt-4.1",
                                             "gpt-image-1", "gpt-realtime", "o3", "gpt-4o-mini-transcribe"];

    [Fact] public void PicksNewestFullModelForEdits() => Assert.Equal("gpt-5.6-sol", ModelPicker.Best(Plan));
    [Fact] public void PicksNewestMiniForFastJobs() => Assert.Equal("gpt-5.6-mini", ModelPicker.Best(Plan, fast: true));

    [Fact]
    public void ExcludesUnsuitable()
    {
        var ranked = ModelPicker.Ranked(Plan);
        Assert.DoesNotContain("gpt-image-1", ranked);
        Assert.DoesNotContain("gpt-realtime", ranked);
        Assert.DoesNotContain("gpt-4o-mini-transcribe", ranked);
        Assert.True(ranked.IndexOf("gpt-5.5") < ranked.IndexOf("gpt-5.6-pro"), "pro is too slow");
        Assert.True(ranked.IndexOf("gpt-5.5") < ranked.IndexOf("gpt-5.1-codex"));
    }

    [Fact]
    public void AutoSentinels()
    {
        Assert.True(ModelPicker.IsAuto(""));
        Assert.True(ModelPicker.IsAuto("auto"));
        Assert.True(ModelPicker.IsAuto("auto-fast"));
        Assert.False(ModelPicker.IsAuto("gpt-5.5"));
    }
}

public class SecurityHardeningTests
{
    [Fact]
    public void ControlCharacterCantSmuggleAJavascriptLink() =>
        Assert.DoesNotContain("<a ", Markdown.ToHtml("[click](\u0001javascript:alert(1))"));

    [Fact]
    public void BatchShimsRefuseCmdMetacharacters()
    {
        Assert.Equal("a&b", CodexClient.UnsafeForBatch(@"C:\npm\codex.cmd", ["exec", "a&b"]));
        Assert.Null(CodexClient.UnsafeForBatch(@"C:\npm\codex.cmd", ["exec", @"C:\Temp\x.png"]));
        Assert.Null(CodexClient.UnsafeForBatch(@"C:\bin\codex.exe", ["a&b"]));
    }

    [Fact]
    public async Task CodexRejectsModelNamesWithShellCharacters()
    {
        var e = await Assert.ThrowsAsync<LLMException>(() => new CodexClient("codex", "gpt\"&calc").SendAsync("", [ChatMessage.User("hi")], [], 10));
        Assert.Contains("valid Codex model", e.Message);
    }

    [Fact]
    public void KeysAreNeverSentOverPlainHttpToAnotherHost()
    {
        Assert.Throws<LLMException>(() => new ProviderSettings(ProviderKind.Custom, "m", "http://api.example.com/v1").MakeClient("secret"));
        Assert.IsType<OpenAICompatibleClient>(new ProviderSettings(ProviderKind.Custom, "m", "http://localhost:1234/v1").MakeClient("secret"));
        Assert.IsType<OpenAICompatibleClient>(new ProviderSettings(ProviderKind.Ollama).MakeClient(""));
    }

    [Fact]
    public void MalformedPngIsRejectedNotThrown()
    {
        var good = new PngCodec().EncodePng(TestImages.White(4, 4));
        var shortHeader = (byte[])good.Clone();
        shortHeader[11] = 5;   // IHDR length field says 5 instead of 13
        Assert.Null(new PngCodec().Decode(shortHeader));
        Assert.Null(new PngCodec().Decode(good[..20]));
        Assert.Null(new PngCodec().Decode([1, 2, 3]));
    }
}
