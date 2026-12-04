using System.Globalization;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.Core;
using SoftwareBitmap = Windows.Graphics.Imaging.SoftwareBitmap;
using BitmapPixelFormat = Windows.Graphics.Imaging.BitmapPixelFormat;
using BitmapAlphaMode = Windows.Graphics.Imaging.BitmapAlphaMode;
using Windows.Media.FaceAnalysis;
using OcrEngine = Windows.Media.Ocr.OcrEngine;

namespace Pinpoint.App;

internal static class Bitmaps
{
    /// <summary>A frozen BGRA BitmapSource (safe to share across threads).</summary>
    public static BitmapSource ToBitmapSource(PixelImage img)
    {
        var bmp = BitmapSource.Create(img.Width, img.Height, 96, 96, PixelFormats.Bgra32, null, ToBgra(img), img.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    public const long MaxPixels = 250_000_000;

    public static PixelImage FromBitmapSource(BitmapSource src)
    {
        var conv = src.Format == PixelFormats.Bgra32 ? src : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        // A small file can declare an enormous image; refuse rather than allocate gigabytes.
        if ((long)w * h > MaxPixels) throw new ArgumentOutOfRangeException(nameof(src), "The image is too large to open.");
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 2]) = (px[i + 2], px[i]);
        return new PixelImage(w, h, px);
    }

    public static byte[] ToBgra(PixelImage img)
    {
        var px = (byte[])img.Rgba.Clone();
        for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 2]) = (px[i + 2], px[i]);
        return px;
    }

    /// <summary>Puts an image on the clipboard as both a bitmap and PNG (apps that keep transparency read the PNG).</summary>
    public static void CopyToClipboard(PixelImage img)
    {
        var data = new DataObject();
        data.SetImage(ToBitmapSource(img));
        data.SetData("PNG", new MemoryStream(ImageFiles.EncodePng(img)), false);
        Clipboard.SetDataObject(data, true);   // retries internally while another app holds the clipboard
    }

    /// <summary>JPEG bytes (opaque), for recording key frames.</summary>
    public static byte[] EncodeJpeg(PixelImage img, int quality = 80)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 1, 100) };
        encoder.Frames.Add(BitmapFrame.Create(ToBitmapSource(img)));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public static void CopyText(string text)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { Clipboard.SetText(text); return; }
            catch (System.Runtime.InteropServices.COMException) when (attempt < 4) { Thread.Sleep(60); }
        }
    }
}

/// <summary>Windows Imaging Component codec: reads PNG, JPEG, BMP, GIF, TIFF, HEIC (with the extension) and more.</summary>
internal sealed class WicCodec : IImageCodec
{
    public byte[] EncodePng(PixelImage image)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(Bitmaps.ToBitmapSource(image)));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public PixelImage? Decode(byte[] data)
    {
        try
        {
            using var ms = new MemoryStream(data);
            var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            return dec.Frames.Count == 0 ? null : Bitmaps.FromBitmapSource(dec.Frames[0]);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or IOException
                                      or System.Runtime.InteropServices.COMException or OverflowException or OutOfMemoryException)
        {
            return null;
        }
    }
}

/// <summary>Measures text with WPF so the agent places labels where the editor will draw them.</summary>
internal sealed class WpfTextMeasurer : ITextMeasurer
{
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Regular = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public SizeD Measure(string text, double fontSize, bool bold)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? Bold : Regular,
                                   Math.Max(1, fontSize), Brushes.Black, 1.0);
        return new SizeD(ft.WidthIncludingTrailingWhitespace, ft.Height);
    }
}

/// <summary>On-device text recognition (Windows.Media.Ocr) and face detection. Call from a background thread.</summary>
internal sealed class WindowsVision : IVisionEngine
{
    private readonly Lazy<OcrEngine?> _ocr = new(() =>
        OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US")));

    public bool OcrAvailable => _ocr.Value is not null;
    public bool FaceDetectionAvailable => FaceDetector.IsSupported;

    private static SoftwareBitmap ToSoftwareBitmap(PixelImage img) =>
        SoftwareBitmap.CreateCopyFromBuffer(Bitmaps.ToBgra(img).AsBuffer(), BitmapPixelFormat.Bgra8, img.Width, img.Height, BitmapAlphaMode.Premultiplied);

    public IReadOnlyList<RecognizedLine> RecognizeText(PixelImage image)
    {
        var engine = _ocr.Value;
        if (engine is null) return [];
        // Windows OCR rejects images longer than MaxImageDimension; read a scaled copy and map boxes back.
        int max = (int)OcrEngine.MaxImageDimension;
        var (img, scale) = image.Downscaled(max);
        using var bmp = ToSoftwareBitmap(img);
        var result = engine.RecognizeAsync(bmp).AsTask().GetAwaiter().GetResult();
        RectD Map(Windows.Foundation.Rect r) => new(r.X / scale, r.Y / scale, r.Width / scale, r.Height / scale);
        var lines = new List<RecognizedLine>();
        foreach (var line in result.Lines)
        {
            var words = line.Words.Select(w => new Pinpoint.Core.OcrWord(w.Text, Map(w.BoundingRect))).ToList();
            if (words.Count == 0) continue;
            var box = words.Aggregate(RectD.Null, (acc, w) => acc.Union(w.Rect));
            lines.Add(new RecognizedLine(line.Text, box, words));
        }
        return lines;
    }

    public IReadOnlyList<RectD> DetectFaces(PixelImage image)
    {
        if (!FaceDetectionAvailable) return [];
        var (img, scale) = image.Downscaled(2048);
        var detector = FaceDetector.CreateAsync().AsTask().GetAwaiter().GetResult();
        var format = FaceDetector.GetSupportedBitmapPixelFormats().Contains(BitmapPixelFormat.Gray8) ? BitmapPixelFormat.Gray8 : BitmapPixelFormat.Nv12;
        using var color = ToSoftwareBitmap(img);
        using var bmp = SoftwareBitmap.Convert(color, format);
        var faces = detector.DetectFacesAsync(bmp).AsTask().GetAwaiter().GetResult();
        return faces.Select(f => new RectD(f.FaceBox.X / scale, f.FaceBox.Y / scale, f.FaceBox.Width / scale, f.FaceBox.Height / scale)).ToList();
    }
}
