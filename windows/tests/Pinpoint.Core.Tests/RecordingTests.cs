using System.Text.Json;
using Pinpoint.Core;

namespace Pinpoint.Core.Tests;

public class RecordingGeometryTests
{
    [Fact]
    public void EvenAndCappedPixelSizes()
    {
        Assert.Equal((800, 600), RecordingGeometry.EvenPixelSize(801, 600.7));
        Assert.Equal((2, 2), RecordingGeometry.EvenPixelSize(1, double.NaN));
        Assert.Equal((3024, 1964), RecordingGeometry.EvenPixelSize(3024, 1964));
        Assert.Equal((1920, 1240), RecordingGeometry.CappedPixelSize(3456, 2234));
        Assert.Equal((768, 1920), RecordingGeometry.CappedPixelSize(1200, 3000));
        Assert.Equal((1600, 900), RecordingGeometry.CappedPixelSize(1601, 900));
        Assert.Equal((2, 10), RecordingGeometry.CappedPixelSize(double.NaN, 10));
    }

    [Fact]
    public void FileNameAndDelayOptions()
    {
        Assert.Equal("Recording 1970-01-01 at 00.00.00.mp4", RecordingGeometry.FileName(DateTime.UnixEpoch, TimeZoneInfo.Utc));
        Assert.Equal([0, 3, 5, 10], CaptureDelay.Options);
        Assert.Equal(0, CaptureDelay.Normalized(7));
        Assert.Equal(5, CaptureDelay.Normalized(5));
        Assert.Equal("None", CaptureDelay.Label(0));
        Assert.Equal("3 seconds", CaptureDelay.Label(3));
    }

    [Fact]
    public void ControlOriginPrefersBelowThenAboveThenInside()
    {
        // Top-left origin: "below" means a larger y than the recorded rect.
        var screen = new RectD(0, 0, 1440, 875);
        var size = new SizeD(160, 36);
        Assert.Equal(new PointD(520, 610), RecordingGeometry.ControlOrigin(new RectD(400, 300, 400, 300), size, screen));
        Assert.Equal(new PointD(520, 519), RecordingGeometry.ControlOrigin(new RectD(400, 565, 400, 300), size, screen));
        Assert.Equal(new PointD(640, 815), RecordingGeometry.ControlOrigin(screen, size, screen));
        Assert.Equal(4, RecordingGeometry.ControlOrigin(new RectD(0, 300, 40, 100), size, screen).X);
    }

    [Fact]
    public void FitRectLetterboxesAndKeepsEvenPixels()
    {
        Assert.Equal((0, 0, 1920, 1080), RecordingGeometry.FitRect(3840, 2160, 1920, 1080));
        Assert.Equal((420, 0, 1080, 1080), RecordingGeometry.FitRect(500, 500, 1920, 1080));
        Assert.Equal((0, 140, 1000, 500), RecordingGeometry.FitRect(1001, 500.5, 1000, 780));
        Assert.Equal((0, 0, 640, 480), RecordingGeometry.FitRect(0, 10, 640, 480));
    }

    [Fact]
    public void PlaceholderPosterIsClampedAndDark()
    {
        var p = RecordingGeometry.PlaceholderPoster(1, 99999);
        Assert.Equal((2, 8192), (p.Width, p.Height));
        Assert.Equal((28, 28, 33, 255), ((int)p.GetPixel(0, 0).R, (int)p.GetPixel(0, 0).G, (int)p.GetPixel(0, 0).B, (int)p.GetPixel(0, 0).A));
    }
}

public class SelectionAdjustTests
{
    private static readonly RectD R = new(100, 100, 200, 100);
    private static readonly RectD Bounds = new(0, 0, 1000, 800);

