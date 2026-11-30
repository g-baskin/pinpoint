using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pinpoint.Core;

// "Sign in with ChatGPT": OpenAI's agent sign-in that lets an app use the user's ChatGPT plan through the OpenAI API.
// Flow: PKCE + dynamic app registration ("Pinpoint") at auth.openai.com, loopback callback on 127.0.0.1:1455,
// tokens kept in the secret store and refreshed automatically. Requests go to https://api.openai.com/v1/responses.

public sealed record ChatGPTCredentials
{
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public string ClientId { get; set; } = "";
    public string Subject { get; set; } = "";
    public string? Email { get; set; }
    public string? IdToken { get; set; }
}

public static class ChatGPTOAuth
{
    public const string Issuer = "https://auth.openai.com";
    public const string AuthorizeUrl = Issuer + "/api/accounts/authorize";
    public const string TokenUrl = Issuer + "/api/accounts/oauth/token";
    public const string RevokeUrl = Issuer + "/api/accounts/oauth/revoke";
    public const string RegistrationClientId = "dynamic_agent_client";
    public const string AgentName = "Pinpoint";
    public const string Resource = "https://api.openai.com/v1";
    public const string PlanScope = "chatgpt.tokens.use.direct";
    public const string Scopes = "openid profile email offline_access resource.invoke " + PlanScope;
    public const string ApiBase = "https://api.openai.com/v1";
    public const string CallbackPath = "/auth/callback";
    public const int PreferredPort = 1455;

    public static string Base64Url(byte[] data) => Convert.ToBase64String(data).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static byte[] RandomBytes(int n) => RandomNumberGenerator.GetBytes(n);

    public static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Base64Url(RandomBytes(32));
        return (verifier, Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(verifier))));
    }

    public static Uri AuthorizeRequestUrl(string? clientId, string hostId, string? email, string redirectUri, string state, string nonce, string challenge)
    {
        var q = new List<(string, string)> { ("client_id", clientId ?? RegistrationClientId) };
        if (clientId is null) q.Add(("agent_name_hint", AgentName));
        q.Add(("ext_agent_host_id", hostId));
        if (email is not null) q.Add(("login_hint", email));
        q.AddRange([
            ("response_type", "code"), ("redirect_uri", redirectUri), ("scope", Scopes), ("resource", Resource),
            ("state", state), ("nonce", nonce), ("code_challenge_method", "S256"), ("code_challenge", challenge),
        ]);
        return new Uri(AuthorizeUrl + "?" + string.Join("&", q.Select(p => $"{p.Item1}={QueryEscape(p.Item2)}")));
    }

    /// <summary>Percent-encodes a query value, leaving characters a URL query allows (like ':', '/' and '@') readable.</summary>
    internal static string QueryEscape(string v)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(v))
        {
            char c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || "-._~!$'()*,;:@/?".Contains(c)) sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Decodes a JWT payload (no signature check: the token came straight from auth.openai.com over TLS).</summary>
    public static JsonValue? JwtClaims(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        var s = parts[1].Replace('-', '+').Replace('_', '/');
        while (s.Length % 4 != 0) s += "=";
        try { return JsonValue.TryParse(Convert.FromBase64String(s)); }
        catch (FormatException) { return null; }
    }

    internal static string FormBody(IDictionary<string, string> fields) =>
        string.Join("&", fields.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));

    internal static async Task<JsonValue> PostFormAsync(string url, IDictionary<string, string> fields, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(FormBody(fields), Encoding.UTF8, "application/x-www-form-urlencoded"),
        };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        using var resp = await SharedHttp.Client.SendAsync(req, cts.Token).ConfigureAwait(false);
        var data = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        var j = JsonValue.TryParse(data) ?? JsonValue.Null;
        int code = (int)resp.StatusCode;
        if (code is < 200 or >= 300)
        {
            var reason = j["error_description"]?.StringValue ?? j["error"]?.StringValue ?? Encoding.UTF8.GetString(data, 0, Math.Min(300, data.Length));
            throw new LLMException($"ChatGPT sign-in failed ({code}): {reason}");
        }
        return j;
    }
}

/// <summary>Stores credentials and app registration and performs sign-in, refresh and sign-out.</summary>
public sealed class ChatGPTAccount(ISecretStore secrets, KeyValueStore settings)
{
    public static ChatGPTAccount Shared { get; set; } = new(SecretStore.Default, KeyValueStore.Default);

