using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;

namespace Pinpoint.Core;

public enum ChatRole { User, Assistant }

public abstract record ChatPart
{
    public sealed record Text(string Value) : ChatPart;

    public sealed record Image(byte[] Png) : ChatPart
    {
        public bool Equals(Image? other) => other is not null && Png.AsSpan().SequenceEqual(other.Png);
        public override int GetHashCode() => Png.Length;
    }

    public sealed record ToolUse(string Id, string Name, JsonValue Input) : ChatPart;
    public sealed record ToolResult(string Id, string Content, bool IsError) : ChatPart;
}

public sealed record ChatMessage(ChatRole Role, IReadOnlyList<ChatPart> Parts)
{
    public static ChatMessage User(string text, IEnumerable<byte[]>? images = null) =>
        new(ChatRole.User, (images ?? []).Select(i => (ChatPart)new ChatPart.Image(i)).Append(new ChatPart.Text(text)).ToList());

    public string RoleName => Role == ChatRole.User ? "user" : "assistant";
}

public sealed record ToolSpec(string Name, string Description, JsonValue Parameters);

public sealed record ToolCall(string Id, string Name, JsonValue Input);

public sealed record ChatResponse(IReadOnlyList<ChatPart> Parts, string? StopReason)
{
    public string Text => string.Join("\n", Parts.OfType<ChatPart.Text>().Select(t => t.Value));
    public List<ToolCall> ToolCalls => Parts.OfType<ChatPart.ToolUse>().Select(t => new ToolCall(t.Id, t.Name, t.Input)).ToList();
}

/// <summary>A problem talking to an AI provider; the message is written for the user.</summary>
public sealed class LLMException(string message) : Exception(message);

public interface ILLMClient
{
    Task<ChatResponse> SendAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools, int maxTokens,
                                 CancellationToken ct = default);
}

public static class LLMClientExtensions
{
    /// <summary>One-shot question with optional images; returns plain text.</summary>
    public static async Task<string> AskAsync(this ILLMClient client, string system, string prompt, IEnumerable<byte[]>? images = null,
                                              int maxTokens = 2048, CancellationToken ct = default) =>
        (await client.SendAsync(system, [ChatMessage.User(prompt, images)], [], maxTokens, ct).ConfigureAwait(false)).Text;
}

public static class SharedHttp
{
    // No automatic redirects: .NET drops Authorization on a redirect but not x-api-key, which would leak to the new host.
    public static HttpClient Client { get; } = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public static Uri Append(Uri baseUrl, string path) => new(baseUrl.AbsoluteUri.TrimEnd('/') + "/" + path);

    public static ByteArrayContent JsonContent(JsonValue body)
    {
        var c = new ByteArrayContent(body.ToBytes());
        c.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return c;
    }

    /// <summary>Sends a request and returns the body, turning non-2xx answers into the provider's own error message.</summary>
    public static async Task<byte[]> PerformAsync(HttpClient http, HttpRequestMessage req, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var resp = await http.SendAsync(req, cts.Token).ConfigureAwait(false);
            var data = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            if (code is < 200 or >= 300)
            {
                var msg = Encoding.UTF8.GetString(data, 0, Math.Min(600, data.Length));
                if (JsonValue.TryParse(data) is { } j)
                    msg = j["error"]?["message"]?.StringValue ?? j["error"]?.StringValue ?? j["message"]?.StringValue ?? msg;
                throw new LLMException($"HTTP {code}: {msg}");
            }
            return data;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LLMException($"The request timed out after {(int)timeout.TotalSeconds} seconds.");
        }
        catch (HttpRequestException e)
        {
            throw new LLMException($"Couldn't reach {req.RequestUri?.Host}: {e.Message}");
        }
    }
}

/// <summary>Anthropic Messages API.</summary>
public sealed class AnthropicClient(string apiKey, string model, Uri baseUrl) : ILLMClient
{
    public string ApiKey { get; } = apiKey;
    public string Model { get; } = model;
    public Uri BaseUrl { get; } = baseUrl;
    public HttpClient Http { get; init; } = SharedHttp.Client;