    [Fact]
    public void HandleHitTesting()
    {
        Assert.Equal(SelectionHandle.TopLeft, SelectionAdjust.HandleAt(new PointD(103, 98), R));
        Assert.Equal(SelectionHandle.BottomRight, SelectionAdjust.HandleAt(new PointD(300, 200), R));
        Assert.Equal(SelectionHandle.Top, SelectionAdjust.HandleAt(new PointD(180, 104), R));
        Assert.Equal(SelectionHandle.Right, SelectionAdjust.HandleAt(new PointD(297, 150), R));
        Assert.Null(SelectionAdjust.HandleAt(new PointD(200, 150), R));
        Assert.Null(SelectionAdjust.HandleAt(new PointD(50, 50), R));
        Assert.Equal(8, SelectionAdjust.AllHandles.Count);
    }

    [Fact]
    public void ResizeMovesOnlyDraggedEdges()
    {
        Assert.Equal(new RectD(100, 100, 300, 100), SelectionAdjust.Resize(R, SelectionHandle.Right, new PointD(400, 999), Bounds));
        Assert.Equal(new RectD(50, 60, 250, 140), SelectionAdjust.Resize(R, SelectionHandle.TopLeft, new PointD(50, 60), Bounds));
        Assert.Equal(new RectD(100, 100, 200, 700), SelectionAdjust.Resize(R, SelectionHandle.Bottom, new PointD(0, 2000), Bounds));
    }

    [Fact]
    public void ResizeKeepsMinimumSideAndBounds()
    {
        Assert.Equal(new RectD(284, 100, 16, 100), SelectionAdjust.Resize(R, SelectionHandle.Left, new PointD(900, 150), Bounds));
        Assert.Equal(new RectD(0, 0, 300, 200), SelectionAdjust.Resize(R, SelectionHandle.TopLeft, new PointD(-50, -50), Bounds));
    }

    [Fact]
    public void MoveStaysInsideBounds()
    {
        Assert.Equal(new RectD(110, 80, 200, 100), SelectionAdjust.Move(R, 10, -20, Bounds));
        Assert.Equal(new RectD(800, 0, 200, 100), SelectionAdjust.Move(R, 5000, -5000, Bounds));
    }
}

public class RecordingHandoffTests
{
    private static byte[] Sig(byte v) => Enumerable.Repeat(v, 16).ToArray();

    [Fact]
    public void SegmentsSplitOnGapsAndLength()
    {
        var words = new List<TranscriptWord>
        {
            new("Click", 0, 0.4), new("save", 0.5, 0.4), new("Then", 3, 0.3), new(" ", 3.4, 0.1),
        };
        words.AddRange(Enumerable.Range(0, 20).Select(i => new TranscriptWord($"w{i}", 10 + i, 0.5)));
        var segs = RecordingHandoff.Segments(words);
        Assert.Equal(new TranscriptSegment(0, 0.9, "Click save"), segs[0]);
        Assert.Equal("Then", segs[1].Text);
        Assert.Equal(4, segs.Count);
        Assert.All(segs.Skip(2), s => Assert.True(s.End - s.Start <= 12));
        Assert.Empty(RecordingHandoff.Segments([]));
    }

    [Fact]
    public void DistanceAndSignature()
    {
        Assert.Equal(0, RecordingHandoff.Distance(Sig(0), Sig(0)));
        Assert.Equal(1, RecordingHandoff.Distance(Sig(0), Sig(255)));
        Assert.Equal(1, RecordingHandoff.Distance(Sig(0), []));
        var s = RecordingHandoff.Signature(TestImages.White(64, 40));
        Assert.Equal(256, s.Length);
        Assert.Equal(0, RecordingHandoff.Distance(s, RecordingHandoff.Signature(TestImages.White(64, 40))));
        Assert.True(RecordingHandoff.Distance(s, RecordingHandoff.Signature(PixelImage.Solid(64, 40, 0, 0, 0))) > 0.9);
    }

    [Fact]
    public void PickKeyFramesFirstLastAndChanges()
    {
        var samples = Enumerable.Range(0, 21).Select(i => new FrameSample(i, Sig(i >= 8 ? (byte)200 : (byte)10))).ToList();
        Assert.Equal([0, 8, 20], RecordingHandoff.PickKeyFrames(samples, []));
    }

