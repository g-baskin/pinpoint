using System.Globalization;

namespace Pinpoint.Core;

/// <summary>The editable state the agent works on. Applied to the editor as one undoable step when the run ends.</summary>
public sealed record AgentState(List<Annotation> Annotations, RectD? Crop, string Name, List<string> Tags, SizeD ImageSize)
{
    public AgentState Copy() => this with { Annotations = [.. Annotations], Tags = [.. Tags] };
}

/// <summary>
/// Executes agent tool calls against AgentState. Pure (no network), so it is unit-tested directly.
/// <c>Scale</c> maps original pixels to the pixels of the image the model saw (model = original × scale).
/// </summary>
public sealed class AgentToolbox
{
    public AgentState State { get; private set; }
    public Analysis Analysis { get; }
    public double Scale { get; }
    public Rgba Color { get; }

    public AgentToolbox(AgentState state, Analysis analysis, double scale = 1, Rgba? color = null)
    {
        State = state.Copy(); Analysis = analysis; Scale = scale; Color = color ?? Rgba.Red;
    }

    private double LineWidth => Annotation.DefaultLineWidth(State.ImageSize);
    private double FontSize => Annotation.DefaultFontSize(State.ImageSize);
    private RectD Bounds => RectD.FromSize(State.ImageSize);

    private double ToImage(double v) => v / Scale;
    private int ToModel(double v) => (int)Math.Round(v * Scale, MidpointRounding.AwayFromZero);
    internal string ModelRect(RectD r) => $"x={ToModel(r.MinX)} y={ToModel(r.MinY)} w={ToModel(r.Width)} h={ToModel(r.Height)}";

    private PointD Clamp(PointD p) => new(Math.Min(Math.Max(p.X, 0), State.ImageSize.Width), Math.Min(Math.Max(p.Y, 0), State.ImageSize.Height));

