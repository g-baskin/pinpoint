using System.Diagnostics;
using System.Text;

namespace Pinpoint.Core;

/// <summary>
/// Uses the user's ChatGPT subscription through OpenAI's Codex CLI (`codex exec`), signed in with "Sign in with ChatGPT".
/// Codex has no tool-calling API for us, so tools are offered through a JSON output schema:
/// the model returns {"reply": "...", "tool_calls": [{"name": "...", "arguments_json": "{...}"}]}.
/// </summary>
public sealed class CodexClient(string executable, string model) : ILLMClient
{
    public string Executable { get; } = executable;
    public string Model { get; } = model;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(240);

    public static readonly IReadOnlyList<string> SuggestedModels = ["(Codex default)", "gpt-5.6-sol", "gpt-5.5", "gpt-5", "gpt-5-mini"];

    /// <summary>Finds `codex`: an explicit path, else common install locations and PATH.</summary>
    public static string? Locate(string explicitPath = "")
    {
        var trimmed = explicitPath.Trim();
        if (trimmed.Length > 0)
        {
            var p = ExpandPath(trimmed);
            return IsRunnable(p) ? p : null;
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            candidates.AddRange([
                Path.Combine(appData, "npm", "codex.cmd"), Path.Combine(appData, "npm", "codex.exe"),
                Path.Combine(home, ".bun", "bin", "codex.exe"), Path.Combine(home, "scoop", "shims", "codex.exe"),
                Path.Combine(home, "scoop", "shims", "codex.cmd"), Path.Combine(local, "pnpm", "codex.cmd"),
                Path.Combine(local, "Volta", "bin", "codex.exe"), Path.Combine(home, ".cargo", "bin", "codex.exe"),
            ]);
        }
        else
        {
            candidates.AddRange([
                $"{home}/.bun/bin/codex", "/opt/homebrew/bin/codex", "/usr/local/bin/codex", $"{home}/.npm-global/bin/codex",
                $"{home}/.local/bin/codex", $"{home}/.volta/bin/codex", $"{home}/.cargo/bin/codex",
            ]);
        }
        if (candidates.FirstOrDefault(IsRunnable) is { } hit) return hit;

        var exts = OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd", ".bat" } : [""];
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var ext in exts)
            {
                var p = Path.Combine(dir.Trim('"'), "codex" + ext);
                if (IsRunnable(p)) return p;
            }