    [Fact]
    public void PickKeyFramesSpacingCapAndSpeechAnchors()
    {
        var flicker = Enumerable.Range(0, 101)
            .Select(i => new FrameSample(i * 0.5, Sig(i % 2 == 0 ? (byte)0 : (byte)Math.Min(255, 20 + i * 2)))).ToList();
        var times = RecordingHandoff.PickKeyFrames(flicker, [], maxCount: 10);
        Assert.Equal(10, times.Count);
        Assert.Contains(0.0, times);
        Assert.Contains(50.0, times);
        Assert.All(times.Zip(times.Skip(1)), p => Assert.True(p.Second - p.First >= 2));

        var still = Enumerable.Range(0, 31).Select(i => new FrameSample(i, Sig(50))).ToList();
        Assert.Equal([0, 10, 21, 30], RecordingHandoff.PickKeyFrames(still, [10.2, 11, 20.6]));
        Assert.Empty(RecordingHandoff.PickKeyFrames([], [1]));
    }

    [Fact]
    public void TimestampAndFrameName()
    {
        Assert.Equal("0:00", RecordingHandoff.Timestamp(0));
        Assert.Equal("1:12", RecordingHandoff.Timestamp(72.9));
        Assert.Equal("1:02:05", RecordingHandoff.Timestamp(3725));
        Assert.Equal("0001-0-12.jpg", RecordingHandoff.FrameFileName(0, 12.4));
    }

    private static HandoffRecord Bug => new()
    {
        Name = "Bug", App = "Edge", Duration = 30,
        Segments = [new(12, 18, "This button does nothing")],
        Frames = [new(0, "0001-0-00.jpg"), new(12, "0002-0-12.jpg")],
    };

    [Fact]
    public void MarkdownInterleavesByTime()
    {
        var md = RecordingHandoff.Markdown(Bug, @"C:\Users\me\my cap\frames", @"C:\Users\me\my cap\recording.mp4");
        Assert.Contains("- App: Edge", md);
        Assert.Contains("- Length: 0:30", md);
        int frame = md.IndexOf("**0:12** ![Screen at 0:12](<C:/Users/me/my cap/frames/0002-0-12.jpg>)", StringComparison.Ordinal);
        int speech = md.IndexOf("**0:12–0:18** \"This button does nothing\"", StringComparison.Ordinal);
        Assert.True(frame >= 0 && speech > frame);
        Assert.DoesNotContain("No transcript", md);
        Assert.Contains("](frames/0001-0-00.jpg)", RecordingHandoff.Markdown(Bug, "frames", "recording.mp4"));
    }

    [Fact]
    public void MarkdownExplainsMissingTranscript()
    {
        var r = new HandoffRecord { Name = "Quiet", Duration = 5, Frames = [new(0, "0001-0-00.jpg")], TranscriptNote = TranscriptNotes.NoAudio };
        var md = RecordingHandoff.Markdown(r, "frames", "recording.mp4");
        Assert.Contains("> No transcript: the recording has no audio.", md);
        Assert.DoesNotContain("App:", md);
        var silent = new HandoffRecord { Name = "Quiet", Duration = 5 };
        Assert.Contains("Nothing was said", RecordingHandoff.Markdown(silent, "frames", "v.mp4"));
    }

    [Fact]
    public void RecordRoundTripsWithMacKeys()
    {
        var json = JsonSerializer.Serialize(Bug, StoreJson.Options);
        Assert.Contains("\"transcriptNote\"", JsonSerializer.Serialize(Bug with { TranscriptNote = "x" }, StoreJson.Options));
        Assert.DoesNotContain("transcriptNote", json);
        Assert.True(Bug.ContentEquals(JsonSerializer.Deserialize<HandoffRecord>(json, StoreJson.Options)!));
        // As the macOS app writes it (sorted keys, nil omitted).
        const string mac = """{"app":"Safari","duration":1,"frames":[{"file":"f.jpg","time":0}],"name":"A","segments":[{"end":1,"start":0,"text":"hi"}]}""";
        var back = JsonSerializer.Deserialize<HandoffRecord>(mac, StoreJson.Options)!;
        Assert.Equal("Safari", back.App);
        Assert.Equal(new KeyFrame(0, "f.jpg"), back.Frames[0]);
        Assert.Equal(new TranscriptSegment(0, 1, "hi"), back.Segments[0]);
        Assert.Null(back.TranscriptNote);
    }
}

