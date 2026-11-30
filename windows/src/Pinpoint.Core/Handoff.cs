using System.Text;

namespace Pinpoint.Core;

/// <summary>Turns a capture and its noted markup into text a coding agent or a teammate can act on.</summary>
public static class Handoff
{
    /// <summary>Plain-English description of what a markup item points at, using on-screen text when possible.</summary>
    public static string Describe(Annotation a, IReadOnlyList<OcrLine> ocr)
    {
        string kind = a.Kind switch
        {
            AnnotationKind.Arrow => "Arrow pointing at",
            AnnotationKind.Note => "Pin at",
            AnnotationKind.Rectangle or AnnotationKind.Ellipse => "Outlined area around",
            AnnotationKind.Highlight => "Highlighted",
            AnnotationKind.Blur or AnnotationKind.Redact => "Hidden area",
            AnnotationKind.Callout => "Callout",
            AnnotationKind.Text => "Text label",
            AnnotationKind.Step => $"Step {a.Text ?? ""}",
            _ => "Line at",
        };
        var t = a.Target;
        var pos = $"x {(int)t.MidX}, y {(int)t.MidY}" + (t.Width > 4 ? $", {(int)t.Width}×{(int)t.Height} px" : "");
        var nearby = NearbyText(t, ocr);
        var s = new StringBuilder(kind);
        if (nearby.Count > 0) s.Append(" “").Append(string.Join("”, “", nearby)).Append('”');
        s.Append($" ({pos})");
        if (a.Kind is AnnotationKind.Callout or AnnotationKind.Text && !string.IsNullOrEmpty(a.Text)) s.Append($" — label: “{a.Text}”");
        return s.ToString();
    }

    /// <summary>OCR text inside a box, or the line closest to a point (within ~120 px).</summary>
    public static List<string> NearbyText(RectD target, IReadOnlyList<OcrLine> ocr)
    {
        static string Clip(string s) => s.Length > 80 ? s[..80] : s;
        if (target.Width > 8 && target.Height > 8)
        {
            var inside = ocr.Where(l => target.Intersects(l.Rect)).Select(l => l.Text).ToList();
            if (inside.Count > 0) return inside.Take(3).Select(Clip).ToList();
        }
        var p = target.Center;
        double Dist(RectD r) => GeometryMath.Hypot(Math.Max(Math.Max(r.MinX - p.X, 0), p.X - r.MaxX), Math.Max(Math.Max(r.MinY - p.Y, 0), p.Y - r.MaxY));
        var best = ocr.OrderBy(l => Dist(l.Rect)).FirstOrDefault();
        return best is not null && Dist(best.Rect) < 120 ? [Clip(best.Text)] : [];
    }

    public static string Markdown(CaptureMeta meta, IReadOnlyList<Annotation> annotations, string? imagePath, IReadOnlyList<OcrLine> ocr)
    {
        var numbers = Notes.Numbers(annotations);
        var md = new StringBuilder($"## Screenshot: {meta.Name}\n");
        if (imagePath is not null) md.Append($"Image: {imagePath}\n");
        md.Append($"Size: {meta.Width}×{meta.Height} px{(meta.SourceApp is null ? "" : $" · App: {meta.SourceApp}")}\n");
        var noted = annotations.Where(a => numbers.ContainsKey(a.Id)).OrderBy(a => numbers[a.Id]).ToList();
        if (noted.Count == 0)
        {
            md.Append("\n(No notes added.)\n");
        }
        else
        {
            md.Append("\n### Notes (numbers match the badges on the image)\n");
            foreach (var a in noted)
            {
                var note = (a.Note ?? "").Trim();
                md.Append($"{numbers[a.Id]}. {Describe(a, ocr)}\n   {(note.Length == 0 ? "(no note)" : note.Replace("\n", "\n   "))}\n");
            }
        }
        var others = annotations.Where(a => !numbers.ContainsKey(a.Id) && a.Kind is not (AnnotationKind.Blur or AnnotationKind.Redact)).ToList();
        if (others.Count > 0) md.Append("\nOther markup: ").Append(string.Join("; ", others.Select(a => Describe(a, ocr)))).Append('\n');
        if (!string.IsNullOrEmpty(meta.Summary)) md.Append($"\nSummary: {meta.Summary}\n");
        return md.ToString();
    }
}
