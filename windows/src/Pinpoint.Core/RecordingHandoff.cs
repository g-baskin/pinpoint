using System.Globalization;
using System.Text;

namespace Pinpoint.Core;

/// <summary>One line of what was said in a recording, in seconds from the start.</summary>
public sealed record TranscriptSegment(double Start, double End, string Text);

/// <summary>A saved still from a recording: its time and its file name inside the handoff's frames folder.</summary>
public sealed record KeyFrame(double Time, string File);

/// <summary>One recognised word (or short phrase) with its timing.</summary>
public readonly record struct TranscriptWord(string Text, double Start, double Duration);

/// <summary>A tiny grayscale sample of a frame, used to tell when the screen changed.</summary>
public sealed record FrameSample(double Time, byte[] Signature);

/// <summary>Everything needed to write (or rewrite) a recording's handoff.md. Stored as handoff.json, same keys as the macOS app.</summary>
public sealed record HandoffRecord
{
    public string Name { get; init; } = "";
    public string? App { get; init; }
    public double Duration { get; init; }
    public List<TranscriptSegment> Segments { get; init; } = [];
    public List<KeyFrame> Frames { get; init; } = [];
    /// <summary>Why there is no transcript (null when there is one, or when nothing was said).</summary>
    public string? TranscriptNote { get; init; }

    public bool ContentEquals(HandoffRecord o) =>
        Name == o.Name && App == o.App && Duration == o.Duration && TranscriptNote == o.TranscriptNote
        && Segments.SequenceEqual(o.Segments) && Frames.SequenceEqual(o.Frames);
}

/// <summary>Why a handoff has no transcript; finishes the sentence "No transcript: ...".</summary>
public static class TranscriptNotes
{
    public const string NoAudio = "the recording has no audio. Turn on Record Microphone in the taskbar-corner menu to record your voice.";
    public const string ModelDeclined = "the transcript model isn't downloaded. Download it in Settings → Recording to add what you said.";
    public const string ModelDownloadFailed = "the transcript model couldn't be downloaded. Try again from Settings → Recording.";
    public const string AudioUnreadable = "the recording's audio couldn't be read.";
    public const string TranscribeFailed = "the transcript couldn't be made on this PC.";
}

/// <summary>
/// Turns a recording's words and frames into a handoff a coding agent can read: a time-ordered markdown
/// timeline of key frames and what was said. Ported from the macOS app with the same rules.
/// </summary>
public static class RecordingHandoff
{
    public const double MaxGap = 1.2;
    public const double MaxLineLength = 12.0;
    public const double ChangeThreshold = 0.06;
    public const double MinSpacing = 2.0;
    public const int MaxFrames = 24;
    public const int SignatureSize = 16;
    /// <summary>Long edge of saved frames; a size coding agents accept without resizing.</summary>
    public const int FrameMaxDimension = 1568;

    /// <summary>Joins words into lines, starting a new line after a pause longer than maxGap or once a line runs maxLength seconds.</summary>
    public static List<TranscriptSegment> Segments(IEnumerable<TranscriptWord> words, double maxGap = MaxGap, double maxLength = MaxLineLength)
    {
        var output = new List<TranscriptSegment>();
        TranscriptSegment? current = null;
        foreach (var w in words.OrderBy(w => w.Start))
        {
            var text = w.Text.Trim();
            if (text.Length == 0) continue;
            double end = w.Start + Math.Max(0, w.Duration);
            if (current is not null && w.Start - current.End <= maxGap && end - current.Start <= maxLength)
                current = current with { Text = current.Text + " " + text, End = Math.Max(current.End, end) };
            else
            {
                if (current is not null) output.Add(current);
                current = new TranscriptSegment(w.Start, end, text);
            }
        }
        if (current is not null) output.Add(current);
        return output;
    }

    /// <summary>A size×size grayscale sample of the image.</summary>
    public static byte[] Signature(PixelImage image, int size = SignatureSize) => image.Resized(size, size).Luma();