public class RecordingLibraryTests
{
    private static string FakeVideo(TempDir dir, int bytes = 64)
    {
        var path = Path.Combine(dir.Path, $"src-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(path, Enumerable.Repeat((byte)7, bytes).ToArray());
        return path;
    }

    private static string[] Entries(string dir) => Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName).OfType<string>().Order().ToArray();

    [Fact]
    public void ReadsRecordingMetaWrittenByTheMacApp()
    {
        const string mac = """{"aiNamed":false,"annotations":[],"created":"2026-11-30T14:05:33Z","height":1240,"id":"6F9619FF-8B86-D011-B42D-00C04FC964FF","modified":"2026-11-30T14:05:33Z","name":"Recording","ocrText":"","tags":[],"video":"recording.mp4","width":1920}""";
        var m = JsonSerializer.Deserialize<CaptureMeta>(mac, StoreJson.Options)!;
        Assert.True(m.IsRecording);
        Assert.Equal("recording.mp4", m.Video);
        var json = JsonSerializer.Serialize(m, StoreJson.Options);
        Assert.Contains("\"video\": \"recording.mp4\"", json);
        Assert.DoesNotContain("isRecording", json);
    }

    [Fact]
    public void OldMetaWithoutVideoStillDecodes()
    {
        var json = JsonSerializer.Serialize(new CaptureMeta("Old", 10, 10), StoreJson.Options);
        Assert.DoesNotContain("\"video\"", json);
        var back = JsonSerializer.Deserialize<CaptureMeta>(json, StoreJson.Options)!;
        Assert.Null(back.Video);
        Assert.False(back.IsRecording);
    }

    [Fact]
    public void CreateRecordingMovesVideoAndWritesPoster()
    {
        using var lib = new TempDir();
        using var src = new TempDir();
        var store = new LibraryStore(lib.Path);
        var video = FakeVideo(src);
        var meta = store.CreateRecording(video, TestImages.White(320, 200), 640, 400, "Demo", "Explorer");
        Assert.False(File.Exists(video));
        Assert.Equal("recording.mp4", meta.Video);
        Assert.Equal(320, meta.Width);
        Assert.NotNull(store.Original(meta.Id));
        Assert.True(File.Exists(store.ThumbPath(meta.Id)));
        Assert.Equal("recording.mp4", store.Meta(meta.Id)!.Video);
        Assert.Equal("recording.mp4", Path.GetFileName(store.VideoPath(meta.Id)));
        Assert.Equal([meta.Id], store.LoadAll().Select(m => m.Id));
        Assert.Equal([LibraryStore.FolderName(meta.Id)], Entries(lib.Path));
    }

    [Fact]
    public void CreateRecordingWithoutPosterWritesPlaceholder()
    {
        using var lib = new TempDir();
        using var src = new TempDir();
        var store = new LibraryStore(lib.Path);
        var meta = store.CreateRecording(FakeVideo(src), null, 640, 400);
        var original = store.Original(meta.Id)!;
        Assert.Equal((640, 400), (original.Width, original.Height));
    }

