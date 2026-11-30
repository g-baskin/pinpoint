using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>
/// Draws annotations in image-pixel units (top-left origin), so the same code paints the live canvas and the exported image.
/// Each item is its own visual so drop shadows work both on screen and in RenderTargetBitmap.
/// </summary>
internal static class AnnotationRenderer
{
    private static readonly FontFamily Ui = new("Segoe UI");
    private static readonly Typeface BoldFace = new(Ui, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface HeavyFace = new(Ui, FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
    private static readonly Typeface RegularFace = new(Ui, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface SemiboldFace = new(Ui, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public static SolidColorBrush Brush(Rgba c)
    {
        static byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        var b = new SolidColorBrush(Color.FromArgb(B(c.A), B(c.R), B(c.G), B(c.B)));
        b.Freeze();
        return b;
    }

    private static Pen MakePen(Brush b, double w)
    {
        var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        p.Freeze();
        return p;
    }

    private static FormattedText Text(string s, Typeface face, double size, Brush brush, double maxWidth = 0, TextAlignment align = TextAlignment.Left)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, Math.Max(1, size), brush, 1.0) { TextAlignment = align };
        if (maxWidth > 0) ft.MaxTextWidth = maxWidth;
        return ft;
    }

    private static Rect R(RectD r) => new(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));
    private static Point P(PointD p) => new(p.X, p.Y);

    /// <summary>All annotations, then numbered badges for items that carry a note (pins show their number themselves).</summary>
    public static ContainerVisual Build(IReadOnlyList<Annotation> annotations, SizeD imageSize, BitmapSource? pixelated)
    {
        var root = new ContainerVisual();
        var numbers = Notes.Numbers(annotations);
        foreach (var a in annotations)
        {
            var item = a.Kind == AnnotationKind.Note ? a with { Text = numbers.TryGetValue(a.Id, out var n) ? n.ToString(CultureInfo.InvariantCulture) : "•" } : a;
            root.Children.Add(Visual(item, imageSize, pixelated));
        }
        foreach (var a in annotations)
        {
            if (a.Kind == AnnotationKind.Note || !a.HasNote || !numbers.TryGetValue(a.Id, out var n)) continue;
            // Keep the whole badge inside the image.
            double r = Math.Max(10, a.FontSize * 0.45) + 2;
            var p = a.BadgeAnchor;
            var c = new Point(Math.Min(Math.Max(p.X, r), Math.Max(r, imageSize.Width - r)), Math.Min(Math.Max(p.Y, r), Math.Max(r, imageSize.Height - r)));
            root.Children.Add(Badge(n, c, a.FontSize));
        }
        return root;
    }

    private static DropShadowEffect Shadow(double blur, double opacity = 0.45)
    {
        var e = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 0, BlurRadius = blur, Opacity = opacity };
        e.Freeze();
        return e;
    }

    private static DrawingVisual Badge(int n, Point p, double size)
    {
        double r = Math.Max(10, size * 0.45);
        var v = new DrawingVisual { Effect = Shadow(6, 0.5) };
        using var dc = v.RenderOpen();
        dc.DrawEllipse(Brush(new Rgba(0.12, 0.15, 0.22)), null, p, r, r);
        dc.DrawEllipse(null, MakePen(Brushes.White, Math.Max(1.5, r * 0.12)), p, r * 0.92, r * 0.92);
        var t = Text(n.ToString(CultureInfo.InvariantCulture), BoldFace, r * 1.05, Brushes.White);
        dc.DrawText(t, new Point(p.X - t.Width / 2, p.Y - t.Height / 2));
        return v;
    }

    public static DrawingVisual Visual(Annotation a, SizeD imageSize, BitmapSource? pixelated)
    {
        var v = new DrawingVisual();
        double shadow;
        using (var dc = v.RenderOpen()) shadow = Draw(dc, a, imageSize, pixelated);
        if (shadow > 0) v.Effect = Shadow(shadow);
        return v;
    }