    private int NextStep => (State.Annotations.Where(a => a.Kind == AnnotationKind.Step)
        .Select(a => int.TryParse(a.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : (int?)null)
        .Max() ?? 0) + 1;

    private static readonly string KindsJson = JsonValue.Arr(RawEnum<SensitiveKind>.All.Select(k => JsonValue.Of(k.Raw()))).ToJsonString();

    public static readonly IReadOnlyList<ToolSpec> Tools =
    [
        new("add_annotation",
            "Add one markup item. Coordinates are pixels in the screenshot you were shown (origin top-left). Arrow: tail (x1,y1) to head (x2,y2). Box kinds (rectangle, ellipse, callout, highlight, blur, redact): opposite corners. Callout: speech bubble with text inside, its tail points down from the bottom-left. Text: top-left at (x1,y1). Step: numbered badge centred at (x1,y1); number is automatic unless text is given. Note: a numbered comment pin at (x1,y1) whose explanation goes in text (for handoffs).",
            JsonValue.Parse("""
                {"type":"object","properties":{
                  "kind":{"type":"string","enum":["arrow","line","rectangle","ellipse","text","callout","highlight","blur","redact","step","note"]},
                  "x1":{"type":"number"},"y1":{"type":"number"},"x2":{"type":"number"},"y2":{"type":"number"},
                  "text":{"type":"string","description":"Label for text, or number for step"},
                  "color":{"type":"string","description":"red, orange, yellow, green, blue, purple, black, white or #rrggbb"}},
                 "required":["kind","x1","y1"]}
                """)),
        new("mark_text",
            "Find on-screen text (from OCR) and mark every match. Best way to target buttons, labels and fields precisely. style: arrow points at it (optional label near the arrow tail), rectangle/ellipse outline it, highlight, blur or redact cover it, step puts a numbered badge beside it.",
            JsonValue.Parse("""
                {"type":"object","properties":{
                  "query":{"type":"string","description":"Text to find, e.g. 'Save'"},
                  "style":{"type":"string","enum":["arrow","rectangle","ellipse","highlight","blur","redact","step"]},
                  "label":{"type":"string"},"color":{"type":"string"},
                  "first_only":{"type":"boolean","description":"Only mark the first match"}},
                 "required":["query","style"]}
                """)),
        new("redact_sensitive",
            "Cover sensitive info detected on-device (emails, API keys/secrets, phone numbers, card numbers, IP addresses, SSNs, faces).",
            JsonValue.Parse("""
                {"type":"object","properties":{
                  "style":{"type":"string","enum":["blur","redact"]},
                  "kinds":{"type":"array","items":{"type":"string","enum":"__KINDS__"},"description":"Limit to these kinds; omit for all"}},
                 "required":["style"]}
                """.Replace("\"__KINDS__\"", KindsJson, StringComparison.Ordinal))),
        new("list_annotations", "List current markup with ids and positions.", JsonValue.Parse("""{"type":"object","properties":{}}""")),
        new("remove_annotations", "Remove markup by id, or everything with all=true.",
            JsonValue.Parse("""{"type":"object","properties":{"ids":{"type":"array","items":{"type":"string"}},"all":{"type":"boolean"}}}""")),
        new("crop", "Crop to a rectangle (pixels in the screenshot you saw). Use reset=true to remove the crop.",
            JsonValue.Parse("""{"type":"object","properties":{"x":{"type":"number"},"y":{"type":"number"},"width":{"type":"number"},"height":{"type":"number"},"reset":{"type":"boolean"}}}""")),
        new("set_name_and_tags", "Rename the capture and set its search tags.",
            JsonValue.Parse("""{"type":"object","properties":{"name":{"type":"string"},"tags":{"type":"array","items":{"type":"string"}}},"required":["name"]}""")),
    ];

    public (string Output, bool IsError) Execute(string name, JsonValue input)
    {
        switch (name)
        {
            case "add_annotation": return AddAnnotation(input);
            case "mark_text": return MarkText(input);
            case "redact_sensitive": return RedactSensitive(input);
            case "list_annotations": return (DescribeAnnotations(), false);
            case "remove_annotations":
                if (input["all"]?.BoolValue == true)
                {
                    int count = State.Annotations.Count;
                    State.Annotations.Clear();
                    return ($"Removed {count} items.", false);
                }
                var ids = (input["ids"]?.ArrayValue ?? []).Select(v => v.StringValue?.ToLowerInvariant()).OfType<string>().ToHashSet();
                int before = State.Annotations.Count;
                State.Annotations.RemoveAll(a => ids.Contains(ShortId(a.Id)) || ids.Contains(a.Id.ToString("D")));
                return ($"Removed {before - State.Annotations.Count} items.", false);
            case "crop":
                if (input["reset"]?.BoolValue == true) { State = State with { Crop = null }; return ("Crop removed.", false); }
                if (input["x"]?.DoubleValue is not { } x || input["y"]?.DoubleValue is not { } y ||
                    input["width"]?.DoubleValue is not { } w || input["height"]?.DoubleValue is not { } h || w <= 0 || h <= 0)
                    return ("crop needs x, y, width, height", true);
                var r = new RectD(ToImage(x), ToImage(y), ToImage(w), ToImage(h)).Intersect(Bounds);
                if (r.IsNull || r.Width < 4 || r.Height < 4) return ("Crop is outside the image.", true);
                State = State with { Crop = r.Integral };
                return ($"Cropped to {ModelRect(r)}.", false);
            case "set_name_and_tags":
                if (input["name"]?.StringValue is { Length: > 0 } n) State = State with { Name = n.Length > 80 ? n[..80] : n };
                if (input["tags"]?.ArrayValue is { } t)
                    State = State with { Tags = t.Select(v => v.StringValue?.ToLowerInvariant()).OfType<string>().Where(s => s.Length > 0).ToList() };
                return ($"Name: {State.Name}. Tags: {string.Join(", ", State.Tags)}.", false);
            default:
                return ($"Unknown tool {name}", true);
        }
    }

    private static string ShortId(Guid id) => id.ToString("D")[..6];

    public string DescribeAnnotations()
    {
        if (State.Annotations.Count == 0) return "No markup yet.";
        return string.Join("\n", State.Annotations.Select(a =>
        {
            var s = $"{ShortId(a.Id)} {a.Kind.Raw()} {ModelRect(a.Kind is AnnotationKind.Step or AnnotationKind.Text ? a.Bounds : a.Rect)}";
            if (!string.IsNullOrEmpty(a.Text)) s += $" \"{a.Text}\"";
            return s;
        }));
    }

    private (string, bool) AddAnnotation(JsonValue input)
    {
        if (RawEnum<AnnotationKind>.Parse(input["kind"]?.StringValue) is not { } kind) return ("Invalid kind", true);
        if (input["x1"]?.DoubleValue is not { } x1 || input["y1"]?.DoubleValue is not { } y1) return ("x1 and y1 are required", true);
        var p1 = Clamp(new PointD(ToImage(x1), ToImage(y1)));
        var p2 = p1;
        if (input["x2"]?.DoubleValue is { } x2 && input["y2"]?.DoubleValue is { } y2) p2 = Clamp(new PointD(ToImage(x2), ToImage(y2)));
        else if (kind is AnnotationKind.Arrow or AnnotationKind.Line || kind.IsBox()) return ($"{kind.Raw()} needs x2 and y2", true);
        var c = Rgba.Parse(input["color"]?.StringValue) ?? (kind == AnnotationKind.Redact ? Rgba.Black : Color);
        var text = input["text"]?.StringValue;
        if (kind == AnnotationKind.Step && string.IsNullOrEmpty(text)) text = NextStep.ToString(CultureInfo.InvariantCulture);
        if (kind is AnnotationKind.Text or AnnotationKind.Callout && string.IsNullOrEmpty(text)) return ($"{kind.Raw()} needs text", true);
        if (kind == AnnotationKind.Note && string.IsNullOrEmpty(text)) return ("note needs text", true);
        var a = new Annotation(kind, p1, p2, c, LineWidth, text, FontSize);
        if (kind == AnnotationKind.Note) { a.Note = text; a.Text = null; }
        State.Annotations.Add(a);
        return ($"Added {kind.Raw()} {ShortId(a.Id)}.", false);
    }

    private (string, bool) MarkText(JsonValue input)
    {
        if (input["query"]?.StringValue is not { } q || input["style"]?.StringValue is not { } style) return ("query and style required", true);
        var matches = Analyzer.Find(q, Analysis.Lines);
        if (matches.Count == 0)
        {
            var sample = string.Join(" | ", Analysis.Lines.Take(40).Select(l => l.Text));
            return ($"No on-screen text matches \"{q}\". Visible text includes: {sample}. Use add_annotation with coordinates instead.", true);
        }
        if (input["first_only"]?.BoolValue == true) matches = [matches[0]];
        var c = Rgba.Parse(input["color"]?.StringValue) ?? Color;
        double pad = Math.Max(4, LineWidth * 1.5);
        int added = 0;
        foreach (var m in matches)
        {
            var r = m.Rect.Inset(-pad, -pad).Intersect(Bounds);
            if (r.IsNull) r = m.Rect;
            switch (style)
            {
                case "arrow":
                    double len = Math.Max(80, Math.Min(State.ImageSize.Width, State.ImageSize.Height) * 0.12);
                    // Come in from whichever side has room, aiming at the near edge.
                    bool fromLeft = r.MinX > len + 10, fromTop = r.MinY > len * 0.6 + 10;
                    var head = new PointD(fromLeft ? r.MinX - 4 : r.MaxX + 4, fromTop ? r.MinY - 2 : r.MaxY + 2);
                    var tail = Clamp(new PointD(head.X + (fromLeft ? -len : len), head.Y + (fromTop ? -len * 0.6 : len * 0.6)));
                    State.Annotations.Add(new Annotation(AnnotationKind.Arrow, tail, head, c, LineWidth, fontSize: FontSize));
                    if (input["label"]?.StringValue is { Length: > 0 } label)
                    {
                        var t = new Annotation(AnnotationKind.Text, PointD.Zero, PointD.Zero, c, LineWidth, label, FontSize);
                        var s = t.TextSize;
                        double tx = fromLeft ? tail.X - s.Width - 6 : tail.X + 6, ty = fromTop ? tail.Y - s.Height - 2 : tail.Y + 2;
                        t.Start = Clamp(new PointD(Math.Max(0, tx), Math.Max(0, ty)));
                        t.End = t.Start;
                        State.Annotations.Add(t);
                    }
                    break;
                case "step":
                    double rad = FontSize * 0.8;
                    var centre = Clamp(new PointD(r.MinX - rad - 4 >= 0 ? r.MinX - rad - 4 : r.MaxX + rad + 4, r.MidY));
                    State.Annotations.Add(new Annotation(AnnotationKind.Step, centre, centre, c, LineWidth,
                                                         input["label"]?.StringValue ?? NextStep.ToString(CultureInfo.InvariantCulture), FontSize));
                    break;
                case "rectangle" or "ellipse" or "highlight" or "blur" or "redact":
                    var kind = RawEnum<AnnotationKind>.Parse(style)!.Value;
                    var box = style == "ellipse" ? r.Inset(-r.Width * 0.1, -r.Height * 0.25).Intersect(Bounds) : r;
                    var color = kind == AnnotationKind.Redact ? Rgba.Black : kind == AnnotationKind.Highlight && input["color"] is null ? Rgba.Yellow : c;
                    State.Annotations.Add(new Annotation(kind, box.Origin, new PointD(box.MaxX, box.MaxY), color, LineWidth, fontSize: FontSize));
                    break;
                default:
                    return ($"Unknown style {style}", true);
            }
            added++;
        }
        return ($"Marked {added} match(es) for \"{q}\": " + string.Join("; ", matches.Select(m => $"\"{m.Text}\" at {ModelRect(m.Rect)}")), false);
    }

    private (string, bool) RedactSensitive(JsonValue input)
    {
        var style = input["style"]?.StringValue == "redact" ? AnnotationKind.Redact : AnnotationKind.Blur;
        var kinds = input["kinds"]?.ArrayValue?.Select(v => RawEnum<SensitiveKind>.Parse(v.StringValue)).OfType<SensitiveKind>().ToHashSet();
        var regions = Analysis.Sensitive.Where(s => kinds?.Contains(s.Kind) ?? true).ToList();
        if (regions.Count == 0)
            return ("Nothing sensitive was detected on-device. If you can see something, cover it with add_annotation (blur/redact).", false);
        State.Annotations.AddRange(Analyzer.Redactions(regions, style, State.ImageSize));
        var counts = regions.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key.Label()}").Order(StringComparer.Ordinal);
        return ("Covered " + string.Join(", ", counts) + ".", false);
    }
}

