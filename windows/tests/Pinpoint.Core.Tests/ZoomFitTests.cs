using Pinpoint.Core;

namespace Pinpoint.Core.Tests;

public class ZoomFitTests
{
    private static readonly SizeD View = new(1000, 700);

    [Theory]
    [InlineData(2000, 1200, 1, 0.5)]            // ordinary screenshot: fits whole
    [InlineData(300, 200, 1, 1)]                // small image: not enlarged past the cap
    [InlineData(1200, 9000, 1, 1000.0 / 1200)]  // tall scrolling capture: fits its width and scrolls
    [InlineData(800, 6000, 0.5, 0.5)]           // narrow tall capture: keeps actual pixels
    [InlineData(12000, 900, 1, 700.0 / 900)]    // wide capture: fits its height and scrolls sideways
    [InlineData(1000, 1050, 1, 700.0 / 1050)]   // somewhat tall, not a strip: still fits whole
    public void FitsLikeTheEditorShould(double w, double h, double max, double expected) =>
        Assert.Equal(expected, ZoomFit.Scale(new SizeD(w, h), View, max), 6);

    [Fact]
    public void EmptySizesFallBackToTheCap()
    {
        Assert.Equal(1, ZoomFit.Scale(new SizeD(0, 0), View, 1));
        Assert.Equal(1, ZoomFit.Scale(new SizeD(10, 10), new SizeD(0, 0), 1));
    }
}