    /// <summary>Draws one item and returns the shadow blur it wants (0 = none).</summary>
    private static double Draw(DrawingContext dc, Annotation a, SizeD imageSize, BitmapSource? pixelated)
    {
        double lw = a.LineWidth;
        var color = Brush(a.Color);
        var pen = MakePen(color, Math.Max(0.01, lw));
        var r = a.Rect;
        double shadowFor(double w) => a.HasShadow ? Math.Max(2, w * 0.9) * 1.6 : 0;

        switch (a.Kind)
        {
            case AnnotationKind.Line:
                dc.DrawLine(pen, P(a.Start), P(a.End));
                return shadowFor(lw);

            case AnnotationKind.Arrow:
            {
                double dx = a.End.X - a.Start.X, dy = a.End.Y - a.Start.Y, len = Math.Sqrt(dx * dx + dy * dy);
                if (len <= 0.5) return 0;
                double ux = dx / len, uy = dy / len, head = Math.Min(a.ArrowHeadLength, len * 0.6);
                var shaftEnd = new Point(a.End.X - ux * head * 0.8, a.End.Y - uy * head * 0.8);
                dc.DrawLine(pen, P(a.Start), shaftEnd);
                double px = -uy, py = ux, w = head * 0.55;
                var back = new Point(a.End.X - ux * head, a.End.Y - uy * head);
                var tri = new StreamGeometry();
                using (var g = tri.Open())
                {
                    g.BeginFigure(P(a.End), true, true);
                    g.LineTo(new Point(back.X + px * w, back.Y + py * w), true, true);
                    g.LineTo(new Point(back.X - px * w, back.Y - py * w), true, true);
                }
                tri.Freeze();
                dc.DrawGeometry(color, null, tri);
                return shadowFor(lw);
            }

            case AnnotationKind.Rectangle:
            {
                double rad = Math.Min(lw * 1.5, Math.Min(r.Width / 2, r.Height / 2));
                dc.DrawRoundedRectangle(a.FillColor is { } f ? Brush(f) : null, lw > 0 ? pen : null, R(r), rad, rad);
                return shadowFor(lw);
            }

            case AnnotationKind.Ellipse:
                dc.DrawEllipse(a.FillColor is { } ef ? Brush(ef) : null, lw > 0 ? pen : null, new Point(r.MidX, r.MidY), r.Width / 2, r.Height / 2);
                return shadowFor(lw);

            case AnnotationKind.Callout:
            {
                // Rounded bubble with wrapped text and a tail.
                if (r.Width < 2 || r.Height < 2) return 0;
                double radius = Math.Min(a.FontSize * 0.6, Math.Min(r.Width / 2, r.Height / 2));
                var bubble = new RectangleGeometry(R(r), radius, radius);
                double tailBase = Math.Min(r.Width * 0.3, a.FontSize * 1.4), tx = r.X + r.Width * 0.18;
                var tail = new StreamGeometry();
                using (var g = tail.Open())
                {
                    g.BeginFigure(new Point(tx, r.MaxY - 1), true, true);
                    g.LineTo(new Point(tx - tailBase * 0.35, r.MaxY + a.FontSize * 1.1), true, true);
                    g.LineTo(new Point(tx + tailBase, r.MaxY - 1), true, true);
                }
                var fill = a.FillColor ?? a.Color;
                var shape = new GeometryGroup { FillRule = FillRule.Nonzero, Children = { bubble, tail } };
                dc.DrawGeometry(Brush(fill), null, shape);
                if (a.FillColor is not null && lw > 0) dc.DrawGeometry(null, pen, bubble);
                var textBrush = fill.Luminance > 0.6 ? Brushes.Black : Brushes.White;
                var inset = r.Inset(a.FontSize * 0.5, a.FontSize * 0.3);
                if (!inset.IsNull && inset.Width > 1)
                {
                    var t = Text(a.Text ?? "", BoldFace, a.FontSize, textBrush, inset.Width, TextAlignment.Center);
                    t.MaxTextHeight = Math.Max(a.FontSize * 1.3, inset.Height + a.FontSize);
                    dc.DrawText(t, new Point(inset.X, inset.MidY - t.Height / 2));
                }
                return a.HasShadow ? Math.Max(lw, 3) * 1.6 : 0;
            }

            case AnnotationKind.Highlight:
                // WPF has no multiply blend; a lighter translucent fill keeps text readable.
                dc.DrawRectangle(Brush(a.Color.WithAlpha(0.4)), null, R(r));
                return 0;

            case AnnotationKind.Redact:
                dc.DrawRectangle(color, null, R(r));
                return 0;

            case AnnotationKind.Blur:
                if (r.Width < 1 || r.Height < 1) return 0;
                if (pixelated is not null)
                {
                    dc.PushClip(new RectangleGeometry(R(r)));
                    dc.DrawImage(pixelated, new Rect(0, 0, imageSize.Width, imageSize.Height));
                    dc.Pop();
                }
                else dc.DrawRectangle(Brushes.Gray, null, R(r));
                return 0;

            case AnnotationKind.Note:
            {
                // A speech-bubble pin with the note number.
                double rad = a.StepRadius;
                var box = new Rect(a.Start.X - rad, a.Start.Y - rad, rad * 2, rad * 1.7);
                var tail = new StreamGeometry();
                using (var g = tail.Open())
                {
                    g.BeginFigure(new Point(box.X + rad * 0.45, box.Bottom - 1), true, true);
                    g.LineTo(new Point(box.X + rad * 0.3, box.Bottom + rad * 0.55), true, true);
                    g.LineTo(new Point(box.X + rad * 0.95, box.Bottom - 1), true, true);
                }
                dc.DrawGeometry(color, null, new GeometryGroup { Children = { new RectangleGeometry(box, rad * 0.45, rad * 0.45), tail } });
                var t = Text(a.Text ?? "•", HeavyFace, rad * 0.95, a.Color.Luminance > 0.7 ? Brushes.Black : Brushes.White);
                dc.DrawText(t, new Point(box.X + (box.Width - t.Width) / 2, box.Y + (box.Height - t.Height) / 2));
                return Math.Max(2, lw * 0.9) * 1.6;
            }

            case AnnotationKind.Step:
            {
                double rad = a.StepRadius;
                var c = P(a.Start);
                dc.DrawEllipse(color, null, c, rad, rad);
                dc.DrawEllipse(null, MakePen(Brushes.White, Math.Max(2, rad * 0.12)), c, rad * 0.94, rad * 0.94);
                var t = Text(a.Text ?? "1", HeavyFace, rad * 1.05, a.Color.Luminance > 0.7 ? Brushes.Black : Brushes.White);
                dc.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2));
                return Math.Max(2, lw * 0.9) * 1.6;
            }

