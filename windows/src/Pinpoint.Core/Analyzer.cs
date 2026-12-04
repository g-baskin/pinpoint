namespace Pinpoint.Core;

public sealed record OcrLine(string Text, RectD Rect);

public sealed record Analysis(IReadOnlyList<OcrLine> Lines, IReadOnlyList<SensitiveRegion> Sensitive)
{
    public static readonly Analysis Empty = new([], []);
    public string FullText => string.Join("\n", Lines.Select(l => l.Text));
}

public sealed record OcrWord(string Text, RectD Rect);

/// <summary>One recognised line from the platform's OCR, with per-word boxes in image pixels (top-left origin).</summary>
public sealed record RecognizedLine(string Text, RectD Rect, IReadOnlyList<OcrWord> Words);

/// <summary>On-device text recognition and face detection. On Windows this is Windows.Media.Ocr and FaceDetector.</summary>
public interface IVisionEngine
{
    bool FaceDetectionAvailable { get; }
    IReadOnlyList<RecognizedLine> RecognizeText(PixelImage image);
    IReadOnlyList<RectD> DetectFaces(PixelImage image);
}

/// <summary>On-device analysis: text, sensitive-text boxes and faces. No network.</summary>
public static class Analyzer
{
    public static Analysis Analyze(IVisionEngine engine, PixelImage image, bool faces = true, IReadOnlyList<string>? customTerms = null) =>
        AnalyzeStrips(engine, image, faces, customTerms, keepOverlap: false);

    public static Analysis AnalyzeForPublication(IVisionEngine engine, PixelImage image, IReadOnlyList<string> customTerms)
    {
        if (!engine.FaceDetectionAvailable) throw new InvalidOperationException("Face detection is unavailable");
        return AnalyzeStrips(engine, image, faces: true, customTerms, keepOverlap: true);
    }

    private static Analysis AnalyzeStrips(IVisionEngine engine, PixelImage image, bool faces, IReadOnlyList<string>? customTerms, bool keepOverlap)
    {
        // Reading tall captures in strips keeps small text at a usable resolution.
        int w = image.Width, h = image.Height;
        int strip = Math.Max(1200, w * 3 / 2), overlap = 200;
        if (h <= strip + overlap) return AnalyzeWhole(engine, image, faces, customTerms);
        var lines = new List<OcrLine>();
        var sensitive = new List<SensitiveRegion>();
        for (int top = 0; top < h;)
        {
            int bottom = Math.Min(h, top + strip);
            var piece = image.Crop(new RectD(0, top, w, bottom - top));
            if (piece is null && !keepOverlap) break;
            if (piece is null) throw new InvalidOperationException("Could not read the entire image for text recognition");
            var a = AnalyzeWhole(engine, piece, faces, customTerms);
            double ownLo = top == 0 ? 0 : top + overlap / 2, ownHi = bottom == h ? h : bottom - overlap / 2;
            bool Own(RectD r) => r.MidY >= ownLo && r.MidY < ownHi;
            // For publication, keep both strips' detections: either scan may see a match the other missed.
            lines.AddRange(a.Lines.Select(l => l with { Rect = l.Rect.Offset(0, top) }).Where(l => keepOverlap || Own(l.Rect)));
            sensitive.AddRange(a.Sensitive.Select(s => s with { Rect = s.Rect.Offset(0, top) }).Where(s => keepOverlap || Own(s.Rect)));
            if (bottom == h) break;
            top = bottom - overlap;
        }
        return new Analysis(lines, sensitive);
    }