        // nvm installs: %APPDATA%\nvm\<v>\codex.cmd on Windows, ~/.nvm/versions/node/<v>/bin/codex elsewhere.
        var nvm = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "nvm")
            : Path.Combine(home, ".nvm", "versions", "node");
        if (Directory.Exists(nvm))
            foreach (var v in Directory.GetDirectories(nvm).OrderByDescending(d => d, StringComparer.Ordinal))
            {
                var p = OperatingSystem.IsWindows() ? Path.Combine(v, "codex.cmd") : Path.Combine(v, "bin", "codex");
                if (IsRunnable(p)) return p;
            }
        return null;
    }

    private static string ExpandPath(string p)
    {
        p = Environment.ExpandEnvironmentVariables(p);
        if (p.StartsWith('~')) p = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + p[1..];
        return p;
    }

    private static bool IsRunnable(string path)
    {
        if (!File.Exists(path)) return false;
        if (OperatingSystem.IsWindows()) return true;
        return (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
    }

    internal static readonly JsonValue Schema = JsonValue.Parse("""
        {"type":"object","additionalProperties":false,"required":["reply","tool_calls"],
         "properties":{"reply":{"type":"string"},
           "tool_calls":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["name","arguments_json"],
             "properties":{"name":{"type":"string"},"arguments_json":{"type":"string"}}}}}}
        """);

    /// <summary>Flattens the conversation into one prompt (Codex runs are stateless here).</summary>
    public static string BuildPrompt(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools)
    {
        var o = new StringBuilder("You are answering inside the Pinpoint screenshot app. Do not run shell commands or edit files; just answer.\n\n");
        if (system.Length > 0) o.Append($"## Instructions\n{system}\n\n");
        if (tools.Count > 0)
        {
            o.Append("## Tools\nYou act by returning tool calls in the JSON output: tool_calls is a list of {name, arguments_json} where arguments_json is a JSON object encoded as a string. Call every tool you need in ONE response when possible. When you are finished, return an empty tool_calls list and put a short summary in reply.\n");
            foreach (var t in tools) o.Append($"- {t.Name}: {t.Description}\n  parameters: {t.Parameters.ToJsonString()}\n");
            o.Append('\n');
        }
        o.Append("## Conversation\n");
        int imageNo = 0;
        foreach (var m in messages)
        {
            var who = m.Role == ChatRole.User ? "USER" : "ASSISTANT";
            foreach (var p in m.Parts)
            {
                switch (p)
                {
                    case ChatPart.Text t: o.Append($"{who}: {t.Value}\n"); break;
                    case ChatPart.Image: imageNo++; o.Append($"{who}: [attached image {imageNo}]\n"); break;
                    case ChatPart.ToolUse u: o.Append($"ASSISTANT called {u.Name} {u.Input.ToJsonString()}\n"); break;
                    case ChatPart.ToolResult r: o.Append($"TOOL {(r.IsError ? "ERROR" : "RESULT")}: {r.Content}\n"); break;
                }
            }
        }
        return o.ToString();
    }

    /// <summary>Turns Codex's final message into a ChatResponse.</summary>
    public static ChatResponse Parse(string text, bool expectTools)
    {
        if (!expectTools) return new ChatResponse([new ChatPart.Text(text.Trim())], "end_turn");
        var j = JsonValue.TryParse(text) ?? JsonValue.ExtractObject(text);
        if (j is null) return new ChatResponse([new ChatPart.Text(text)], "end_turn");
        var parts = new List<ChatPart>();
        if (j["reply"]?.StringValue is { Length: > 0 } r) parts.Add(new ChatPart.Text(r));
        int i = 0;
        foreach (var c in j["tool_calls"]?.ArrayValue ?? [])
        {
            int idx = i++;
            if (c["name"]?.StringValue is not { Length: > 0 } name) continue;
            var args = (c["arguments_json"]?.StringValue is { } s ? JsonValue.TryParse(s) : null) ?? c["arguments"] ?? JsonValue.Obj();
            parts.Add(new ChatPart.ToolUse($"codex-{idx}-{Guid.NewGuid().ToString("N")[..6]}", name, args));
        }
        return new ChatResponse(parts, parts.Any(p => p is ChatPart.ToolUse) ? "tool_use" : "end_turn");
    }

    private static readonly System.Text.RegularExpressions.Regex SafeModel = new(@"^[A-Za-z0-9._:/-]*$");

    /// <summary>Windows runs .cmd/.bat files through cmd.exe, which treats these characters as commands, so they must never reach it.</summary>
    internal static string? UnsafeForBatch(string executable, IEnumerable<string> args)
    {
        var ext = Path.GetExtension(executable).ToLowerInvariant();
        if (ext is not (".cmd" or ".bat")) return null;
        return args.FirstOrDefault(a => a.IndexOfAny(['"', '&', '|', '<', '>', '^', '%', '!', '\n', '\r']) >= 0);
    }

    public async Task<ChatResponse> SendAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolSpec> tools, int maxTokens,
                                              CancellationToken ct = default)
    {
        if (!Model.StartsWith('(') && !SafeModel.IsMatch(Model))
            throw new LLMException($"“{Model}” isn't a valid Codex model name. Use letters, numbers, dots, dashes, colons or slashes.");
        var dir = Path.Combine(Path.GetTempPath(), $"pinpoint-codex-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var outFile = Path.Combine(dir, "out.txt");
            var args = new List<string> { "exec", "--skip-git-repo-check", "--ephemeral", "-s", "read-only", "-C", dir,
                                          "-c", "model_reasoning_effort=low", "-o", outFile };
            if (Model.Length > 0 && !Model.StartsWith('(')) args.AddRange(["-m", Model]);
            int n = 0;
            foreach (var img in messages.SelectMany(m => m.Parts).OfType<ChatPart.Image>())
            {
                var path = Path.Combine(dir, $"image-{++n}.png");
                await File.WriteAllBytesAsync(path, img.Png, ct).ConfigureAwait(false);
                args.AddRange(["-i", path]);
            }
            if (tools.Count > 0)
            {
                var schemaPath = Path.Combine(dir, "schema.json");
                await File.WriteAllBytesAsync(schemaPath, Schema.ToBytes(), ct).ConfigureAwait(false);
                args.AddRange(["--output-schema", schemaPath]);
            }
            args.Add("-");   // prompt from stdin
            var (status, stderr) = await RunAsync(args, BuildPrompt(system, messages, tools), dir, ct).ConfigureAwait(false);
            var output = File.Exists(outFile) ? await File.ReadAllTextAsync(outFile, ct).ConfigureAwait(false) : "";
            if (status != 0 || output.Trim().Length == 0)
            {
                var tail = string.Join("\n", stderr.Split('\n').TakeLast(6)).Trim();
                if (tail.Contains("login", StringComparison.OrdinalIgnoreCase) || tail.Contains("auth", StringComparison.OrdinalIgnoreCase))
                    throw new LLMException($"Codex isn't signed in. Open a terminal, run `codex login` and choose “Sign in with ChatGPT”.\n{tail}");
                throw new LLMException($"Codex failed (exit {status}): {(tail.Length == 0 ? "no output" : tail)}");
            }
            return Parse(output, tools.Count > 0);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private async Task<(int Status, string Stderr)> RunAsync(List<string> args, string stdin, string cwd, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Executable)
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (UnsafeForBatch(Executable, args) is { } bad)
            throw new LLMException($"Codex can't be started safely because a path contains special characters ({bad}). Set the Codex path in Settings to codex.exe instead of the codex.cmd shim.");
        foreach (var a in args) psi.ArgumentList.Add(a);
        // codex is often a Node/Bun script: make sure its interpreter is reachable from an app started outside a terminal.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var extra = new List<string> { Path.GetDirectoryName(Executable) ?? "" };
        if (OperatingSystem.IsWindows())
        {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            extra.AddRange([Path.Combine(pf, "nodejs"), Path.Combine(home, ".bun", "bin")]);
        }
        else extra.AddRange([$"{home}/.bun/bin", "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin"]);
        psi.Environment["PATH"] = string.Join(Path.PathSeparator, extra.Append(Environment.GetEnvironmentVariable("PATH") ?? ""));

        using var p = new Process { StartInfo = psi };
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (err) if (err.Length < 200_000) err.AppendLine(e.Data); };
        p.OutputDataReceived += (_, _) => { };
        try { p.Start(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new LLMException($"Couldn't start Codex: {e.Message}");
        }
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        await p.StandardInput.WriteAsync(stdin).ConfigureAwait(false);
        p.StandardInput.Close();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            throw new LLMException($"Codex took longer than {(int)Timeout.TotalSeconds} seconds and was stopped.");
        }
        lock (err) return (p.ExitCode, err.ToString());
    }
}