    private readonly object _lock = new();
    private const string CredsKey = "chatgpt.credentials";
    private const string RegKey = "chatgpt.registration";
    private ChatGPTCredentials? _cached;
    private Task<ChatGPTCredentials>? _refreshTask;

    private sealed record Registration(string ClientId, string Subject, string? Email);

    public ChatGPTCredentials? Credentials
    {
        get
        {
            lock (_lock)
            {
                if (_cached is null && secrets.Get(CredsKey) is { Length: > 0 } s)
                {
                    try { _cached = JsonSerializer.Deserialize<ChatGPTCredentials>(s, StoreJson.Compact); }
                    catch (JsonException) { _cached = null; }
                }
                return _cached;
            }
        }
    }

    public bool IsSignedIn => Credentials is not null;
    public string? Email => Credentials?.Email;

    private bool Save(ChatGPTCredentials? c)
    {
        lock (_lock) _cached = c;
        return secrets.Set(c is null ? "" : JsonSerializer.Serialize(c, StoreJson.Compact), CredsKey);
    }

    private Registration? LoadRegistration()
    {
        var s = secrets.Get(RegKey);
        if (s.Length == 0) return null;
        try { return JsonSerializer.Deserialize<Registration>(s, StoreJson.Compact); }
        catch (JsonException) { return null; }
    }

    private bool SaveRegistration(Registration r) => secrets.Set(JsonSerializer.Serialize(r, StoreJson.Compact), RegKey);

    private string HostId
    {
        get
        {
            const string key = "chatgptHostId";
            if (settings.GetString(key) is { } v && v.StartsWith("urn:uuid:", StringComparison.Ordinal)) return v;
            var n = $"urn:uuid:{Guid.NewGuid():D}";
            settings.Set(key, n);
            return n;
        }
    }

    /// <summary>Full browser sign-in. <paramref name="open"/> is called with the URL to show in the default browser.</summary>
    public async Task<ChatGPTCredentials> SignInAsync(Action<Uri> open, CancellationToken ct = default)
    {
        var reg = LoadRegistration();
        var (verifier, challenge) = ChatGPTOAuth.Pkce();
        var state = Convert.ToHexString(ChatGPTOAuth.RandomBytes(16)).ToLowerInvariant();
        var nonce = Convert.ToHexString(ChatGPTOAuth.RandomBytes(16)).ToLowerInvariant();
        using var listener = LoopbackListener.Start(state, allowAnyPort: reg is not null);
        var redirect = $"http://127.0.0.1:{listener.Port}{ChatGPTOAuth.CallbackPath}";
        open(ChatGPTOAuth.AuthorizeRequestUrl(reg?.ClientId, HostId, reg?.Email, redirect, state, nonce, challenge));
        var p = await listener.WaitForCallbackAsync(TimeSpan.FromSeconds(180), ct).ConfigureAwait(false);
        if (p.TryGetValue("error", out var err))
        {
            if (err == "access_denied") throw new LLMException("ChatGPT plan use wasn't allowed. Sign in again and choose “Allow” for “Use your ChatGPT plan”.");
            throw new LLMException($"ChatGPT sign-in failed: {p.GetValueOrDefault("error_description") ?? err}");
        }
        if (!p.TryGetValue("code", out var code)) throw new LLMException("ChatGPT sign-in returned no code.");
        var clientId = reg?.ClientId ?? p.GetValueOrDefault("client_id");
        if (clientId is null || clientId == ChatGPTOAuth.RegistrationClientId)
            throw new LLMException("ChatGPT didn't finish registering Pinpoint. Try signing in again.");
        var tok = await ChatGPTOAuth.PostFormAsync(ChatGPTOAuth.TokenUrl, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = code,
            ["code_verifier"] = verifier, ["redirect_uri"] = redirect, ["resource"] = ChatGPTOAuth.Resource,
        }, ct).ConfigureAwait(false);
        if (tok["access_token"]?.StringValue is not { } access || tok["refresh_token"]?.StringValue is not { } refresh ||
            tok["id_token"]?.StringValue is not { } idToken)
            throw new LLMException("ChatGPT sign-in returned no tokens.");
        var scopes = (tok["scope"]?.StringValue ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var claims = ChatGPTOAuth.JwtClaims(idToken);
        if (claims?["nonce"]?.StringValue != nonce) throw new LLMException("ChatGPT sign-in failed a security check (nonce). Try again.");
        if (!scopes.Contains(ChatGPTOAuth.PlanScope)) throw new LLMException("Signed in, but “Use your ChatGPT plan” wasn't allowed. Sign in again and allow it.");
        var creds = new ChatGPTCredentials
        {
            AccessToken = access, RefreshToken = refresh, ExpiresAt = DateTime.UtcNow.AddSeconds(tok["expires_in"]?.DoubleValue ?? 3600),
            ClientId = clientId, Subject = claims?["sub"]?.StringValue ?? "", Email = claims?["email"]?.StringValue, IdToken = idToken,
        };
        if (!SaveRegistration(new Registration(clientId, creds.Subject, creds.Email)) || !Save(creds))
        {
            Save(null);
            throw new LLMException("Signed in, but Pinpoint couldn't save the sign-in. Check that your user folder is writable and try again.");
        }
        return creds;
    }

