using Pinpoint.Core;

namespace Pinpoint.Core.Tests;

public class ScrollStitcherTests
{
    private int _width = 60;

    /// <summary>Grey rows: random noise, with a blank white row every 7th row like line spacing in a page.</summary>
    private byte[][] Page(int rows)
    {
        ulong seed = 42;
        return Enumerable.Range(0, rows).Select(y => Enumerable.Range(0, _width).Select(_ =>
        {
            if (y % 7 == 0) return (byte)255;
            seed = unchecked(seed * 6_364_136_223_846_793_005UL + 1_442_695_040_888_963_407UL);
            return unchecked((byte)(seed >> 33));
        }).ToArray()).ToArray();
    }

    private byte[][] Bars(int rows, int a, int b) =>
        Enumerable.Range(0, rows).Select(y => Enumerable.Range(0, _width).Select(x => (byte)((x * a + y * b) % 256)).ToArray()).ToArray();

    private PixelImage Image(IEnumerable<byte[]> rows)
    {
        var list = rows.ToList();
        var bytes = list.SelectMany(r => r.SelectMany(v => new[] { v, v, v, (byte)255 })).ToArray();
        return new PixelImage(_width, list.Count, bytes);
    }

    private static byte[][] Grey(PixelImage img) =>
        Enumerable.Range(0, img.Height).Select(y => Enumerable.Range(0, img.Width).Select(x => img.Rgba[(y * img.Width + x) * 4]).ToArray()).ToArray();

    private static void SameRows(IEnumerable<byte[]> expected, byte[][] actual) =>
        Assert.Equal(expected.Select(Convert.ToHexString), actual.Select(Convert.ToHexString));

    private static bool Moved(ScrollStitcher.Step s) => s.Kind == ScrollStitcher.StepKind.Added;

    [Fact]
    public void StitchesScrolledFramesWithStickyHeaderAndFooterOnce()
    {
        var p = Page(600);
        var header = Bars(20, 7, 13);
        var footer = Bars(10, 3, 29);
        PixelImage View(int offset) => Image(header.Concat(p[offset..(offset + 90)]).Concat(footer));
        var s = new ScrollStitcher();
        Assert.Equal(ScrollStitcher.Step.Started, s.Add(View(0)));
        Assert.Equal(ScrollStitcher.Step.Unchanged, s.Add(View(0)));
        Assert.True(Moved(s.Add(View(25))));
        Assert.True(Moved(s.Add(View(60))));
        Assert.Equal(ScrollStitcher.Step.Added(0), s.Add(View(30)));   // scrolled back up: nothing new
        Assert.True(Moved(s.Add(View(100))));
        Assert.True(Moved(s.Add(View(170))));
        Assert.Equal(ScrollStitcher.Step.LostTrack, s.Add(View(500)));  // too far in one go
        Assert.True(Moved(s.Add(View(240))));                           // back in range of the last good frame
        Assert.Equal(20 + 330 + 10, s.Height);
        SameRows(header.Concat(p[0..330]).Concat(footer), Grey(s.MakeImage()!));
    }

    [Fact]
    public void SingleFrameComesBackUnchanged()
    {
        var rows = Page(80);
        var s = new ScrollStitcher();
        Assert.Null(s.MakeImage());
        s.Add(Image(rows));
        SameRows(rows, Grey(s.MakeImage()!));
    }

    [Fact]
    public void StopsAtSizeLimit()
    {
        var p = Page(400);
        var s = new ScrollStitcher(new ScrollStitcher.Options(MaxPixels: _width * 150));
        s.Add(Image(p[0..100]));
        Assert.Equal(ScrollStitcher.Step.Full, s.Add(Image(p[60..160])));
        Assert.Equal(ScrollStitcher.Step.Full, s.Add(Image(p[90..190])));
        Assert.Equal(150, s.MakeImage()!.Height);
    }

    [Fact]
    public void NarrowRegionStillMatchesDespiteScrollbarMargin()
    {
        _width = 30;
        var p = Page(300);
        var s = new ScrollStitcher(new ScrollStitcher.Options(ScrollbarMargin: 40));
        s.Add(Image(p[0..100]));
        Assert.NotEqual(ScrollStitcher.Step.LostTrack, s.Add(Image(p[30..130])));
        SameRows(p[0..130], Grey(s.MakeImage()!));
    }

    [Fact]
    public void DifferentSizedFrameLosesTrack()
    {
        var s = new ScrollStitcher();
        s.Add(Image(Page(50)));
        _width = 40;
        Assert.Equal(ScrollStitcher.Step.LostTrack, s.Add(Image(Page(50))));
    }
}

public class UIRegionTests
{
    /// <summary>Synthetic app window: toolbar band, left sidebar, content area with a dialog box, status bar.</summary>
    private static PixelImage MakeWindow()
    {
        var img = PixelImage.Solid(1000, 700, 255, 255, 255);
        void Fill(RectD r, double g) { byte v = (byte)Math.Round(g * 255); img.FillRect(r, v, v, v); }
        Fill(new RectD(0, 0, 1000, 60), 0.85);      // toolbar
        Fill(new RectD(0, 60, 220, 610), 0.93);     // sidebar
        Fill(new RectD(0, 670, 1000, 30), 0.8);     // status bar
        Fill(new RectD(420, 250, 360, 200), 0.75);  // dialog inside content
        return img;
    }

    [Fact]
    public void FindsToolbarSidebarAndDialog()
    {
        var root = UIRegionDetector.Detect(MakeWindow(), new RectD(0, 0, 1000, 700));
        Assert.True(root.Count > 4);
        var toolbar = root.PathTo(new PointD(500, 30))[^1];
        Assert.InRange(toolbar.MinY, -3, 3);
        Assert.InRange(toolbar.Height, 56, 64);
        var sidebar = root.PathTo(new PointD(100, 300))[^1];
        Assert.InRange(sidebar.Width, 216, 224);
        Assert.InRange(sidebar.MinY, 57, 65);
        var path = root.PathTo(new PointD(600, 350));
        var dialog = path[^1];
        Assert.InRange(dialog.Width, 354, 366);
        Assert.InRange(dialog.Height, 194, 206);
        Assert.True(path.Count >= 3, "window > content > ... > dialog, so scrolling can step out");
    }

    [Fact]
    public void PlainImageHasNoChildren() =>
        Assert.Empty(UIRegionDetector.Detect(PixelImage.Solid(300, 200, 255, 255, 255), new RectD(0, 0, 300, 200)).Children);

    [Fact]
    public void LargeWindowIsAnalysedDownscaledButReportedInImagePixels()
    {
        var big = MakeWindow().Resized(2000, 1400);
        var root = UIRegionDetector.Detect(big, new RectD(0, 0, 2000, 1400));
        var toolbar = root.PathTo(new PointD(1000, 60))[^1];
        Assert.InRange(toolbar.Height, 110, 130);
    }
}
