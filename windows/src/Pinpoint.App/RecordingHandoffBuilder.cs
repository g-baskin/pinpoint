using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Pinpoint.Core;
using Whisper.net;

namespace Pinpoint.App;

/// <summary>
/// Builds a recording's handoff for coding agents, entirely on this PC: a Whisper transcript, key frames as JPEGs, and
/// handoff.md interleaving both by time. One build runs per capture at a time. UI thread only; the work runs in the background.
/// </summary>
internal sealed class RecordingHandoffBuilder
{
    public static RecordingHandoffBuilder Shared { get; } = new();
    private readonly Dictionary<Guid, Task<string>> _running = [];

    public bool IsBuilding(Guid id) => _running.ContainsKey(id);

    /// <summary>Starts a build (or joins the one already running); the result is handoff.md's path.</summary>
    public Task<string> Build(Guid id, LibraryStore store)
    {
        if (_running.TryGetValue(id, out var t)) return t;
        t = Run(id, store);
        _running[id] = t;
        _ = Track(id, t);
        return t;
    }

    private async Task Track(Guid id, Task<string> t)
    {
        try { await t; }
        catch (Exception e) { PinpointLog.Storage.Error($"handoff build failed: {e.Message}"); }
        _running.Remove(id);
        AppController.RaiseLibraryChanged();
    }

    /// <summary>handoff.md for the capture, building it first if it's missing or a build is still running.</summary>
    public async Task<string> MarkdownPath(Guid id, LibraryStore store)
    {
        var path = store.HandoffMarkdownPath(id);
        if (!_running.ContainsKey(id) && File.Exists(path)) return path;
        return await Build(id, store);
    }

