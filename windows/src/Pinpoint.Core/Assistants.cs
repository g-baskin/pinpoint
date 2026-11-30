using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pinpoint.Core;

/// <summary>One-shot AI helpers built on any ILLMClient.</summary>
public sealed class Assistants(ILLMClient client)
{
    public ILLMClient Client { get; } = client;

    private const string ImageToken = "{{image N}}";

    private static string Prefix(string s, int n) => s.Length > n ? s[..n] : s;

    public Task<string> SummarizeAsync(PixelImage image, string ocrText, CancellationToken ct = default) =>
        Client.AskAsync("You summarise screenshots. Be concise and factual.",
            $"Summarise what this screenshot shows in 2-4 sentences, then list any key facts, numbers or action items as short bullets.\n\nOCR text:\n{Prefix(ocrText, 6000)}",
            [ImageFiles.ForModel(image, 1280).Data], 800, ct);

    public async Task<(string Name, List<string> Tags)> NameAndTagsAsync(PixelImage image, string ocrText, string? app, CancellationToken ct = default)
    {
        var text = await Client.AskAsync("You label screenshots for a searchable library. Reply with JSON only.", $$"""
            Give this screenshot a short descriptive file name (3-7 words, no extension, no dates) and 3-6 lowercase search tags.
            Never put secrets, emails or personal data in the name or tags.
            App: {{app ?? "unknown"}}
            OCR text: {{Prefix(ocrText, 2000)}}
            Reply exactly as {"name": "...", "tags": ["...", "..."]}
            """, [ImageFiles.ForModel(image, 1024).Data], 200, ct).ConfigureAwait(false);
        var j = JsonValue.ExtractObject(text);
        if (j?["name"]?.StringValue is not { Length: > 0 } name) throw new LLMException("The model didn't return a name");
        var tags = (j["tags"]?.ArrayValue ?? []).Select(t => t.StringValue?.ToLowerInvariant().Trim()).OfType<string>().Where(t => t.Length > 0);
        return (Prefix(name, 80), tags.Take(8).ToList());
    }

    /// <summary>Writes a step-by-step guide. The model places {{image N}} where screenshot N belongs.</summary>
    public Task<string> WriteGuideAsync(IReadOnlyList<GuideStep> steps, string? title, CancellationToken ct = default)
    {
        var imgs = steps.Select(s => ImageFiles.ForModel(s.Image, 1024).Data).ToList();
        var listing = string.Join("\n\n", steps.Select((s, i) => $"Screenshot {i + 1}: {s.Name}\nOCR: {Prefix(s.OcrText, 800)}"));
        return Client.AskAsync("You write clear, friendly step-by-step how-to guides from ordered screenshots. Output Markdown only.", $$"""
            Write a how-to guide from these {{steps.Count}} screenshots, in order{{(title is null ? "" : $", titled \"{title}\"")}}.
            Start with a "# " title and one sentence of intro. Then one "## Step N: ..." section per screenshot with 1-3 sentences of
            instructions in the imperative, mentioning exact button and menu names you can see. Put the line {{ImageToken}} on its own
            line in step N where screenshot N belongs. End with a short "## Tips" section only if genuinely useful.

            {{listing}}
            """, imgs, 3000, ct);
    }
}

public sealed record GuideStep(PixelImage Image, string Name, string OcrText);

public static class GuideBuilder
{
    /// <summary>Offline guide: one section per screenshot.</summary>
    public static string FallbackMarkdown(IReadOnlyList<GuideStep> steps, string title)
    {
        var md = new StringBuilder($"# {title}\n\n");
        for (int i = 0; i < steps.Count; i++) md.Append($"## Step {i + 1}: {steps[i].Name}\n\n{{{{image {i + 1}}}}}\n\n");
        return md.ToString();
    }