    public HttpRequestMessage MakeRequest(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools, int maxTokens)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, SharedHttp.Append(BaseUrl, "v1/messages"));
        req.Headers.TryAddWithoutValidation("x-api-key", ApiKey);
        req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        var body = new List<(string, JsonValue)>
        {
            ("model", Model), ("max_tokens", maxTokens), ("messages", JsonValue.Arr(messages.Select(Encode))),
        };
        if (system.Length > 0) body.Add(("system", system));
        if (tools.Count > 0)
            body.Add(("tools", JsonValue.Arr(tools.Select(t => JsonValue.Obj(("name", t.Name), ("description", t.Description), ("input_schema", t.Parameters))))));
        req.Content = SharedHttp.JsonContent(JsonValue.Obj([.. body]));
        return req;
    }

    internal static JsonValue Encode(ChatMessage m) => JsonValue.Obj(
        ("role", m.RoleName),
        ("content", JsonValue.Arr(m.Parts.Select(p => p switch
        {
            ChatPart.Text t => JsonValue.Obj(("type", "text"), ("text", t.Value)),
            ChatPart.Image i => JsonValue.Obj(("type", "image"), ("source", JsonValue.Obj(
                ("type", "base64"), ("media_type", "image/png"), ("data", Convert.ToBase64String(i.Png))))),
            ChatPart.ToolUse u => JsonValue.Obj(("type", "tool_use"), ("id", u.Id), ("name", u.Name), ("input", u.Input)),
            ChatPart.ToolResult r => JsonValue.Obj(("type", "tool_result"), ("tool_use_id", r.Id), ("content", r.Content), ("is_error", r.IsError)),
            _ => JsonValue.Null,
        }))));

    public static ChatResponse Parse(byte[] data)
    {
        var j = JsonValue.TryParse(data) ?? throw new LLMException("The provider returned something that isn't JSON.");
        var blocks = j["content"]?.ArrayValue ?? throw new LLMException($"Unexpected response: {Truncate(j.ToJsonString(), 300)}");
        var parts = new List<ChatPart>();
        foreach (var b in blocks)
        {
            switch (b["type"]?.StringValue)
            {
                case "text": parts.Add(new ChatPart.Text(b["text"]?.StringValue ?? "")); break;
                case "tool_use":
                    parts.Add(new ChatPart.ToolUse(b["id"]?.StringValue ?? Guid.NewGuid().ToString(), b["name"]?.StringValue ?? "",
                                                   b["input"] ?? JsonValue.Obj()));
                    break;
            }
        }
        return new ChatResponse(parts, j["stop_reason"]?.StringValue);
    }

    internal static string Truncate(string s, int n) => s.Length > n ? s[..n] : s;

    public async Task<ChatResponse> SendAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools, int maxTokens,
                                              CancellationToken ct = default)
    {
        using var req = MakeRequest(system, messages, tools, maxTokens);
        return Parse(await SharedHttp.PerformAsync(Http, req, TimeSpan.FromSeconds(180), ct).ConfigureAwait(false));
    }
}

/// <summary>OpenAI-compatible Chat Completions (OpenAI, Gemini, Ollama, LM Studio, OpenRouter, ...).</summary>
public sealed class OpenAICompatibleClient(string apiKey, string model, Uri baseUrl) : ILLMClient
{
    public string ApiKey { get; } = apiKey;
    public string Model { get; } = model;
    public Uri BaseUrl { get; } = baseUrl;
    public HttpClient Http { get; init; } = SharedHttp.Client;

