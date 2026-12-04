namespace Pinpoint.Core;

public sealed class StillCapturePublication
{
    public bool IsProtected { get; }
    public IReadOnlyList<Annotation> Annotations { get; }
    public PixelImage? Image { get; }
    private readonly bool _copyRequested;

    private StillCapturePublication(bool protect, IReadOnlyList<Annotation> annotations, PixelImage? image, bool copyRequested) =>
        (IsProtected, Annotations, Image, _copyRequested) = (protect, annotations, image, copyRequested);

    public static StillCapturePublication Unprotected(PixelImage image, bool copyRequested = false) =>
        new(false, [], image, copyRequested);

    public static StillCapturePublication Prepare(PixelImage original, bool protect, bool copyRequested, IReadOnlyList<string> terms,
        Func<PixelImage, IReadOnlyList<string>, Analysis?> scan, Func<PixelImage, IReadOnlyList<Annotation>, PixelImage?> render)
    {
        if (!protect) return Unprotected(original, copyRequested);
        var blocked = new StillCapturePublication(true, [], null, copyRequested);
        try
        {
            var analysis = scan(original, terms);
            if (analysis is null || analysis.Sensitive.Count == 0 || !analysis.Lines.Any(l => !string.IsNullOrWhiteSpace(l.Text)))
                return blocked;

            var bounds = RectD.FromSize(original.Size);
            var annotations = new List<Annotation>();
            foreach (var region in analysis.Sensitive)
            {
                var r = region.Rect;
                if (!double.IsFinite(r.X) || !double.IsFinite(r.Y) || !double.IsFinite(r.MaxX) || !double.IsFinite(r.MaxY)
                    || r.IsEmpty || r.Intersect(bounds).IsEmpty) return blocked;
                double pad = Math.Max(3, r.Height * 0.15);
                var padded = r.Inset(-pad, -pad);
                if (!double.IsFinite(padded.X) || !double.IsFinite(padded.Y)
                    || !double.IsFinite(padded.MaxX) || !double.IsFinite(padded.MaxY)) return blocked;
                var box = padded.Integral.Intersect(bounds);
                if (box.IsEmpty) return blocked;
                annotations.Add(new Annotation(AnnotationKind.Redact, box.Origin, new PointD(box.MaxX, box.MaxY), Rgba.Black, 0));
            }
            var rendered = render(original, annotations);
            if (rendered is null || ReferenceEquals(rendered, original) || ReferenceEquals(rendered.Rgba, original.Rgba)
                || rendered.Size != original.Size) return blocked;
            return new StillCapturePublication(true, annotations, rendered, copyRequested);
        }
        catch (Exception) { return blocked; }
    }

    public static PixelImage Flatten(PixelImage original, IReadOnlyList<Annotation> masks)
    {
        var flattened = original.Clone();
        foreach (var mask in masks) flattened.FillRect(mask.Rect, 0, 0, 0);
        return flattened;
    }

    public bool Copy(Action<PixelImage> write)
    {
        if (!_copyRequested || Image is not { } image) return false;
        write(image);
        return true;
    }

    public bool NeedsReview(bool copied) => IsProtected && (Image is null || (_copyRequested && !copied));

    public Task NameWithAIAsync(Func<PixelImage, Task> name) => !IsProtected && Image is { } image ? name(image) : Task.CompletedTask;
}