    [Fact]
    public void CreateRecordingRejectsMissingOrEmptySource()
    {
        using var lib = new TempDir();
        using var src = new TempDir();
        var store = new LibraryStore(lib.Path);
        Assert.Throws<LibraryException>(() => store.CreateRecording(Path.Combine(src.Path, "none.mp4"), null, 10, 10));
        Assert.Throws<LibraryException>(() => store.CreateRecording(FakeVideo(src, 0), null, 10, 10));
        Assert.Empty(Entries(lib.Path));
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void SharePathPicksVideoForRecordingsAndHandoffPaths()
    {
        using var lib = new TempDir();
        using var src = new TempDir();
        var store = new LibraryStore(lib.Path);
        var shot = store.Create(TestImages.White(50, 50));
        var rec = store.CreateRecording(FakeVideo(src), null, 20, 20);
        Assert.Equal(store.OriginalPath(shot.Id), store.SharePath(shot.Id));
        Assert.Null(store.VideoPath(shot.Id));
        Assert.Equal("recording.mp4", Path.GetFileName(store.SharePath(rec.Id)));
        Assert.Equal(Path.Combine(store.Folder(rec.Id), "handoff"), store.HandoffFolder(rec.Id));
        Assert.Equal("handoff.md", Path.GetFileName(store.HandoffMarkdownPath(rec.Id)));
        Assert.Equal("handoff.json", Path.GetFileName(store.HandoffRecordPath(rec.Id)));
        Assert.Equal("handoff", Path.GetFileName(Path.GetDirectoryName(store.HandoffMarkdownPath(rec.Id))));
    }

    [Fact]
    public void VideoPathRejectsNamesOutsideTheFolder()
    {
        using var lib = new TempDir();
        var store = new LibraryStore(lib.Path);
        var shot = store.Create(TestImages.White(10, 10));
        File.WriteAllText(Path.Combine(lib.Path, "outside.mp4"), "x");
        File.WriteAllText(Path.Combine(store.Folder(shot.Id), "run.bat"), "x");
        foreach (var name in new[] { "../outside.mp4", "C:outside.mp4", "run.bat", "recording.mp4:stream", "" })
        {
            store.WriteMeta(store.Meta(shot.Id)! with { Video = name });
            Assert.Null(store.VideoPath(shot.Id));
        }
    }
}

public class AudioMixTests
{
    private static float[] Tone(int frames, float v) => Enumerable.Repeat(v, frames * 2).ToArray();

    [Fact]
    public void SourcesMixAtTheirClockPositions()
    {
        var mix = new AudioMixer(48000);
        var system = new AudioMixer.Source();
        var mic = new AudioMixer.Source();
        mix.Write(mic, Tone(480, 0.25f), nowFrame: 480);
        mix.Write(system, Tone(480, 0.5f), nowFrame: 480);
        var out1 = mix.Read(480);
        Assert.Equal(960, out1.Length);
        Assert.All(out1, v => Assert.Equal(0.75f, v, 4));
        Assert.Equal(480, mix.Emitted);
    }

    [Fact]
    public void QuietSourceLeavesSilenceInsteadOfPullingSoundEarlier()
    {
        var mix = new AudioMixer(48000);
        var system = new AudioMixer.Source();
        mix.Write(system, Tone(480, 0.5f), nowFrame: 480);
        // Nothing played for 0.5 s, then sound resumes: it belongs at 24480, not right after the first chunk.
        mix.Write(system, Tone(480, 0.5f), nowFrame: 24960);
        var all = mix.Read(24960);
        Assert.Equal(0.5f, all[0]);
        Assert.Equal(0f, all[480 * 2]);
        Assert.Equal(0f, all[24479 * 2]);
        Assert.Equal(0.5f, all[24480 * 2]);
    }

    [Fact]
    public void SmallJitterStaysContiguousAndLateFramesAreDropped()
    {
        var mix = new AudioMixer(48000);
        var mic = new AudioMixer.Source();
        mix.Write(mic, Tone(480, 0.1f), nowFrame: 480);
        mix.Write(mic, Tone(480, 0.2f), nowFrame: 1000);  // 40 frames late: still placed right after the first chunk

        var a = mix.Read(960);
        Assert.Equal(0.2f, a[480 * 2], 4);
        mix.Write(new AudioMixer.Source(), Tone(10, 0.9f), nowFrame: 10);   // a source joining with already-read audio: ignored
        Assert.All(mix.Read(970), v => Assert.Equal(0f, v));
        Assert.Empty(mix.Read(900));
    }