            case AnnotationKind.Text:
            {
                var t = Text(a.Text ?? "", BoldFace, a.FontSize, color);
                var geo = t.BuildGeometry(P(a.Start));
                var outline = MakePen(a.Color.Luminance > 0.6 ? Brushes.Black : Brushes.White, a.FontSize * 0.06);
                dc.DrawGeometry(null, outline, geo);
                dc.DrawGeometry(color, null, geo);
                return 0;
            }
        }
        return 0;
    }

    /// <summary>Bakes annotations (and an optional crop) into a new image. UI thread only.</summary>
    public static PixelImage Flatten(BitmapSource baseBitmap, IReadOnlyList<Annotation> annotations, RectD? crop, BitmapSource? pixelated)
    {
        int w = baseBitmap.PixelWidth, h = baseBitmap.PixelHeight;
        var root = new ContainerVisual();
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawImage(baseBitmap, new Rect(0, 0, w, h));
        root.Children.Add(bg);
        root.Children.Add(Build(annotations, new SizeD(w, h), pixelated));
        var full = Render(root, w, h);
        if (crop is { } c && c.Integral.Intersect(new RectD(0, 0, w, h)) is { IsEmpty: false } cc && full.Crop(cc) is { } cropped) return cropped;
        return full;
    }

    private static PixelImage Render(Visual v, int w, int h)
    {
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(v);
        rtb.Freeze();
        return Bitmaps.FromBitmapSource(rtb);
    }

    /// <summary>The image plus a "Notes" panel underneath listing each numbered note, so a pasted image explains itself.</summary>
    public static PixelImage WithNotesPanel(PixelImage image, IReadOnlyList<Annotation> annotations)
    {
        var numbers = Notes.Numbers(annotations);
        var noted = annotations.Where(a => numbers.ContainsKey(a.Id)).OrderBy(a => numbers[a.Id]).ToList();
        if (noted.Count == 0) return image;
        double W = image.Width, fontSize = Math.Min(30, Math.Max(13, W / 60)), pad = fontSize * 1.1, badgeR = fontSize * 0.75;
        double textX = pad + badgeR * 2 + fontSize * 0.6, textW = Math.Max(100, W - textX - pad);
        var ink = Brush(new Rgba(0.1, 0.1, 0.1));
        var rows = noted.Select(a =>
        {
            var t = (a.Note ?? "").Trim();
            var ft = Text(t.Length == 0 ? "(no note)" : t, RegularFace, fontSize, ink, textW);
            return (n: numbers[a.Id], ft, h: Math.Max(Math.Ceiling(ft.Height), badgeR * 2));
        }).ToList();
        double titleH = fontSize * 1.6;
        double panelH = pad + titleH + rows.Sum(r => r.h + fontSize * 0.7) + pad * 0.5;
        int H = (int)Math.Ceiling(image.Height + panelH);
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawImage(Bitmaps.ToBitmapSource(image), new Rect(0, 0, W, image.Height));
            dc.DrawRectangle(Brush(new Rgba(0.97, 0.97, 0.96)), null, new Rect(0, image.Height, W, H - image.Height));
            dc.DrawRectangle(Brush(new Rgba(0.82, 0.82, 0.82)), null, new Rect(0, image.Height, W, Math.Max(1, fontSize / 12)));
            double y = image.Height + pad;
            dc.DrawText(Text("Notes", SemiboldFace, fontSize * 1.05, Brush(new Rgba(0.15, 0.15, 0.15))), new Point(pad, y));
            y += titleH;
            foreach (var (n, ft, h) in rows)
            {
                var c = new Point(pad + badgeR, y + badgeR);
                dc.DrawEllipse(Brush(new Rgba(0.12, 0.15, 0.22)), null, c, badgeR * 0.98, badgeR * 0.98);
                var num = Text(n.ToString(CultureInfo.InvariantCulture), BoldFace, badgeR * 1.05, Brushes.White);
                dc.DrawText(num, new Point(c.X - num.Width / 2, c.Y - num.Height / 2));
                dc.DrawText(ft, new Point(textX, y + Math.Max(0, (badgeR * 2 - fontSize * 1.2) / 2)));
                y += h + fontSize * 0.7;
            }
        }
        return Render(v, image.Width, H);
    }
}