    public HttpRequestMessage MakeRequest(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools, int maxTokens)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, SharedHttp.Append(BaseUrl, "chat/completions"));
        if (ApiKey.Length > 0) req.Headers.TryAddWithoutValidation("authorization", $"Bearer {ApiKey}");
        if (BaseUrl.Host.Contains("openrouter.ai", StringComparison.OrdinalIgnoreCase))
        {
            // Optional OpenRouter attribution headers.
            req.Headers.TryAddWithoutValidation("HTTP-Referer", "https://github.com/g-baskin/pinpoint");
            req.Headers.TryAddWithoutValidation("X-Title", "Pinpoint");
        }
        var msgs = new List<JsonValue>();
        if (system.Length > 0) msgs.Add(JsonValue.Obj(("role", "system"), ("content", system)));
        foreach (var m in messages) msgs.AddRange(Encode(m));
        var body = new List<(string, JsonValue)> { ("model", Model), ("messages", JsonValue.Arr(msgs)), ("max_tokens", maxTokens) };
        if (tools.Count > 0)
            body.Add(("tools", JsonValue.Arr(tools.Select(t => JsonValue.Obj(("type", "function"), ("function", JsonValue.Obj(
                ("name", t.Name), ("description", t.Description), ("parameters", t.Parameters))))))));
        req.Content = SharedHttp.JsonContent(JsonValue.Obj([.. body]));
        return req;
    }

    internal static List<JsonValue> Encode(ChatMessage m)
    {
        var o = new List<JsonValue>();
        if (m.Role == ChatRole.Assistant)
        {
            var text = string.Join("\n", m.Parts.OfType<ChatPart.Text>().Select(t => t.Value));
            var calls = m.Parts.OfType<ChatPart.ToolUse>().Select(u => JsonValue.Obj(("id", u.Id), ("type", "function"),
                ("function", JsonValue.Obj(("name", u.Name), ("arguments", u.Input.ToJsonString()))))).ToList();
            var msg = new List<(string, JsonValue)> { ("role", "assistant"), ("content", text.Length == 0 ? JsonValue.Null : text) };
            if (calls.Count > 0) msg.Add(("tool_calls", JsonValue.Arr(calls)));
            o.Add(JsonValue.Obj([.. msg]));
            return o;
        }
        // Tool results must directly follow the assistant turn, as role "tool" messages.
        foreach (var r in m.Parts.OfType<ChatPart.ToolResult>())
            o.Add(JsonValue.Obj(("role", "tool"), ("tool_call_id", r.Id), ("content", r.Content)));
        var content = new List<JsonValue>();
        foreach (var p in m.Parts)
        {
            if (p is ChatPart.Text t) content.Add(JsonValue.Obj(("type", "text"), ("text", t.Value)));
            else if (p is ChatPart.Image i)
                content.Add(JsonValue.Obj(("type", "image_url"), ("image_url", JsonValue.Obj(("url", "data:image/png;base64," + Convert.ToBase64String(i.Png))))));
        }
        if (content.Count > 0) o.Add(JsonValue.Obj(("role", "user"), ("content", JsonValue.Arr(content))));
        return o;
    }

    public static ChatResponse Parse(byte[] data)
    {
        var j = JsonValue.TryParse(data) ?? throw new LLMException("The provider returned something that isn't JSON.");
        var msg = j["choices"]?[0]?["message"] ?? throw new LLMException($"Unexpected response: {AnthropicClient.Truncate(j.ToJsonString(), 300)}");
        var parts = new List<ChatPart>();
        if (msg["content"]?.StringValue is { Length: > 0 } t) parts.Add(new ChatPart.Text(t));
        foreach (var c in msg["tool_calls"]?.ArrayValue ?? [])
        {
            var argStr = c["function"]?["arguments"]?.StringValue ?? "{}";
            var input = JsonValue.TryParse(argStr) ?? c["function"]?["arguments"] ?? JsonValue.Obj();
            parts.Add(new ChatPart.ToolUse(c["id"]?.StringValue ?? Guid.NewGuid().ToString(), c["function"]?["name"]?.StringValue ?? "", input));
        }
        return new ChatResponse(parts, j["choices"]?[0]?["finish_reason"]?.StringValue);
    }

    public async Task<ChatResponse> SendAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools, int maxTokens,
                                              CancellationToken ct = default)
    {
        using var req = MakeRequest(system, messages, tools, maxTokens);
        return Parse(await SharedHttp.PerformAsync(Http, req, TimeSpan.FromSeconds(300), ct).ConfigureAwait(false));
    }
}

[JsonConverter(typeof(CamelEnumConverter<ProviderKind>))]
public enum ProviderKind { Chatgpt, Codex, Anthropic, Openai, Openrouter, Gemini, Ollama, Custom }

public static class ProviderKindExtensions
{
    public static string DisplayName(this ProviderKind k) => k switch
    {
        ProviderKind.Chatgpt => "ChatGPT (sign in with your plan)",
        ProviderKind.Codex => "ChatGPT via Codex CLI",
        ProviderKind.Anthropic => "Anthropic (Claude)",
        ProviderKind.Openai => "OpenAI API",
        ProviderKind.Openrouter => "OpenRouter",
        ProviderKind.Gemini => "Google Gemini",
        ProviderKind.Ollama => "Ollama (local, offline)",
        _ => "Custom (OpenAI-compatible)",
    };

    public static string DefaultBaseUrl(this ProviderKind k) => k switch
    {
        ProviderKind.Chatgpt => "https://api.openai.com/v1",
        ProviderKind.Codex => "",   // path to the codex executable; empty = auto-detect
        ProviderKind.Anthropic => "https://api.anthropic.com",
        ProviderKind.Openai => "https://api.openai.com/v1",
        ProviderKind.Openrouter => "https://openrouter.ai/api/v1",
        ProviderKind.Gemini => "https://generativelanguage.googleapis.com/v1beta/openai",
        ProviderKind.Ollama => "http://localhost:11434/v1",
        _ => "http://localhost:1234/v1",
    };