/// <summary>Tool-using agent loop: shows the model the screenshot and OCR, lets it call tools, returns the edited state.</summary>
public sealed class EditAgent(ILLMClient client, int maxSteps = 12)
{
    public ILLMClient Client { get; } = client;
    public int MaxSteps { get; } = maxSteps;

    public async Task<(AgentState State, string Reply)> RunAsync(string instruction, PixelImage image, Analysis analysis, AgentState state,
                                                                 Rgba? color = null, Action<string>? onEvent = null, CancellationToken ct = default)
    {
        var sent = ImageFiles.ForModel(image);
        var box = new AgentToolbox(state, analysis, sent.Scale, color);
        var ocr = string.Join("\n", analysis.Lines.Take(250).Select(l => $"- \"{l.Text}\" at {box.ModelRect(l.Rect)}"));
        var sens = analysis.Sensitive.Count == 0 ? "none"
            : string.Join(", ", analysis.Sensitive.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key.Label()}").Order(StringComparer.Ordinal));
        var system = $"""
            You are the editing agent inside Pinpoint, a Windows screenshot tool. You edit the user's screenshot only by calling tools.
            The screenshot is {(int)sent.Size.Width}x{(int)sent.Size.Height} pixels; all coordinates are in that space, origin top-left.
            Prefer mark_text to target visible text (buttons, menu items, fields) because it uses exact OCR boxes.
            For privacy requests use redact_sensitive first, then add_annotation for anything it missed.
            Keep markup clean and minimal. When finished, reply with one or two short sentences saying what you did, without calling tools.
            """;
        var context = $"""
            Text found on screen (OCR):
            {(ocr.Length == 0 ? "(none)" : ocr)}

            Sensitive items detected on-device: {sens}
            Current markup:
            {box.DescribeAnnotations()}
            Capture name: {state.Name}

            Request: {instruction}
            """;
        var messages = new List<ChatMessage> { new(ChatRole.User, [new ChatPart.Image(sent.Data), new ChatPart.Text(context)]) };
        for (int i = 0; i < MaxSteps; i++)
        {
            ct.ThrowIfCancellationRequested();
            var resp = await Client.SendAsync(system, messages, AgentToolbox.Tools, 2048, ct).ConfigureAwait(false);
            messages.Add(new ChatMessage(ChatRole.Assistant, resp.Parts));
            var calls = resp.ToolCalls;
            if (calls.Count == 0) return (box.State, resp.Text.Length == 0 ? "Done." : resp.Text);
            var results = new List<ChatPart>();
            foreach (var call in calls)
            {
                var (output, isError) = box.Execute(call.Name, call.Input);
                onEvent?.Invoke($"{call.Name}: {output}");
                results.Add(new ChatPart.ToolResult(call.Id, output, isError));
            }
            messages.Add(new ChatMessage(ChatRole.User, results));
        }
        return (box.State, $"Stopped after {MaxSteps} steps.");
    }
}