    /// <summary>A valid access token, refreshing when it's within a minute of expiry.</summary>
    public async Task<string> AccessTokenAsync(CancellationToken ct = default)
    {
        var c = Credentials ?? throw new LLMException("Sign in with ChatGPT in Pinpoint Settings first.");
        if ((c.ExpiresAt - DateTime.UtcNow).TotalSeconds > 60) return c.AccessToken;
        Task<ChatGPTCredentials> task;
        lock (_lock) task = _refreshTask ??= RefreshAsync(c);
        try { return (await task.ConfigureAwait(false)).AccessToken; }
        finally { lock (_lock) if (ReferenceEquals(_refreshTask, task)) _refreshTask = null; }
    }

    private async Task<ChatGPTCredentials> RefreshAsync(ChatGPTCredentials c)
    {
        try
        {
            var tok = await ChatGPTOAuth.PostFormAsync(ChatGPTOAuth.TokenUrl, new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = c.ClientId, ["refresh_token"] = c.RefreshToken, ["resource"] = ChatGPTOAuth.Resource,
            }, CancellationToken.None).ConfigureAwait(false);
            var access = tok["access_token"]?.StringValue ?? throw new LLMException("ChatGPT token refresh returned no token.");
            var n = c with
            {
                AccessToken = access,
                RefreshToken = tok["refresh_token"]?.StringValue ?? c.RefreshToken,
                ExpiresAt = DateTime.UtcNow.AddSeconds(tok["expires_in"]?.DoubleValue ?? 3600),
                IdToken = tok["id_token"]?.StringValue ?? c.IdToken,
            };
            // The refreshed token still works for this session; only the next launch would need a new sign-in.
            if (!Save(n)) PinpointLog.Account.Error("couldn't save refreshed ChatGPT sign-in");
            return n;
        }
        catch (Exception e) when (e is LLMException or HttpRequestException or OperationCanceledException)
        {
            throw new LLMException($"Your ChatGPT sign-in expired. Sign in again in Settings. ({e.Message})");
        }
    }

    public async Task SignOutAsync()
    {
        if (Credentials is { } c)
        {
            try
            {
                await ChatGPTOAuth.PostFormAsync(ChatGPTOAuth.RevokeUrl, new Dictionary<string, string>
                {
                    ["token"] = c.RefreshToken, ["token_type_hint"] = "refresh_token", ["client_id"] = c.ClientId,
                }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception e) when (e is LLMException or HttpRequestException or OperationCanceledException)
            {
                PinpointLog.Account.Info($"revoke failed (signing out anyway): {e.Message}");
            }
        }
        Save(null);
    }

    /// <summary>Models available on the user's plan.</summary>
    public async Task<List<string>> ModelsAsync(CancellationToken ct = default)
    {
        var token = await AccessTokenAsync(ct).ConfigureAwait(false);
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{ChatGPTOAuth.ApiBase}/models");
        req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        var j = JsonValue.Parse(await SharedHttp.PerformAsync(SharedHttp.Client, req, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false));
        if (j["models"]?.ArrayValue is { } list)
            return list.Where(m => (m["visibility"]?.StringValue ?? "list") == "list").Select(m => m["slug"]?.StringValue).OfType<string>().ToList();
        return (j["data"]?.ArrayValue ?? []).Select(m => m["id"]?.StringValue).OfType<string>().Order(StringComparer.Ordinal).ToList();
    }

    private const string CacheKey = "chatgptModelCache";
    private const string CacheDateKey = "chatgptModelCacheDate";

    /// <summary>The plan's model list, cached for a day.</summary>
    public async Task<List<string>> CachedModelsAsync(bool refresh = false, CancellationToken ct = default)
    {
        if (!refresh && settings.Get(CacheKey)?.ArrayValue is { Count: > 0 } cached &&
            DateTime.TryParse(settings.GetString(CacheDateKey), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) &&
            (DateTime.UtcNow - at.ToUniversalTime()).TotalSeconds < 86_400)
            return cached.Select(v => v.StringValue).OfType<string>().ToList();
        var list = await ModelsAsync(ct).ConfigureAwait(false);
        settings.Set(CacheKey, JsonValue.Arr(list));
        settings.Set(CacheDateKey, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return list;
    }

    public async Task<string> AutoModelAsync(bool fast = false, ISet<string>? excluding = null, bool refresh = false, CancellationToken ct = default)
    {
        var list = (await CachedModelsAsync(refresh, ct).ConfigureAwait(false)).Where(m => excluding?.Contains(m) != true).ToList();
        return ModelPicker.Best(list, fast) ?? throw new LLMException("No suitable model found on your ChatGPT plan.");
    }
}

/// <summary>Minimal one-shot HTTP server on 127.0.0.1 that captures the OAuth redirect.</summary>
internal sealed class LoopbackListener : IDisposable
{
    private readonly TcpListener _listener;
    private readonly string _expectedState;
    private readonly TaskCompletionSource<Dictionary<string, string>> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _stop = new();
    public int Port { get; }

    private LoopbackListener(TcpListener listener, string expectedState)
    {
        _listener = listener;
        _expectedState = expectedState;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync();
    }

    public static LoopbackListener Start(string expectedState, bool allowAnyPort)
    {
        Exception last = new LLMException("Could not start the local sign-in listener.");
        foreach (var port in allowAnyPort ? new[] { ChatGPTOAuth.PreferredPort, 0 } : [ChatGPTOAuth.PreferredPort])
        {
            var l = new TcpListener(IPAddress.Loopback, port);
            try
            {
                // Stop another local process from binding the same port and receiving the sign-in code.
                l.ExclusiveAddressUse = true;
                l.Start();
                return new LoopbackListener(l, expectedState);
            }
            catch (SocketException e) { last = e; l.Stop(); }
        }
        throw new LLMException($"Port 1455 is busy (another app may have a sign-in open). Close it and try again. {last.Message}");
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            _ = HandleAsync(client);
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                cts.CancelAfter(TimeSpan.FromSeconds(10));
                var stream = client.GetStream();
                var buf = new byte[16384];
                int n = 0;
                while (n < buf.Length)
                {
                    int r = await stream.ReadAsync(buf.AsMemory(n), cts.Token).ConfigureAwait(false);
                    if (r == 0) break;
                    n += r;
                    if (buf.AsSpan(0, n).IndexOf("\r\n"u8) >= 0) break;
                }
                var (status, body) = Respond(Encoding.UTF8.GetString(buf, 0, n));
                var resp = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
                await stream.WriteAsync(Encoding.UTF8.GetBytes(resp), cts.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        }
    }

    internal (string Status, string Body) Respond(string request)
    {
        var line = request.Split("\r\n")[0];
        var parts = line.Split(' ');
        var target = parts.Length > 1 ? parts[1] : "/";
        int qi = target.IndexOf('?');
        var path = qi >= 0 ? target[..qi] : target;
        if (path != ChatGPTOAuth.CallbackPath) return ("404 Not Found", "Not found");
        var q = ParseQuery(qi >= 0 ? target[(qi + 1)..] : "");
        if (q.GetValueOrDefault("state") != _expectedState) return ("400 Bad Request", "State mismatch");
        _result.TrySetResult(q);
        return ("200 OK", "<html><body style='font:16px system-ui,\"Segoe UI\",sans-serif;text-align:center;padding-top:80px'><h1>You're signed in to Pinpoint.</h1><p>You can close this tab.</p></body></html>");
    }

    internal static Dictionary<string, string> ParseQuery(string query)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            var k = Uri.UnescapeDataString(eq >= 0 ? pair[..eq] : pair);
            d[k] = eq >= 0 ? Uri.UnescapeDataString(pair[(eq + 1)..]) : "";
        }
        return d;
    }

    public async Task<Dictionary<string, string>> WaitForCallbackAsync(TimeSpan timeout, CancellationToken ct)
    {
        var delay = Task.Delay(timeout, ct);
        var done = await Task.WhenAny(_result.Task, delay).ConfigureAwait(false);
        if (done == _result.Task) return await _result.Task.ConfigureAwait(false);
        if (ct.IsCancellationRequested) throw new LLMException("ChatGPT sign-in was cancelled.");
        throw new LLMException("Sign-in timed out. Try again.");
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}

