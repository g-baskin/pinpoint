using System.Globalization;

namespace Pinpoint.Core;

/// <summary>Pure helpers for screen recordings (geometry, file names, poster fallback). Same rules as the macOS app.</summary>
public static class RecordingGeometry
{
    /// <summary>Longest edge of a recording; larger captures are scaled down to save encoding work.</summary>
    public const double MaxRecordingEdge = 1920;

    /// <summary>H.264 needs even dimensions; rounds each side down to an even number (at least 2).</summary>
    public static (int Width, int Height) EvenPixelSize(double width, double height) => (Even(width), Even(height));

    private static int Even(double v)
    {
        if (!double.IsFinite(v) || v < 2) return 2;
        var i = (int)Math.Min(Math.Floor(v), int.MaxValue - 1);
        return Math.Max(2, i - i % 2);
    }

    /// <summary>The even output size, scaled down to fit <paramref name="maxEdge"/> on its long side, keeping the aspect ratio.</summary>
    public static (int Width, int Height) CappedPixelSize(double width, double height, double maxEdge = MaxRecordingEdge)
    {
        // Math.Max returns NaN if either side is NaN; Swift's max picks the other side, so mirror that.
        double longEdge = double.IsNaN(width) ? height : double.IsNaN(height) ? width : Math.Max(width, height);
        if (!double.IsFinite(longEdge) || longEdge <= maxEdge) return EvenPixelSize(width, height);
        double k = maxEdge / longEdge;
        return EvenPixelSize(width * k, height * k);
    }

    /// <summary>"Recording 2026-11-30 at 14.05.33.mp4" in the given (default local) time zone.</summary>
    public static string FileName(DateTime utc, TimeZoneInfo? zone = null)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.ToUniversalTime(), DateTimeKind.Utc), zone ?? TimeZoneInfo.Local);
        return "Recording " + local.ToString("yyyy-MM-dd 'at' HH.mm.ss", CultureInfo.InvariantCulture) + ".mp4";
    }

    /// <summary>
    /// Where the recording controls go, in screen coordinates (top-left origin): centred just below the recorded rect,
    /// else just above it, else inside its bottom edge (a full-screen recording). <paramref name="screen"/> is the work area.
    /// </summary>
    public static PointD ControlOrigin(RectD r, SizeD size, RectD screen, double gap = 10)
    {
        const double margin = 4;
        double x = Math.Min(Math.Max(r.MidX - size.Width / 2, screen.MinX + margin), Math.Max(screen.MinX + margin, screen.MaxX - size.Width - margin));
        double below = r.MaxY + gap;
        if (below + size.Height <= screen.MaxY - margin) return new PointD(x, below);
        double above = r.MinY - gap - size.Height;
        if (above >= screen.MinY + margin) return new PointD(x, above);
        return new PointD(x, Math.Min(r.MaxY, screen.MaxY) - 24 - size.Height);
    }

    /// <summary>Where a source of one size goes inside an output of another: as large as fits, centred, aspect kept (even pixels for NV12).</summary>
    public static (int X, int Y, int Width, int Height) FitRect(double srcWidth, double srcHeight, int outWidth, int outHeight)
    {
        if (!(srcWidth > 0) || !(srcHeight > 0) || outWidth <= 0 || outHeight <= 0) return (0, 0, Math.Max(0, outWidth), Math.Max(0, outHeight));
        double k = Math.Min(outWidth / srcWidth, outHeight / srcHeight);
        int w = Math.Min(outWidth, Even(srcWidth * k)), h = Math.Min(outHeight, Even(srcHeight * k));
        int x = (outWidth - w) / 2, y = (outHeight - h) / 2;
        return (x - x % 2, y - y % 2, w, h);
    }

    /// <summary>A dark frame at the recorded size, used when no real frame could be read from the video.</summary>
    public static PixelImage PlaceholderPoster(int width, int height) =>
        PixelImage.Solid(Math.Clamp(width, 2, 8192), Math.Clamp(height, 2, 8192), 28, 28, 33);
}

/// <summary>Countdown choices before a screenshot or recording, in seconds.</summary>
public static class CaptureDelay
{
    public static readonly IReadOnlyList<int> Options = [0, 3, 5, 10];

    /// <summary>Any stored value that isn't one of the options falls back to no delay.</summary>
    public static int Normalized(int seconds) => Options.Contains(seconds) ? seconds : 0;

    public static string Label(int seconds) => seconds == 0 ? "None" : $"{seconds} seconds";
}