    /// <summary>Mean absolute difference of two signatures, 0 (same) to 1 (opposite). Mismatched or empty ones count as fully different.</summary>
    public static double Distance(byte[] a, byte[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return 1;
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return (double)sum / a.Length / 255;
    }

    /// <summary>
    /// Picks the times worth saving: the first and last frame, frames where the screen changed past the threshold
    /// (against the last change, so slow scrolling still counts), and the frame nearest each spoken line's start.
    /// Frames sit at least minSpacing apart, at most maxCount of them, keeping the largest changes.
    /// </summary>
    public static List<double> PickKeyFrames(IEnumerable<FrameSample> samples, IEnumerable<double> speechStarts,
        double threshold = ChangeThreshold, double minSpacing = MinSpacing, int maxCount = MaxFrames)
    {
        var s = samples.OrderBy(x => x.Time).ToList();
        if (s.Count == 0 || maxCount <= 0) return [];
        var score = new Dictionary<double, double> { [s[0].Time] = double.PositiveInfinity, [s[^1].Time] = double.PositiveInfinity };
        void Offer(double t, double v) => score[t] = Math.Max(score.GetValueOrDefault(t), v);
        var reference = s[0].Signature;
        foreach (var sample in s.Skip(1))
        {
            double d = Distance(sample.Signature, reference);
            if (d > threshold) { Offer(sample.Time, d); reference = sample.Signature; }
        }
        // Speech anchors rank just under real changes, so each spoken line tends to keep its screen.
        foreach (var start in speechStarts)
        {
            var near = s.MinBy(x => Math.Abs(x.Time - start))!;
            Offer(near.Time, threshold);
        }
        var kept = new List<double>();
        foreach (var (t, _) in score.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key))
        {
            if (kept.Count >= maxCount) break;
            if (kept.All(k => Math.Abs(k - t) >= minSpacing)) kept.Add(t);
        }
        kept.Sort();
        return kept;
    }

    /// <summary>m:ss, or h:mm:ss from an hour on.</summary>
    public static string Timestamp(double seconds)
    {
        long total = Math.Max(0, double.IsFinite(seconds) ? (long)Math.Floor(seconds) : 0);
        long h = total / 3600, m = total % 3600 / 60, sec = total % 60;
        return h > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{h}:{m:00}:{sec:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{m}:{sec:00}");
    }

    /// <summary>File name for a saved frame: NNNN-m-ss.jpg.</summary>
    public static string FrameFileName(int index, double time) =>
        string.Create(CultureInfo.InvariantCulture, $"{index + 1:0000}-") + Timestamp(time).Replace(':', '-') + ".jpg";

    /// <summary>The handoff as markdown. frameDirectory and videoPath may be absolute (copy to clipboard) or relative (exported folder).</summary>
    public static string Markdown(HandoffRecord record, string frameDirectory, string videoPath)
    {
        var lines = new List<string> { $"# Screen recording: {record.Name}", "" };
        if (!string.IsNullOrEmpty(record.App)) lines.Add($"- App: {record.App}");
        lines.Add($"- Length: {Timestamp(record.Duration)}");
        lines.Add($"- Video: `{videoPath}`");
        lines.Add($"- {record.Frames.Count} key frames, {record.Segments.Count} spoken lines");
        lines.AddRange(["", "Read the timeline in order. Each image is what was on screen at that time; each quote is what the person said.", ""]);
        if (record.TranscriptNote is { } note) lines.AddRange([$"> No transcript: {note}", ""]);
        lines.AddRange(["## Timeline", ""]);
        var entries = record.Frames.Select(f => (Time: f.Time, Order: 0, Line: FrameLine(f, frameDirectory)))
            .Concat(record.Segments.Select(seg => (Time: seg.Start, Order: 1,
                Line: $"**{Timestamp(seg.Start)}–{Timestamp(seg.End)}** \"{seg.Text.Replace('\n', ' ')}\"")))
            .OrderBy(e => e.Time).ThenBy(e => e.Order);
        foreach (var e in entries) lines.AddRange([e.Line, ""]);
        if (record.Segments.Count == 0 && record.TranscriptNote is null) lines.AddRange(["_Nothing was said in this recording._", ""]);
        return string.Join("\n", lines);
    }

    private static string FrameLine(KeyFrame f, string frameDirectory)
    {
        var stamp = Timestamp(f.Time);
        return $"**{stamp}** ![Screen at {stamp}]({LinkTarget(Join(frameDirectory, f.File))})";
    }

    // Markdown links use forward slashes; Windows accepts them in absolute paths too.
    internal static string Join(string dir, string file)
    {
        dir = dir.Replace('\\', '/');
        return dir.Length == 0 ? file : dir.EndsWith('/') ? dir + file : dir + "/" + file;
    }

    /// <summary>Markdown link targets can't hold spaces unless wrapped in angle brackets.</summary>
    internal static string LinkTarget(string path) =>
        path.Contains(' ') || path.Contains('(') || path.Contains(')') ? $"<{path}>" : path;
}