    private static Analysis AnalyzeWhole(IVisionEngine engine, PixelImage image, bool faces, IReadOnlyList<string>? customTerms)
    {
        double H = image.Height;
        var raw = engine.RecognizeText(image).ToList();
        // Reading order: top to bottom, then left to right.
        raw.Sort((a, b) =>
        {
            if (Math.Abs(a.Rect.MinY - b.Rect.MinY) > 0.01 * H) return a.Rect.MinY.CompareTo(b.Rect.MinY);
            return a.Rect.MinX.CompareTo(b.Rect.MinX);
        });
        var lines = new List<OcrLine>();
        var sensitive = new List<SensitiveRegion>();
        foreach (var line in raw)
        {
            lines.Add(new OcrLine(line.Text, line.Rect));
            foreach (var m in SensitiveDetector.FindMatches(line.Text, customTerms))
                sensitive.Add(new SensitiveRegion(m.Kind, m.Value, BoxFor(line, m.Start, m.End)));
        }
        if (faces)
        {
            foreach (var f in engine.DetectFaces(image))
                sensitive.Add(new SensitiveRegion(SensitiveKind.Face, null, f.Inset(-0.15 * f.Width, -0.2 * f.Height)));
        }
        return new Analysis(lines, sensitive);
    }

    /// <summary>The box covering just the words of a match (so "Email: a@b.co" blurs the address, not the label).</summary>
    internal static RectD BoxFor(RecognizedLine line, int start, int end)
    {
        var box = RectD.Null;
        int cursor = 0;
        foreach (var word in line.Words)
        {
            int at = line.Text.IndexOf(word.Text, cursor, StringComparison.Ordinal);
            if (at < 0) continue;
            int wordEnd = at + word.Text.Length;
            cursor = wordEnd;
            if (at < end && start < wordEnd) box = box.Union(word.Rect);
        }
        return box.IsNull ? line.Rect : box;
    }

    /// <summary>Lines whose text contains <paramref name="query"/> (case-insensitive). Falls back to word overlap.</summary>
    public static List<OcrLine> Find(string query, IEnumerable<OcrLine> lines)
    {
        var q = query.Trim().ToLowerInvariant();
        if (q.Length == 0) return [];
        var all = lines.ToList();
        var exact = all.Where(l => l.Text.ToLowerInvariant().Contains(q, StringComparison.Ordinal)).ToList();
        if (exact.Count > 0) return exact;
        var words = Words(q);
        if (words.Count == 0) return [];
        return all.Where(l => Words(l.Text.ToLowerInvariant()).Overlaps(words)).ToList();
    }

    private static HashSet<string> Words(string s)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        int i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && !char.IsLetterOrDigit(s[i])) i++;
            int j = i;
            while (j < s.Length && char.IsLetterOrDigit(s[j])) j++;
            if (j > i) set.Add(s[i..j]);
            i = j;
        }
        return set;
    }

    /// <summary>Turns detections into blur or black-box annotations, padded a little so nothing peeks out.</summary>
    public static List<Annotation> Redactions(IEnumerable<SensitiveRegion> regions, AnnotationKind style, SizeD imageSize,
                                              ISet<SensitiveKind>? kinds = null)
    {
        var bounds = RectD.FromSize(imageSize);
        return regions.Where(r => kinds?.Contains(r.Kind) ?? true).Select(r =>
        {
            double pad = Math.Max(3, r.Rect.Height * 0.15);
            var box = r.Rect.Inset(-pad, -pad).Intersect(bounds);
            if (box.IsNull) box = new RectD(r.Rect.X, r.Rect.Y, 0, 0);
            return new Annotation(style == AnnotationKind.Redact ? AnnotationKind.Redact : AnnotationKind.Blur,
                                  box.Origin, new PointD(box.MaxX, box.MaxY), Rgba.Black, lineWidth: 0);
        }).ToList();
    }

    /// <summary>Offline fallback name: the first meaningful line of text.</summary>
    public static string SuggestedName(IEnumerable<OcrLine> lines, string? app)
    {
        var candidate = lines.Select(l => l.Text).FirstOrDefault(t =>
            t.Count(char.IsLetter) >= 4 && t.Length <= 80 && SensitiveDetector.FindMatches(t).Count == 0);
        if (candidate is not null) return candidate.Length > 60 ? candidate[..60] : candidate;
        return app is null ? "Capture" : $"{app} capture";
    }
}