    /// <summary>Starting suggestions only; "Fetch models" in Settings gets the current list.</summary>
    public static string DefaultModel(this ProviderKind k) => k switch
    {
        ProviderKind.Chatgpt => "auto",
        ProviderKind.Codex => "",
        ProviderKind.Anthropic => "claude-sonnet-4-5",
        ProviderKind.Openai => "gpt-4.1",
        ProviderKind.Openrouter => "openai/gpt-4.1-mini",
        ProviderKind.Gemini => "gemini-2.5-flash",
        ProviderKind.Ollama => "qwen2.5vl",
        _ => "",
    };

    public static bool NeedsKey(this ProviderKind k) =>
        k is ProviderKind.Anthropic or ProviderKind.Openai or ProviderKind.Openrouter or ProviderKind.Gemini;

    public static string Raw(this ProviderKind k) => RawEnum<ProviderKind>.Of(k);
}

public sealed record ProviderSettings
{
    public ProviderKind Kind { get; init; }
    public string Model { get; init; } = "";
    [JsonPropertyName("baseURL")] public string BaseUrl { get; init; } = "";

    [JsonConstructor]
    public ProviderSettings() { }

    public ProviderSettings(ProviderKind kind, string? model = null, string? baseUrl = null)
    {
        Kind = kind; Model = model ?? kind.DefaultModel(); BaseUrl = baseUrl ?? kind.DefaultBaseUrl();
    }

    /// <summary>A usable provider URL: https anywhere, or plain http only to this PC (where Ollama and LM Studio run) when a key would be sent.</summary>
    internal static Uri ValidBaseUrl(string baseUrl, string apiKey)
    {
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var url) || (url.Scheme != "http" && url.Scheme != "https"))
            throw new LLMException("Invalid base URL");
        if (url.Scheme == "http" && apiKey.Length > 0 && !url.IsLoopback)
            throw new LLMException("Use an https:// base URL so your API key isn't sent unencrypted (plain http is only allowed for this PC).");
        return url;
    }

    public ILLMClient MakeClient(string apiKey)
    {
        if (Kind == ProviderKind.Chatgpt)
        {
            if (!ChatGPTAccount.Shared.IsSignedIn) throw new LLMException("Click “Sign in with ChatGPT” in Pinpoint Settings first.");
            var m = Model.Trim();
            return new ChatGPTPlanClient(ModelPicker.IsAuto(m) ? ModelPicker.Auto : m);
        }
        if (Kind == ProviderKind.Codex)
        {
            var exe = CodexClient.Locate(BaseUrl) ?? throw new LLMException(
                "Couldn't find the Codex CLI. Install it (npm i -g @openai/codex), run `codex login` and choose “Sign in with ChatGPT”, or set its path in Settings.");
            return new CodexClient(exe, Model.Trim());
        }
        var url = ValidBaseUrl(BaseUrl, apiKey);
        if (Model.Trim().Length == 0) throw new LLMException("Choose a model in Settings");
        if (Kind.NeedsKey() && apiKey.Length == 0) throw new LLMException($"Add your {Kind.DisplayName()} API key in Settings");
        return Kind == ProviderKind.Anthropic ? new AnthropicClient(apiKey, Model, url) : new OpenAICompatibleClient(apiKey, Model, url);
    }

    public async Task<List<string>> ListModelsAsync(string apiKey, HttpClient? http = null, CancellationToken ct = default)
    {
        if (Kind == ProviderKind.Chatgpt) return await ChatGPTAccount.Shared.ModelsAsync(ct).ConfigureAwait(false);
        if (Kind == ProviderKind.Codex) return [.. CodexClient.SuggestedModels];
        var b = ValidBaseUrl(BaseUrl, apiKey);
        using var req = new HttpRequestMessage(HttpMethod.Get, SharedHttp.Append(b, Kind == ProviderKind.Anthropic ? "v1/models" : "models"));
        if (Kind == ProviderKind.Anthropic)
        {
            req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
            req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        else if (apiKey.Length > 0) req.Headers.TryAddWithoutValidation("authorization", $"Bearer {apiKey}");
        var j = JsonValue.Parse(await SharedHttp.PerformAsync(http ?? SharedHttp.Client, req, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false));
        var ids = (j["data"]?.ArrayValue ?? j["models"]?.ArrayValue ?? [])
            .Select(x => x["id"]?.StringValue ?? x["name"]?.StringValue).OfType<string>();
        return ids.Select(i => i.StartsWith("models/", StringComparison.Ordinal) ? i[7..] : i).Order(StringComparer.Ordinal).ToList();
    }
}
