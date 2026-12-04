using System.Net;
using Pinpoint.Core;

namespace Pinpoint.Core.Tests;

internal static class TestImages
{
    public static PixelImage White(int width = 800, int height = 600) => PixelImage.Solid(width, height, 255, 255, 255);
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pinpoint-test-{Guid.NewGuid():N}");
    public TempDir() { Directory.CreateDirectory(Path); }
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

/// <summary>Answers every request from a handler, so client network paths run without the internet.</summary>
internal sealed class StubHandler(Func<HttpRequestMessage, (int Code, string Body)> handler) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var (code, body) = handler(request);
        return Task.FromResult(new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(body) });
    }
}

/// <summary>Fake OCR: returns fixed lines (in image pixels of whatever it's given), optionally per strip.</summary>
internal sealed class FakeVision(Func<PixelImage, IReadOnlyList<RecognizedLine>> lines, IReadOnlyList<RectD>? faces = null,
    bool faceDetectionAvailable = true) : IVisionEngine
{
    public bool FaceDetectionAvailable => faceDetectionAvailable;
    public int Calls { get; private set; }
    public IReadOnlyList<RecognizedLine> RecognizeText(PixelImage image) { Calls++; return lines(image); }
    public IReadOnlyList<RectD> DetectFaces(PixelImage image) => faces ?? [];
}
