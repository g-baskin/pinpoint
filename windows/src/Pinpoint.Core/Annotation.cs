using System.Globalization;
using System.Text.Json.Serialization;

namespace Pinpoint.Core;

public readonly record struct Rgba(double R, double G, double B, double A = 1)
{
    public static readonly Rgba Red = new(0.93, 0.18, 0.20);
    public static readonly Rgba Orange = new(1.0, 0.55, 0.0);
    public static readonly Rgba Yellow = new(1.0, 0.86, 0.0);
    public static readonly Rgba Green = new(0.16, 0.72, 0.30);
    public static readonly Rgba Blue = new(0.10, 0.48, 1.0);
    public static readonly Rgba Purple = new(0.58, 0.30, 0.90);
    public static readonly Rgba Black = new(0, 0, 0);
    public static readonly Rgba White = new(1, 1, 1);
    public static readonly IReadOnlyList<Rgba> Presets = [Red, Orange, Yellow, Green, Blue, Purple, Black, White];

    public Rgba WithAlpha(double alpha) => this with { A = alpha };

    /// <summary>Perceived brightness, 0 (black) to 1 (white).</summary>
    [JsonIgnore] public double Luminance => 0.299 * R + 0.587 * G + 0.114 * B;

    private static readonly Dictionary<string, Rgba> Names = new(StringComparer.Ordinal)
    {
        ["red"] = Red, ["orange"] = Orange, ["yellow"] = Yellow, ["green"] = Green,
        ["blue"] = Blue, ["purple"] = Purple, ["black"] = Black, ["white"] = White,
    };

    /// <summary>Accepts names ("red") or hex ("#ff0000", "ff0000").</summary>
    public static Rgba? Parse(string? s)
    {
        var t = s?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(t)) return null;
        if (Names.TryGetValue(t, out var c)) return c;
        if (t.StartsWith('#')) t = t[1..];
        if (t.Length != 6 || !uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
        return new Rgba(((v >> 16) & 0xff) / 255.0, ((v >> 8) & 0xff) / 255.0, (v & 0xff) / 255.0);
    }
}

[JsonConverter(typeof(CamelEnumConverter<AnnotationKind>))]
public enum AnnotationKind { Arrow, Line, Rectangle, Ellipse, Text, Callout, Highlight, Blur, Redact, Step, Note }

public static class AnnotationKindExtensions
{
    /// <summary>Kinds whose geometry is a box (start/end are opposite corners).</summary>
    public static bool IsBox(this AnnotationKind k) =>
        k is AnnotationKind.Rectangle or AnnotationKind.Ellipse or AnnotationKind.Callout or AnnotationKind.Highlight
            or AnnotationKind.Blur or AnnotationKind.Redact;

    public static bool SupportsFill(this AnnotationKind k) =>
        k is AnnotationKind.Rectangle or AnnotationKind.Ellipse or AnnotationKind.Callout;

    public static string Raw(this AnnotationKind k) => RawEnum<AnnotationKind>.Of(k);
}

/// <summary>Measures text for layout; the app installs a WPF-backed measurer, tests use the estimate.</summary>
public interface ITextMeasurer
{
    SizeD Measure(string text, double fontSize, bool bold);
}

public static class TextMetrics
{
    public static ITextMeasurer Current { get; set; } = new EstimatingTextMeasurer();
}

public sealed class EstimatingTextMeasurer : ITextMeasurer
{
    public SizeD Measure(string text, double fontSize, bool bold)
    {
        var lines = text.Split('\n');
        double perChar = fontSize * (bold ? 0.6 : 0.55);
        return new SizeD(lines.Max(l => l.Length) * perChar, lines.Length * fontSize * 1.2);
    }
}