    private static async Task<string> Run(Guid id, LibraryStore store)
    {
        var meta = store.Meta(id);
        var video = store.VideoPath(id);
        if (meta is null || video is null) throw new LibraryException("The recording's video is missing.");
        var (audio, audioNote) = await Task.Run(() => ReadAudio(video));
        var words = new List<TranscriptWord>();
        var note = audioNote;
        if (audio is not null)
        {
            // Back on the UI thread: this may ask before downloading the model.
            switch (await WhisperModel.EnsureAsync(null, userAsked: false))
            {
                case WhisperModel.Availability.Installed:
                    try { words = await Task.Run(() => Transcribe(audio)); }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        PinpointLog.Capture.Error($"transcript failed: {e}");
                        note = TranscriptNotes.TranscribeFailed;
                    }
                    break;
                case WhisperModel.Availability.Failed: note = TranscriptNotes.ModelDownloadFailed; break;
                default: note = TranscriptNotes.ModelDeclined; break;
            }
        }
        return await Task.Run(() => Write(id, store, meta, video, words, note));
    }

    /// <summary>Speech-ready audio (null when there's nothing to transcribe) and, if it can't be used, why.</summary>
    private static (float[]? Audio, string? Note) ReadAudio(string video)
    {
        try
        {
            var audio = VideoFile.ReadSpeechAudio(video);
            if (audio is null) return (null, TranscriptNotes.NoAudio);
            // Silence (system audio with nothing playing) has nothing to say; Whisper would invent words.
            if (audio.Length == 0 || audio.Max(Math.Abs) <= 0.0005f) return (null, null);
            float gain = AudioMath.Normalize(audio);
            PinpointLog.Capture.Info($"handoff audio gain {gain:0.0}");
            return (audio, null);
        }
        catch (Exception e) when (e is COMException or SharpGen.Runtime.SharpGenException or InvalidOperationException)
        {
            PinpointLog.Capture.Error($"handoff audio: {e.Message}");
            return (null, TranscriptNotes.AudioUnreadable);
        }
    }

    private static async Task<List<TranscriptWord>> Transcribe(float[] samples)
    {
        if (!WhisperModel.VerifyOnce()) throw new InvalidOperationException("The transcript model file doesn't match its checksum; remove and download it again in Settings.");
        using var factory = WhisperFactory.FromPath(WhisperModel.ModelPath);
        await using var processor = factory.CreateBuilder()
            .WithLanguage("auto")
            .WithThreads(Math.Max(1, Environment.ProcessorCount / 2))
            .Build();
        var words = new List<TranscriptWord>();
        await foreach (var seg in processor.ProcessAsync(samples))
        {
            var text = seg.Text.Trim();
            // Whisper marks non-speech as [BLANK_AUDIO], (music) and the like.
            if (text.Length == 0 || seg.NoSpeechProbability > 0.6f || IsMarker(text)) continue;
            words.Add(new TranscriptWord(text, seg.Start.TotalSeconds, (seg.End - seg.Start).TotalSeconds));
        }
        return words;
    }

    private static bool IsMarker(string t) => (t.StartsWith('[') && t.EndsWith(']')) || (t.StartsWith('(') && t.EndsWith(')'));

    private static string Write(Guid id, LibraryStore store, CaptureMeta meta, string video, List<TranscriptWord> words, string? note)
    {
        var final = store.HandoffFolder(id);
        var staging = Path.Combine(store.Folder(id), $"handoff.tmp-{Guid.NewGuid():N}");
        var framesDir = Path.Combine(staging, "frames");
        Directory.CreateDirectory(framesDir);
        try
        {
            var segments = RecordingHandoff.Segments(words);
            var frames = new List<KeyFrame>();
            double duration;
            using (var v = VideoFile.Open(video))
            {
                duration = v.Duration;
                if (!(duration > 0)) throw new LibraryException("The recording has no length.");
                // About once a second, at most 600 samples.
                double step = Math.Max(1, duration / 600);
                var times = new List<double>();
                for (double t = 0; t < duration; t += step) times.Add(t);
                double lastTime = Math.Max(0, duration - 0.1);
                if (times.Count == 0 || lastTime - times[^1] > 0.3) times.Add(lastTime);
                var samples = v.Sample(times, 64).Select(s => new FrameSample(s.Time, RecordingHandoff.Signature(s.Image))).ToList();
                foreach (var t in RecordingHandoff.PickKeyFrames(samples, segments.Select(s => s.Start)))
                {
                    if (v.FrameAt(t) is not { } image) continue;
                    var name = RecordingHandoff.FrameFileName(frames.Count, t);
                    File.WriteAllBytes(Path.Combine(framesDir, name), Bitmaps.EncodeJpeg(image.Downscaled(RecordingHandoff.FrameMaxDimension).Image));
                    frames.Add(new KeyFrame(t, name));
                }
            }
            var record = new HandoffRecord
            {
                Name = meta.Name, App = meta.SourceApp, Duration = duration, Segments = segments, Frames = frames, TranscriptNote = note,
            };
            AtomicFile.WriteAllBytes(Path.Combine(staging, "transcript.json"), JsonSerializer.SerializeToUtf8Bytes(segments, StoreJson.Options));
            AtomicFile.WriteAllBytes(Path.Combine(staging, "handoff.json"), JsonSerializer.SerializeToUtf8Bytes(record, StoreJson.Options));
            AtomicFile.WriteAllText(Path.Combine(staging, "handoff.md"), RecordingHandoff.Markdown(record, Path.Combine(final, "frames"), video));
            if (Directory.Exists(final)) Directory.Delete(final, true);
            Directory.Move(staging, final);
        }
        catch
        {
            try { Directory.Delete(staging, true); } catch (IOException) { }
            throw;
        }
        PinpointLog.Storage.Info("handoff built");
        return store.HandoffMarkdownPath(id);
    }

    /// <summary>A self-contained copy at <paramref name="dest"/>: frames/, transcript.json, the video and a handoff.md with relative paths.</summary>
    public async Task<string> Export(Guid id, LibraryStore store, string dest)
    {
        await MarkdownPath(id, store);
        return await Task.Run(() =>
        {
            var src = store.HandoffFolder(id);
            var record = JsonSerializer.Deserialize<HandoffRecord>(File.ReadAllBytes(store.HandoffRecordPath(id)), StoreJson.Options)
                         ?? throw new LibraryException("The handoff is unreadable.");
            Directory.CreateDirectory(dest);
            var frames = Path.Combine(dest, "frames");
            Directory.CreateDirectory(frames);
            foreach (var f in Directory.EnumerateFiles(Path.Combine(src, "frames")))
                File.Copy(f, Path.Combine(frames, Path.GetFileName(f)), overwrite: true);
            File.Copy(Path.Combine(src, "transcript.json"), Path.Combine(dest, "transcript.json"), overwrite: true);
            var videoName = LibraryStore.RecordingFile;
            if (store.VideoPath(id) is { } video)
            {
                videoName = Path.GetFileName(video);
                File.Copy(video, Path.Combine(dest, videoName), overwrite: true);
            }
            var md = Path.Combine(dest, "handoff.md");
            AtomicFile.WriteAllText(md, RecordingHandoff.Markdown(record, "frames", videoName));
            return md;
        });
    }
}