    [Fact]
    public void SourceAheadOfTheClockEasesBack()
    {
        var mix = new AudioMixer(48000 * 4);
        var mic = new AudioMixer.Source();
        // The first chunk arrived 100 ms late, so later on-time chunks find the source 100 ms ahead.
        mix.Write(mic, Tone(2400, 0.1f), nowFrame: 2400 + 4800);
        long ahead = 0;
        for (int k = 1; k <= 40; k++) mix.Write(mic, Tone(2400, 0.1f), nowFrame: 2400 + 4800 + k * 2400 - 4800);
        // Each chunk drops at most an eighth, and it stops once within the soft lead.
        var audio = mix.Read(48000 * 3);
        int last = Array.FindLastIndex(audio, v => v != 0) / 2 + 1;
        ahead = last - (2400 + 41 * 2400);
        Assert.InRange(ahead, 0, AudioMixer.SoftLead + 300);
        // Hopelessly far ahead (fast device clock): the chunk is dropped.
        var other = new AudioMixer.Source();
        mix.Write(other, Tone(100, 0.5f), nowFrame: 48000 * 3 + 100);
        mix.Write(other, Tone(100, 0.5f), nowFrame: 48000 * 3 + 100 - AudioMixer.MaxLead - 200);
        Assert.Equal(100, mix.Read(48000 * 3 + 400).Count(v => v == 0.5f) / 2);
    }

    [Fact]
    public void ConvertsCaptureFormatsToStereo()
    {
        var pcm16 = new byte[] { 0x00, 0x40, 0x00, 0xC0 };                // mono: 0.5, -0.5
        Assert.Equal([0.5f, 0.5f, -0.5f, -0.5f], AudioMath.ToStereoFloat(pcm16, 1, 16, false));
        var f32 = BitConverter.GetBytes(0.25f).Concat(BitConverter.GetBytes(-1f)).Concat(BitConverter.GetBytes(0.75f)).ToArray();
        var mixed = AudioMath.ToStereoFloat(f32, 3, 32, true);                     // the centre goes into both sides
        Assert.Equal(0.25f + 0.75f * 0.7071f, mixed[0], 4);
        Assert.Equal(-1f + 0.75f * 0.7071f, mixed[1], 4);
        var pcm24 = new byte[] { 0x00, 0x00, 0x40, 0x00, 0x00, 0xC0 };
        Assert.Equal([0.5f, -0.5f], AudioMath.ToStereoFloat(pcm24, 2, 24, false));
        Assert.Empty(AudioMath.ToStereoFloat(pcm16, 0, 16, false));
        Assert.Equal(new byte[] { 0xFF, 0x7F, 0x01, 0x80, 0, 0 }, AudioMath.ToPcm16([2f, -1f, float.NaN]));
    }

    [Fact]
    public void ResamplesAcrossChunksWithoutDrift()
    {
        var r = new LinearResampler(44100);
        int total = 0;
        for (int i = 0; i < 10; i++) total += r.Process(Tone(4410, 0.3f)).Length / 2;
        Assert.InRange(total, 47990, 48010);
        Assert.Equal(Tone(10, 0.1f), new LinearResampler(48000).Process(Tone(10, 0.1f)));
        // 48 kHz mono in odd-sized chunks to 16 kHz: 60 s stays 60 s.
        var speech = new LinearResampler(48000, 16000, 1);
        long n = 0;
        for (int i = 0; i < 2813; i++) n += speech.Process(new float[1024]).Length;
        Assert.InRange(n, 2813L * 1024 / 3 - 2, 2813L * 1024 / 3 + 2);
        var ramp = new LinearResampler(1000, 2000, 1).Process([0f, 1f, 2f]);
        Assert.Equal([0f, 0.5f, 1f, 1.5f, 2f], ramp);
    }