/// <summary>A one-click style preset, shown as a rendered thumbnail in the Properties panel.</summary>
internal sealed record QuickStyle(Rgba Color, Rgba? Fill = null, double WidthScale = 1, bool Shadow = true, double? FontScale = null)
{
    public static IReadOnlyList<QuickStyle> Presets(AnnotationKind kind)
    {
        Rgba[] main = [Rgba.Red, Rgba.Blue, Rgba.Green, Rgba.Orange, Rgba.Purple, Rgba.Black, Rgba.White, Rgba.Yellow];
        return kind switch
        {
            AnnotationKind.Arrow or AnnotationKind.Line => [.. main.Select(c => new QuickStyle(c)),
                new(Rgba.Red, WidthScale: 2), new(Rgba.Black, WidthScale: 0.6, Shadow: false), new(Rgba.Blue, WidthScale: 2), new(Rgba.Yellow, WidthScale: 2.2)],
            AnnotationKind.Rectangle or AnnotationKind.Ellipse => [.. new[] { Rgba.Red, Rgba.Blue, Rgba.Green, Rgba.Orange, Rgba.Black }.Select(c => new QuickStyle(c)),
                new(Rgba.Red, Rgba.Red.WithAlpha(0.18)), new(Rgba.Blue, Rgba.Blue.WithAlpha(0.18)),
                new(Rgba.Black, Rgba.Yellow.WithAlpha(0.45), 0.6), new(Rgba.Black, Rgba.White, 0.6),
                new(Rgba.Red, WidthScale: 2.2), new(Rgba.White, WidthScale: 1.5), new(Rgba.Purple, WidthScale: 0.6, Shadow: false)],
            AnnotationKind.Callout => [new(Rgba.Black, Rgba.Yellow, 0), new(Rgba.Blue, WidthScale: 0), new(Rgba.Red, WidthScale: 0),
                new(Rgba.Black, Rgba.White, 0.6), new(Rgba.Black, WidthScale: 0), new(Rgba.Green, WidthScale: 0),
                new(Rgba.Purple, WidthScale: 0), new(Rgba.Orange, WidthScale: 0)],
            AnnotationKind.Text => [.. main.Select(c => new QuickStyle(c)), new(Rgba.Red, FontScale: 1.6), new(Rgba.Black, Shadow: false, FontScale: 0.75)],
            AnnotationKind.Step => [.. new[] { Rgba.Red, Rgba.Blue, Rgba.Green, Rgba.Orange, Rgba.Purple, Rgba.Black }.Select(c => new QuickStyle(c)),
                new(Rgba.Red, FontScale: 1.4), new(Rgba.Blue, FontScale: 0.7)],
            AnnotationKind.Highlight => [.. new[] { Rgba.Yellow, Rgba.Green, new Rgba(1, 0.4, 0.75), new Rgba(0.3, 0.8, 1), Rgba.Orange }.Select(c => new QuickStyle(c))],
            AnnotationKind.Note => [.. new[] { Rgba.Yellow, Rgba.Orange, Rgba.Blue, Rgba.Red, Rgba.Green, Rgba.Purple }.Select(c => new QuickStyle(c))],
            _ => [],
        };
    }

