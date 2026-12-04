using Pinpoint.Core;

namespace Pinpoint.Core.Tests;

public sealed class StillCapturePublicationTests
{
    private static Analysis Match(RectD? box = null, string text = "Synthetic label")
    {
        var r = box ?? new RectD(4.2, 5.7, 2.4, 2.3);
        return new Analysis([new OcrLine(text, r)], [new SensitiveRegion(SensitiveKind.Custom, text, r)]);
    }

    [Fact]
    public async Task CopyUsesOnlyFlattenedOpaquePixelsAndSkipsAutomaticNaming()
    {
        var original = TestImages.White(20, 20);
        var result = StillCapturePublication.Prepare(original, true, true, ["Synthetic"], (image, terms) =>
        {
            Assert.Same(original, image);
            Assert.Equal(new[] { "Synthetic" }, terms);
            return Match();
        }, StillCapturePublication.Flatten);
        Assert.Equal(new RectD(1, 2, 9, 9), Assert.Single(result.Annotations).Rect);
        int calls = 0;
        bool copied = result.Copy(image =>
        {
            calls++;
            Assert.NotSame(original, image);
            Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)255), image.GetPixel(1, 2));
            Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), image.GetPixel(1, 1));
        });
        Assert.True(copied);
        Assert.Equal(1, calls);
        Assert.False(result.NeedsReview(copied));
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), original.GetPixel(1, 2));
        await result.NameWithAIAsync(_ => throw new Exception("Protected capture reached provider"));
        Assert.Throws<IOException>(() => result.Copy(_ => throw new IOException()));
        Assert.True(result.NeedsReview(false));
    }

    [Fact]
    public async Task FailuresNeverReachClipboardOrProvider()
    {
        var original = TestImages.White(20, 20);
        Func<PixelImage, IReadOnlyList<string>, Analysis?>[] scans =
        [
            (_, _) => null, (_, _) => throw new IOException(), (_, _) => new Analysis(Match().Lines, []),
            (_, _) => Match(text: " \n"), (_, _) => Match(new RectD(30, 30, 1, 1)),
            (_, _) => Match(new RectD(2, 2, 0, 4)), (_, _) => Match(new RectD(double.NaN, 2, 1, 1)),
        ];
        foreach (var scan in scans)
        {
            int renders = 0;
            var result = StillCapturePublication.Prepare(original, true, true, [], scan, (_, _) => { renders++; return null; });
            Assert.Equal(0, renders);
            await AssertBlocked(result);
        }
        await AssertBlocked(StillCapturePublication.Prepare(original, true, true, [], (_, _) => Match(), (_, _) => null));
        await AssertBlocked(StillCapturePublication.Prepare(original, true, true, [], (_, _) => Match(), (_, _) => throw new IOException()));
        await AssertBlocked(StillCapturePublication.Prepare(original, true, true, [], (_, _) => Match(), (image, _) => image));
    }

    [Fact]
    public void ProtectedStripScanKeepsDetectionsFromBothSidesOfOverlap()
    {
        var original = TestImages.White(20, 1500);
        var vision = new FakeVision(strip => [new("Synthetic", new RectD(5, strip.Height == 1200 ? 1140 : 40, 4, 4), [])]);
        var result = StillCapturePublication.Prepare(original, true, true, ["Synthetic"],
            (image, terms) => Analyzer.AnalyzeForPublication(vision, image, terms), StillCapturePublication.Flatten);

        Assert.Equal(2, vision.Calls);
        Assert.Equal(new double[] { 1137, 1037 }, result.Annotations.Select(mask => mask.Rect.MinY));
        Assert.True(result.Copy(image =>
        {
            Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)255), image.GetPixel(6, 1141));
            Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)255), image.GetPixel(6, 1041));
        }));
    }

    [Fact]
    public async Task ProtectedScanRequiresFaceDetectionEvenWithRecognizableText()
    {
        var original = TestImages.White(20, 20);
        var vision = new FakeVision(_ => [new("Synthetic", new RectD(4, 6, 5, 5), [])], faceDetectionAvailable: false);
        string[] terms = ["Synthetic"];
        Assert.Single(Analyzer.Analyze(vision, original, faces: false, customTerms: terms).Sensitive);
        var result = StillCapturePublication.Prepare(original, true, true, terms,
            (image, words) => Analyzer.AnalyzeForPublication(vision, image, words), StillCapturePublication.Flatten);
        Assert.Empty(result.Annotations);
        await AssertBlocked(result);
    }

    private static async Task AssertBlocked(StillCapturePublication result)
    {
        Assert.False(result.Copy(_ => throw new Exception("Clipboard must remain untouched")));
        Assert.True(result.NeedsReview(false));
        await result.NameWithAIAsync(_ => throw new Exception("Protected capture reached provider"));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ProtectedImportAndSettingOffControls(bool protect, bool copy)
    {
        var original = TestImages.White(20, 20);
        int scans = 0, clipboard = 0, provider = 0;
        var result = StillCapturePublication.Prepare(original, protect, copy, [], (_, _) => { scans++; return Match(); }, StillCapturePublication.Flatten);
        Assert.Equal(protect ? 1 : 0, scans);
        Assert.Equal(copy, result.Copy(image => { Assert.Same(original, image); clipboard++; }));
        await result.NameWithAIAsync(image => { Assert.Same(original, image); provider++; return Task.CompletedTask; });
        Assert.Equal(copy ? 1 : 0, clipboard);
        Assert.Equal(protect ? 0 : 1, provider);
        Assert.False(result.NeedsReview(copy));
    }
}