    [Fact]
    public void MonoForSpeechAndNormalize()
    {
        var stereo = Enumerable.Range(0, 1600).SelectMany(_ => new[] { 0.2f, 0.0f }).ToArray();
        var mono = AudioMath.ToMono(stereo, 2);
        Assert.Equal(1600, mono.Length);
        Assert.All(mono, v => Assert.Equal(0.1f, v, 4));
        Assert.Equal(9f, AudioMath.Normalize(mono), 3);
        Assert.Equal(0.9f, mono.Max(), 3);
        var loud = new[] { 0.8f, -0.7f };
        Assert.Equal(1f, AudioMath.Normalize(loud));
        Assert.Equal(1f, AudioMath.Normalize(new float[10]));
        Assert.Empty(AudioMath.ToMono(stereo, 0));
    }
}

public class TranscriptModelTests
{
    private sealed class BytesHandler(byte[] body, int code = 200) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)code) { Content = new ByteArrayContent(body), RequestMessage = request });
        }
    }

    private static TranscriptModelInfo Model(byte[] body, string? sha = null) => new("m.bin", new Uri("https://example.test/m.bin"), body.Length,
        sha ?? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(body)).ToLowerInvariant());

    [Fact]
    public void PinnedModelIsHttpsWithKnownChecksum()
    {
        var m = TranscriptModelInfo.Base;
        Assert.Equal("https", m.Url.Scheme);
        Assert.Contains("/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/", m.Url.AbsoluteUri);
        Assert.Equal(64, m.Sha256.Length);
        Assert.Equal("148 MB", m.SizeLabel);
    }

    [Fact]
    public async Task DownloadsVerifiesAndRenames()
    {
        using var dir = new TempDir();
        var body = Enumerable.Range(0, 200_000).Select(i => (byte)i).ToArray();
        var path = Path.Combine(dir.Path, "Models", "m.bin");
        var reports = new List<double>();
        await ModelDownload.DownloadAsync(new HttpClient(new BytesHandler(body)), Model(body), path, new Progress<double>(reports.Add), default);
        Assert.Equal(body, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".part"));
        Assert.True(ModelDownload.IsInstalled(path, Model(body)));
    }

    [Fact]
    public async Task RejectsWrongChecksumSizeStatusOrScheme()
    {
        using var dir = new TempDir();
        var body = new byte[1000];
        var path = Path.Combine(dir.Path, "m.bin");
        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            ModelDownload.DownloadAsync(new HttpClient(new BytesHandler(body)), Model(body, new string('0', 64)), path, null, default));
        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            ModelDownload.DownloadAsync(new HttpClient(new BytesHandler(body)), Model(body) with { Size = 999 }, path, null, default));
        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            ModelDownload.DownloadAsync(new HttpClient(new BytesHandler(body)), Model(body) with { Size = 2000 }, path, null, default));
        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            ModelDownload.DownloadAsync(new HttpClient(new BytesHandler(body, 404)), Model(body), path, null, default));
        var plain = new BytesHandler(body);
        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            ModelDownload.DownloadAsync(new HttpClient(plain), Model(body) with { Url = new Uri("http://example.test/m.bin") }, path, null, default));
        Assert.Equal(0, plain.Calls);
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".part"));
        Assert.False(ModelDownload.IsInstalled(path, Model(body)));
    }

    [Fact]
    public void VerifyChecksTheHashNotJustTheSize()
    {
        using var dir = new TempDir();
        var body = Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray();
        var path = Path.Combine(dir.Path, "m.bin");
        File.WriteAllBytes(path, body);
        Assert.True(ModelDownload.Verify(path, Model(body)));
        body[10] ^= 0xFF;
        File.WriteAllBytes(path, body);
        Assert.True(ModelDownload.IsInstalled(path, Model(body, new string('0', 64))));
        Assert.False(ModelDownload.Verify(path, Model(body, new string('0', 64))));
        Assert.False(ModelDownload.Verify(Path.Combine(dir.Path, "none.bin"), Model(body)));
    }
}