/// <summary>A grab point on an adjustable selection (top-left origin).</summary>
public enum SelectionHandle { TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left }

/// <summary>Pure geometry for resizing and moving a selected area before recording starts.</summary>
public static class SelectionAdjust
{
    /// <summary>Smallest side a resized area can have, in device-independent pixels.</summary>
    public const double MinSide = 16;

    public static readonly IReadOnlyList<SelectionHandle> AllHandles = Enum.GetValues<SelectionHandle>();

    public static PointD Point(SelectionHandle h, RectD r) => h switch
    {
        SelectionHandle.TopLeft => new(r.MinX, r.MinY),
        SelectionHandle.Top => new(r.MidX, r.MinY),
        SelectionHandle.TopRight => new(r.MaxX, r.MinY),
        SelectionHandle.Right => new(r.MaxX, r.MidY),
        SelectionHandle.BottomRight => new(r.MaxX, r.MaxY),
        SelectionHandle.Bottom => new(r.MidX, r.MaxY),
        SelectionHandle.BottomLeft => new(r.MinX, r.MaxY),
        _ => new(r.MinX, r.MidY),
    };

    /// <summary>The handle under <paramref name="p"/>: corners first, then anywhere along an edge, within <paramref name="tolerance"/>.</summary>
    public static SelectionHandle? HandleAt(PointD p, RectD r, double tolerance = 8)
    {
        foreach (var h in new[] { SelectionHandle.TopLeft, SelectionHandle.TopRight, SelectionHandle.BottomRight, SelectionHandle.BottomLeft })
        {
            var c = Point(h, r);
            if (Math.Abs(p.X - c.X) <= tolerance && Math.Abs(p.Y - c.Y) <= tolerance) return h;
        }
        bool inX = p.X >= r.MinX - tolerance && p.X <= r.MaxX + tolerance;
        bool inY = p.Y >= r.MinY - tolerance && p.Y <= r.MaxY + tolerance;
        if (inX && Math.Abs(p.Y - r.MinY) <= tolerance) return SelectionHandle.Top;
        if (inX && Math.Abs(p.Y - r.MaxY) <= tolerance) return SelectionHandle.Bottom;
        if (inY && Math.Abs(p.X - r.MinX) <= tolerance) return SelectionHandle.Left;
        if (inY && Math.Abs(p.X - r.MaxX) <= tolerance) return SelectionHandle.Right;
        return null;
    }

    /// <summary>Moves the dragged edges to <paramref name="p"/> (clamped to bounds); opposite edges stay and each side keeps at least <paramref name="minSide"/>.</summary>
    public static RectD Resize(RectD r, SelectionHandle handle, PointD p, RectD bounds, double minSide = MinSide)
    {
        double x = Math.Min(Math.Max(p.X, bounds.MinX), bounds.MaxX);
        double y = Math.Min(Math.Max(p.Y, bounds.MinY), bounds.MaxY);
        double minX = r.MinX, maxX = r.MaxX, minY = r.MinY, maxY = r.MaxY;
        switch (handle)
        {
            case SelectionHandle.TopLeft or SelectionHandle.Left or SelectionHandle.BottomLeft: minX = Math.Min(x, maxX - minSide); break;
            case SelectionHandle.TopRight or SelectionHandle.Right or SelectionHandle.BottomRight: maxX = Math.Max(x, minX + minSide); break;
        }
        switch (handle)
        {
            case SelectionHandle.TopLeft or SelectionHandle.Top or SelectionHandle.TopRight: minY = Math.Min(y, maxY - minSide); break;
            case SelectionHandle.BottomLeft or SelectionHandle.Bottom or SelectionHandle.BottomRight: maxY = Math.Max(y, minY + minSide); break;
        }
        return new RectD(minX, minY, maxX - minX, maxY - minY).Intersect(bounds);
    }

    /// <summary><paramref name="r"/> shifted by (dx, dy), kept inside bounds without changing its size.</summary>
    public static RectD Move(RectD r, double dx, double dy, RectD bounds)
    {
        double x = Math.Min(Math.Max(r.MinX + dx, bounds.MinX), Math.Max(bounds.MinX, bounds.MaxX - r.Width));
        double y = Math.Min(Math.Max(r.MinY + dy, bounds.MinY), Math.Max(bounds.MinY, bounds.MaxY - r.Height));
        return new RectD(x, y, r.Width, r.Height);
    }
}