    /// <summary>Writes guide.md, guide.html and images\ into a new folder under <paramref name="parent"/>. Returns the folder.</summary>
    public static string Write(string markdown, IReadOnlyList<GuideStep> steps, string title, string parent)
    {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture);
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars().Concat("/:\\?%*|\"<>"));
        var safe = new string(title.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');
        if (safe.Length > 60) safe = safe[..60];
        var folder = Path.Combine(parent, $"{safe} {stamp}");
        Directory.CreateDirectory(Path.Combine(folder, "images"));
        for (int i = 0; i < steps.Count; i++) ImageFiles.Write(steps[i].Image, Path.Combine(folder, "images", $"step-{i + 1}.png"));
        var md = markdown;
        var used = new HashSet<int>();
        for (int i = 1; i <= steps.Count; i++)
        {
            var token = $"{{{{image {i}}}}}";
            if (md.Contains(token, StringComparison.Ordinal)) used.Add(i);
            md = md.Replace(token, $"![Step {i}](images/step-{i}.png)", StringComparison.Ordinal);
        }
        // Append any screenshot the model forgot to place.
        for (int i = 1; i <= steps.Count; i++)
            if (!used.Contains(i)) md += $"\n\n![Step {i}](images/step-{i}.png)\n";
        AtomicFile.WriteAllText(Path.Combine(folder, "guide.md"), md);
        var html = $$"""
            <!doctype html><html><head><meta charset="utf-8"><title>{{Markdown.Escape(title)}}</title>
            <style>body{font:16px/1.6 system-ui,"Segoe UI",sans-serif;max-width:860px;margin:40px auto;padding:0 20px;color:#1d1d1f}
            img{max-width:100%;border-radius:10px;box-shadow:0 4px 18px rgba(0,0,0,.15);margin:8px 0 20px}
            h1{font-size:2em}h2{margin-top:1.8em}code{background:#f2f2f5;padding:2px 5px;border-radius:4px}</style></head>
            <body>{{Markdown.ToHtml(md)}}</body></html>
            """;
        AtomicFile.WriteAllText(Path.Combine(folder, "guide.html"), html);
        return folder;
    }
}

/// <summary>Tiny Markdown to HTML converter covering what guides use: headings, paragraphs, lists, images, bold, italics, code.</summary>
public static class Markdown
{
    public static string Escape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    // Guide text comes from the model, so links may only be http(s), mailto or a plain relative path (no scheme at all).
    private const string Url = @"((?:https?://|mailto:)[^)\s]+|[A-Za-z0-9_./#-][^)\s:]*)";
    private static readonly Regex ControlChars = new(@"[\x00-\x1F\x7F]", RegexOptions.CultureInvariant);

    private static readonly (Regex, string)[] Rules =
    [
        (new Regex(@"!\[([^\]]*)\]\(" + Url + @"\)", RegexOptions.CultureInvariant), "<img alt=\"$1\" src=\"$2\">"),
        (new Regex(@"\[([^\]]+)\]\(" + Url + @"\)", RegexOptions.CultureInvariant), "<a href=\"$2\">$1</a>"),
        (new Regex(@"\*\*([^*]+)\*\*", RegexOptions.CultureInvariant), "<strong>$1</strong>"),
        (new Regex(@"(?<![*\w])\*([^*]+)\*(?![*\w])", RegexOptions.CultureInvariant), "<em>$1</em>"),
        (new Regex("`([^`]+)`", RegexOptions.CultureInvariant), "<code>$1</code>"),
    ];

    private static readonly Regex Heading = new(@"^#{1,6} ", RegexOptions.CultureInvariant);
    private static readonly Regex Bullet = new(@"^[-*] ", RegexOptions.CultureInvariant);
    private static readonly Regex Numbered = new(@"^\d+[.)] ", RegexOptions.CultureInvariant);

    internal static string Inline(string s)
    {
        // Browsers ignore control characters in URLs, which would let "\x01javascript:" slip past the scheme check.
        var t = Escape(ControlChars.Replace(s, ""));
        foreach (var (re, rep) in Rules) t = re.Replace(t, rep);
        return t;
    }

    public static string ToHtml(string md)
    {
        var o = new List<string>();
        var para = new List<string>();
        string? list = null;
        void FlushPara() { if (para.Count > 0) { o.Add("<p>" + Inline(string.Join(" ", para)) + "</p>"); para.Clear(); } }
        void CloseList() { if (list is not null) { o.Add($"</{list}>"); list = null; } }
        foreach (var raw in md.Split('\n'))
        {
            var line = raw.Trim(' ', '\t', '\r');
            if (line.Length == 0) { FlushPara(); CloseList(); continue; }
            Match m;
            if ((m = Heading.Match(line)).Success)
            {
                FlushPara(); CloseList();
                int level = m.Value.Count(c => c == '#');
                o.Add($"<h{level}>" + Inline(line[m.Length..]) + $"</h{level}>");
            }
            else if ((m = Bullet.Match(line)).Success)
            {
                FlushPara();
                if (list != "ul") { CloseList(); o.Add("<ul>"); list = "ul"; }
                o.Add("<li>" + Inline(line[m.Length..]) + "</li>");
            }
            else if ((m = Numbered.Match(line)).Success)
            {
                FlushPara();
                if (list != "ol") { CloseList(); o.Add("<ol>"); list = "ol"; }
                o.Add("<li>" + Inline(line[m.Length..]) + "</li>");
            }
            else { CloseList(); para.Add(line); }
        }
        FlushPara(); CloseList();
        return string.Join("\n", o);
    }
}