/// <summary>Talks to the OpenAI Responses API with the ChatGPT-plan access token (streaming, tools in a namespace).</summary>
public sealed class ChatGPTPlanClient(string model, ChatGPTAccount? account = null) : ILLMClient
{
    public string Model { get; } = model;
    public ChatGPTAccount Account { get; } = account ?? ChatGPTAccount.Shared;
    public const string ToolNamespace = "pinpoint";

    internal static bool UsesLite(string m) => m.StartsWith("gpt-5.6-", StringComparison.Ordinal) || m.StartsWith("gpt-6-", StringComparison.Ordinal) ||
                                               m.StartsWith("gpt-6.", StringComparison.Ordinal);

    public static JsonValue MakeBody(string model, string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools)
    {
        var input = new List<JsonValue>();
        foreach (var m in messages)
        {
            var content = new List<JsonValue>();
            void Flush()
            {
                if (content.Count == 0) return;
                input.Add(JsonValue.Obj(("type", "message"), ("role", m.RoleName), ("content", JsonValue.Arr(content))));
                content = [];
            }
            foreach (var p in m.Parts)
            {
                switch (p)
                {
                    case ChatPart.Text t:
                        content.Add(JsonValue.Obj(("type", m.Role == ChatRole.User ? "input_text" : "output_text"), ("text", t.Value)));
                        break;
                    case ChatPart.Image i:
                        content.Add(JsonValue.Obj(("type", "input_image"), ("detail", "auto"), ("image_url", "data:image/png;base64," + Convert.ToBase64String(i.Png))));
                        break;
                    case ChatPart.ToolUse u:
                        Flush();
                        input.Add(JsonValue.Obj(("type", "function_call"), ("call_id", u.Id), ("name", u.Name), ("namespace", ToolNamespace),
                                                ("arguments", u.Input.ToJsonString())));
                        break;
                    case ChatPart.ToolResult r:
                        Flush();
                        input.Add(JsonValue.Obj(("type", "function_call_output"), ("call_id", r.Id), ("output", r.Content.Length == 0 ? "(empty)" : r.Content)));
                        break;
                }
            }
            Flush();
        }
        bool lite = UsesLite(model);
        var body = new List<(string, JsonValue)>
        {
            ("model", model), ("store", false), ("stream", true), ("instructions", system), ("input", JsonValue.Arr(input)),
            ("parallel_tool_calls", true), ("include", JsonValue.Arr("reasoning.encrypted_content")),
            ("reasoning", JsonValue.Obj(("effort", lite ? "low" : "none"), ("summary", "auto"))), ("prompt_cache_key", "pinpoint"),
        };
        if (lite) body.Add(("text", JsonValue.Obj(("verbosity", "low"))));
        if (tools.Count > 0)
        {
            body.Add(("tool_choice", "auto"));
            body.Add(("tools", JsonValue.Arr(JsonValue.Obj(
                ("type", "namespace"), ("name", ToolNamespace), ("description", "Pinpoint screenshot editing tools."),
                ("tools", JsonValue.Arr(tools.Select(t => JsonValue.Obj(("type", "function"), ("name", t.Name), ("description", t.Description),
                                                                         ("parameters", t.Parameters), ("strict", false)))))))));
        }
        return JsonValue.Obj([.. body]);
    }