/// <summary>One markup item. Coordinates are image pixels with a top-left origin.</summary>
public sealed record Annotation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public AnnotationKind Kind { get; set; }
    public PointD Start { get; set; }
    public PointD End { get; set; }
    public Rgba Color { get; set; } = Rgba.Red;
    public double LineWidth { get; set; } = 4;
    public string? Text { get; set; }
    public double FontSize { get; set; } = 28;
    /// <summary>Optional inside colour for rectangles, ellipses and callouts. null = no fill.</summary>
    public Rgba? FillColor { get; set; }
    /// <summary>Drop shadow; null means the default (on).</summary>
    public bool? Shadow { get; set; }
    /// <summary>Spoken or typed context attached to this markup (numbered badge; exported in handoffs).</summary>
    public string? Note { get; set; }

    [JsonConstructor]
    public Annotation() { }

    public Annotation(AnnotationKind kind, PointD start, PointD end, Rgba? color = null, double lineWidth = 4,
                      string? text = null, double fontSize = 28, Rgba? fillColor = null, bool? shadow = null, string? note = null)
    {
        Kind = kind; Start = start; End = end; Color = color ?? Rgba.Red; LineWidth = lineWidth;
        Text = text; FontSize = fontSize; FillColor = fillColor; Shadow = shadow; Note = note;
    }

    [JsonIgnore] public bool HasNote => Kind == AnnotationKind.Note || !string.IsNullOrWhiteSpace(Note);

    /// <summary>Where a note badge sits for this item (image pixels).</summary>
    [JsonIgnore]
    public PointD BadgeAnchor => Kind switch
    {
        AnnotationKind.Arrow or AnnotationKind.Line or AnnotationKind.Note or AnnotationKind.Step => Start,
        AnnotationKind.Text => new PointD(Start.X - 6, Start.Y),
        _ => Rect.Origin,
    };

    /// <summary>The point or area this markup is "about" (arrow head, box, pin).</summary>
    [JsonIgnore]
    public RectD Target => Kind switch
    {
        AnnotationKind.Arrow => new RectD(End.X - 1, End.Y - 1, 2, 2),
        AnnotationKind.Note or AnnotationKind.Step or AnnotationKind.Text => new RectD(Start.X - 1, Start.Y - 1, 2, 2),
        _ => Rect,
    };

    [JsonIgnore] public bool HasShadow => Shadow ?? true;

    [JsonIgnore] public RectD Rect => RectD.FromPoints(Start, End);

    [JsonIgnore]
    public SizeD TextSize
    {
        get
        {
            var s = TextMetrics.Current.Measure(string.IsNullOrEmpty(Text) ? " " : Text, FontSize, bold: true);
            return new SizeD(Math.Ceiling(s.Width), Math.Ceiling(s.Height));
        }
    }

    [JsonIgnore] public double StepRadius => FontSize * 0.8;

    [JsonIgnore] public double ArrowHeadLength => Math.Max(12, LineWidth * 4);

    /// <summary>Bounding box including stroke, used for hit testing and selection.</summary>
    [JsonIgnore]
    public RectD Bounds
    {
        get
        {
            double pad = LineWidth / 2 + 2;
            switch (Kind)
            {
                case AnnotationKind.Text:
                    var s = TextSize;
                    return new RectD(Start.X, Start.Y, s.Width, s.Height).Inset(-4, -4);
                case AnnotationKind.Step:
                case AnnotationKind.Note:
                    double r = StepRadius;
                    return new RectD(Start.X - r, Start.Y - r, r * 2, r * 2);
                case AnnotationKind.Arrow:
                    return Rect.Inset(-ArrowHeadLength, -ArrowHeadLength);
                case AnnotationKind.Callout:
                    var c = Rect.Inset(-pad, -pad);
                    return c with { Height = c.Height + FontSize * 1.2 };
                default:
                    return Rect.Inset(-pad, -pad);
            }
        }
    }

    public bool HitTest(PointD p, double tolerance) => Kind switch
    {
        AnnotationKind.Arrow or AnnotationKind.Line => GeometryMath.DistanceToSegment(p, Start, End) <= tolerance + LineWidth / 2,
        _ => Bounds.Inset(-tolerance, -tolerance).Contains(p),
    };

    public Annotation OffsetBy(double dx, double dy) => this with { Start = Start.Offset(dx, dy), End = End.Offset(dx, dy) };

    /// <summary>Sensible default sizes so markup looks the same on 100% and high-DPI captures.</summary>
    public static double DefaultLineWidth(SizeD size) => Math.Max(3, Math.Round(Math.Max(size.Width, size.Height) / 360, MidpointRounding.AwayFromZero));

    public static double DefaultFontSize(SizeD size) => Math.Max(18, Math.Round(Math.Max(size.Width, size.Height) / 55, MidpointRounding.AwayFromZero));
}

public static class Notes
{
    /// <summary>1, 2, 3… in drawing order for every item with a note.</summary>
    public static Dictionary<Guid, int> Numbers(IEnumerable<Annotation> annotations)
    {
        var o = new Dictionary<Guid, int>();
        int n = 0;
        foreach (var a in annotations)
            if (a.HasNote) o[a.Id] = ++n;
        return o;
    }
}
