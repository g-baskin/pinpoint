using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinpoint.Core;

/// <summary>A point in image pixels, top-left origin. Stored as [x, y] like the macOS app.</summary>
[JsonConverter(typeof(PointDConverter))]
public readonly record struct PointD(double X, double Y)
{
    public static readonly PointD Zero = new(0, 0);
    public PointD Offset(double dx, double dy) => new(X + dx, Y + dy);
}

public readonly record struct SizeD(double Width, double Height);

/// <summary>An axis-aligned rectangle in image pixels. Stored as [[x, y], [w, h]] like the macOS app.</summary>
[JsonConverter(typeof(RectDConverter))]
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public static readonly RectD Null = new(double.PositiveInfinity, double.PositiveInfinity, 0, 0);

    public static RectD FromPoints(PointD a, PointD b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));

    public static RectD FromSize(SizeD s) => new(0, 0, s.Width, s.Height);

    public bool IsNull => double.IsInfinity(X) || double.IsInfinity(Y);
    public bool IsEmpty => IsNull || Width <= 0 || Height <= 0;
    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2;
    public double MidY => Y + Height / 2;
    public PointD Origin => new(X, Y);
    public PointD Center => new(MidX, MidY);
    public SizeD Size => new(Width, Height);

    /// <summary>Shrinks (positive) or grows (negative) each side; like CGRect.insetBy, too much shrinking gives Null.</summary>
    public RectD Inset(double dx, double dy)
    {
        if (IsNull) return Null;
        double w = Width - 2 * dx, h = Height - 2 * dy;
        return w < 0 || h < 0 ? Null : new RectD(X + dx, Y + dy, w, h);
    }

    public RectD Offset(double dx, double dy) => IsNull ? Null : new RectD(X + dx, Y + dy, Width, Height);

    public bool Contains(PointD p) => !IsNull && p.X >= X && p.X < MaxX && p.Y >= Y && p.Y < MaxY;

    public bool Intersects(RectD r) => !IsNull && !r.IsNull && X < r.MaxX && r.X < MaxX && Y < r.MaxY && r.Y < MaxY;

    public RectD Intersect(RectD r)
    {
        if (IsNull || r.IsNull) return Null;
        double x0 = Math.Max(X, r.X), y0 = Math.Max(Y, r.Y), x1 = Math.Min(MaxX, r.MaxX), y1 = Math.Min(MaxY, r.MaxY);
        return x1 < x0 || y1 < y0 ? Null : new RectD(x0, y0, x1 - x0, y1 - y0);
    }

    public RectD Union(RectD r)
    {
        if (IsNull) return r;
        if (r.IsNull) return this;
        double x0 = Math.Min(X, r.X), y0 = Math.Min(Y, r.Y), x1 = Math.Max(MaxX, r.MaxX), y1 = Math.Max(MaxY, r.MaxY);
        return new RectD(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Smallest whole-pixel rectangle containing this one.</summary>
    public RectD Integral
    {
        get
        {
            if (IsNull) return Null;
            double x0 = Math.Floor(X), y0 = Math.Floor(Y), x1 = Math.Ceiling(MaxX), y1 = Math.Ceiling(MaxY);
            return new RectD(x0, y0, x1 - x0, y1 - y0);
        }
    }

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"({X}, {Y}, {Width}, {Height})");
}

public static class GeometryMath
{
    public static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);

    public static double DistanceToSegment(PointD p, PointD a, PointD b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        if (len2 == 0) return Hypot(p.X - a.X, p.Y - a.Y);
        double t = Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2));
        return Hypot(p.X - (a.X + t * dx), p.Y - (a.Y + t * dy));
    }
}

internal sealed class PointDConverter : JsonConverter<PointD>
{
    public override PointD Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var (x, y) = JsonPairs.ReadPair(ref reader);
        return new PointD(x, y);
    }

    public override void Write(Utf8JsonWriter writer, PointD value, JsonSerializerOptions options) =>
        JsonPairs.WritePair(writer, value.X, value.Y);
}

internal sealed class RectDConverter : JsonConverter<RectD>
{
    public override RectD Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Expected [[x, y], [w, h]]");
        reader.Read();
        var (x, y) = JsonPairs.ReadPair(ref reader);
        reader.Read();
        var (w, h) = JsonPairs.ReadPair(ref reader);
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray) throw new JsonException("Expected end of rect");
        return new RectD(x, y, w, h);
    }

    public override void Write(Utf8JsonWriter writer, RectD value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        JsonPairs.WritePair(writer, value.X, value.Y);
        JsonPairs.WritePair(writer, value.Width, value.Height);
        writer.WriteEndArray();
    }
}

internal static class JsonPairs
{
    public static (double, double) ReadPair(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Expected [a, b]");
        reader.Read();
        double a = reader.GetDouble();
        reader.Read();
        double b = reader.GetDouble();
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray) throw new JsonException("Expected end of pair");
        return (a, b);
    }

    public static void WritePair(Utf8JsonWriter writer, double a, double b)
    {
        writer.WriteStartArray();
        JsonNumbers.Write(writer, a);
        JsonNumbers.Write(writer, b);
        writer.WriteEndArray();
    }
}

/// <summary>
/// The editor's "Fit" zoom. Long captures (scrolling ones) fit their short side and scroll along the long one,
/// instead of shrinking until the text can't be read.
/// </summary>
public static class ZoomFit
{
    /// <summary><paramref name="available"/> is the viewport in the units the scale applies to; Fit never goes above <paramref name="maxScale"/>.</summary>
    public static double Scale(SizeD image, SizeD available, double maxScale)
    {
        if (image.Width <= 0 || image.Height <= 0 || available.Width <= 0 || available.Height <= 0) return maxScale;
        double byWidth = Math.Min(available.Width / image.Width, maxScale);
        double byHeight = Math.Min(available.Height / image.Height, maxScale);
        double whole = Math.Min(byWidth, byHeight);
        // Showing the whole image would make it less than half as big as fitting its short side: scroll instead.
        if (whole < byWidth / 2) return byWidth;
        if (whole < byHeight / 2) return byHeight;
        return whole;
    }
}