    /// <summary>Folds Responses API stream events into a ChatResponse.</summary>
    public static ChatResponse Collect(IEnumerable<JsonValue> events)
    {
        var text = new StringBuilder();
        var calls = new List<(string Id, string Name, string Args)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddCall(JsonValue item)
        {
            if (item["type"]?.StringValue != "function_call") return;
            var id = item["call_id"]?.StringValue ?? item["id"]?.StringValue ?? Guid.NewGuid().ToString();
            if (!seen.Add(id)) return;
            var name = item["name"]?.StringValue ?? "";
            if (name.StartsWith(ToolNamespace + ".", StringComparison.Ordinal)) name = name[(ToolNamespace.Length + 1)..];
            calls.Add((id, name, item["arguments"]?.StringValue ?? "{}"));
        }
        string? completedText = null;
        foreach (var e in events)
        {
            switch (e["type"]?.StringValue)
            {
                case "response.output_text.delta": text.Append(e["delta"]?.StringValue ?? ""); break;
                case "response.output_item.done": if (e["item"] is { } item) AddCall(item); break;
                case "response.completed" or "response.done" or "response.incomplete":
                    var t = new StringBuilder();
                    foreach (var it in e["response"]?["output"]?.ArrayValue ?? [])
                    {
                        AddCall(it);
                        if (it["type"]?.StringValue == "message")
                            foreach (var c in it["content"]?.ArrayValue ?? [])
                                if (c["type"]?.StringValue == "output_text") t.Append(c["text"]?.StringValue ?? "");
                    }
                    if (t.Length > 0) completedText = t.ToString();
                    break;
                case "response.failed" or "error":
                    throw new LLMException(e["error"]?["message"]?.StringValue ?? e["response"]?["error"]?["message"]?.StringValue ??
                                           e["message"]?.StringValue ?? "ChatGPT request failed.");
            }
        }
        var final = text.Length == 0 && completedText is not null ? completedText : text.ToString();
        var parts = new List<ChatPart>();
        if (final.Length > 0) parts.Add(new ChatPart.Text(final));
        foreach (var (id, name, args) in calls) parts.Add(new ChatPart.ToolUse(id, name, JsonValue.TryParse(args) ?? JsonValue.Obj()));
        return new ChatResponse(parts, calls.Count == 0 ? "end_turn" : "tool_use");
    }