    /// <summary>A small preview of this style for a kind.</summary>
    public BitmapSource Preview(AnnotationKind kind, int width = 64, int height = 44)
    {
        double lw = 3 * WidthScale, fs = 13 * (FontScale ?? 1);
        var inset = new RectD(10, 9, width - 20, height - 18);
        var a = new Annotation(kind, inset.Origin, new PointD(inset.MaxX, inset.MaxY), Color, lw, null, fs, Fill, Shadow);
        switch (kind)
        {
            case AnnotationKind.Arrow: a.Start = new PointD(inset.MinX, inset.MaxY); a.End = new PointD(inset.MaxX, inset.MinY); break;
            case AnnotationKind.Text:
                a.Text = "Aa";
                var s = a.TextSize;
                a.Start = new PointD(width / 2.0 - s.Width / 2, height / 2.0 - s.Height / 2);
                break;
            case AnnotationKind.Step: a.Text = "1"; a.FontSize = 12 * (FontScale ?? 1); a.Start = new PointD(width / 2.0, height / 2.0); break;
            case AnnotationKind.Note: a.Text = "1"; a.FontSize = 12; a.Start = new PointD(width / 2.0, height / 2.0 - 3); break;
            case AnnotationKind.Callout: a.Text = "Hi"; a.FontSize = 10; a.End = new PointD(inset.MaxX, inset.MaxY - 8); break;
        }
        var root = new ContainerVisual();
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(AnnotationRenderer.Brush(new Rgba(0.97, 0.97, 0.97)), null, new Rect(0, 0, width, height));
        root.Children.Add(bg);
        root.Children.Add(AnnotationRenderer.Visual(a, new SizeD(width, height), null));
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        rtb.Freeze();
        return rtb;
    }
}