    public async Task<ChatResponse> SendAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools, int maxTokens,
                                              CancellationToken ct = default)
    {
        if (!ModelPicker.IsAuto(Model)) return await SendModelAsync(Model, system, messages, tools, ct).ConfigureAwait(false);
        // Auto: best model on the plan; if the plan refuses it, refresh the list and fall back to the next best.
        bool fast = Model.Trim().Equals(ModelPicker.AutoFast, StringComparison.OrdinalIgnoreCase);
        var tried = new HashSet<string>(StringComparer.Ordinal);
        Exception last = new LLMException("No model available.");
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var m = await Account.AutoModelAsync(fast, tried, attempt > 0, ct).ConfigureAwait(false);
            tried.Add(m);
            try { return await SendModelAsync(m, system, messages, tools, ct).ConfigureAwait(false); }
            catch (LLMException e) when (e.Message.Contains("HTTP 404", StringComparison.Ordinal) ||
                                         (e.Message.Contains("HTTP 400", StringComparison.Ordinal) && e.Message.Contains("model", StringComparison.OrdinalIgnoreCase)))
            {
                last = e;
            }
        }
        throw last;
    }

    private async Task<ChatResponse> SendModelAsync(string model, string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools,
                                                    CancellationToken ct)
    {
        var token = await Account.AccessTokenAsync(ct).ConfigureAwait(false);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{ChatGPTOAuth.ApiBase}/responses")
        {
            Content = SharedHttp.JsonContent(MakeBody(model, system, messages, tools)),
        };
        req.Headers.TryAddWithoutValidation("Accept", "text/event-stream");
        req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        req.Headers.TryAddWithoutValidation("User-Agent", $"Pinpoint/{typeof(ChatGPTPlanClient).Assembly.GetName().Version?.ToString(3) ?? "0"} (Windows)");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(300));
        try
        {
            using var resp = await SharedHttp.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            if (code is < 200 or >= 300)
            {
                var raw = new byte[8000];
                int n = 0, r;
                while (n < raw.Length && (r = await stream.ReadAsync(raw.AsMemory(n), cts.Token).ConfigureAwait(false)) > 0) n += r;
                var j = JsonValue.TryParse(raw.AsSpan(0, n));
                var msg = j?["error"]?["message"]?.StringValue ?? Encoding.UTF8.GetString(raw, 0, Math.Min(400, n));
                if (code == 404 && msg.Contains("does not exist", StringComparison.Ordinal))
                    msg = $"The model “{model}” isn't available on your ChatGPT plan. Pick another in Settings → Fetch models.";
                if (code == 429) msg = $"ChatGPT plan limit reached: {msg} (see chatgpt.com/settings/usage)";
                throw new LLMException($"ChatGPT HTTP {code}: {msg}");
            }
            var events = new List<JsonValue>();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (await reader.ReadLineAsync(cts.Token).ConfigureAwait(false) is { } line)
            {
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var payload = line[5..].Trim();
                if (payload.Length == 0 || payload == "[DONE]") continue;
                if (JsonValue.TryParse(payload) is { } ev) events.Add(ev);
            }
            return Collect(events);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LLMException("ChatGPT took too long to answer. Try again.");
        }
        catch (HttpRequestException e)
        {
            throw new LLMException($"Couldn't reach ChatGPT: {e.Message}");
        }
    }
}

/// <summary>Picks the best model for Pinpoint from a provider's list: needs vision, reliable tool use and reasonable speed.</summary>
public static class ModelPicker
{
    public const string Auto = "auto";
    public const string AutoFast = "auto-fast";

    public static bool IsAuto(string m)
    {
        var t = m.Trim().ToLowerInvariant();
        return t.Length == 0 || t == Auto || t == AutoFast || t.StartsWith("auto ", StringComparison.Ordinal);
    }

    private static readonly string[] Banned = ["audio", "realtime", "tts", "transcribe", "whisper", "embedding", "image", "dall", "search", "moderation",
                                               "oss", "instruct", "babbage", "davinci", "computer-use", "deep-research", "sora"];
    private static readonly Regex Gpt = new(@"gpt-(\d+)(?:\.(\d+))?(o)?", RegexOptions.CultureInvariant);
    private static readonly Regex OSeries = new(@"^o(\d+)", RegexOptions.CultureInvariant);
    private static readonly Regex Dated = new(@"\d{4}-\d{2}-\d{2}", RegexOptions.CultureInvariant);

    /// <summary>Higher is better; null = not suitable (audio, images-only, embeddings, ...).</summary>
    public static double? Score(string id, bool fast = false)
    {
        var s = id.ToLowerInvariant();
        if (Banned.Any(b => s.Contains(b, StringComparison.Ordinal))) return null;
        double b;
        var g = Gpt.Match(s);
        if (g.Success)
        {
            var nums = Regex.Split(g.Value[4..], @"\D+").Where(x => x.Length > 0).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToList();
            b = (nums.Count > 0 ? nums[0] : 0) * 100 + (nums.Count > 1 ? nums[1] * 10 : 0);
            if (g.Value.EndsWith('o')) b += 5;   // gpt-4o
        }
        else if (OSeries.Match(s) is { Success: true } o)
        {
            b = 300 + double.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture) * 10 - 60;   // o-series reasoning: capable but slow
        }
        else return null;
        if (s.Contains("pro", StringComparison.Ordinal)) b -= 40;           // very slow / heavy
        if (s.Contains("nano", StringComparison.Ordinal)) b -= fast ? 10 : 30;
        if (s.Contains("mini", StringComparison.Ordinal)) b += fast ? 15 : -9;
        if (s.Contains("codex", StringComparison.Ordinal)) b -= 15;         // tuned for code, not screenshots
        if (s.Contains("chat-latest", StringComparison.Ordinal) || s.Contains("preview", StringComparison.Ordinal)) b -= 4;
        if (Dated.IsMatch(s)) b -= 1;   // prefer the alias
        return b;
    }

    public static List<string> Ranked(IEnumerable<string> ids, bool fast = false) =>
        ids.Select(id => (id, score: Score(id, fast))).Where(x => x.score.HasValue)
           .OrderByDescending(x => x.score!.Value).ThenBy(x => x.id.Length).Select(x => x.id).ToList();

    public static string? Best(IEnumerable<string> ids, bool fast = false) => Ranked(ids, fast).FirstOrDefault();
}
