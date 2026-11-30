using System.IO;
using System.Runtime.InteropServices;
using Pinpoint.Core;
using Vortice.MediaFoundation;

namespace Pinpoint.App;

/// <summary>Reads a recording with Media Foundation's source reader: length, frames as images, and audio for speech recognition.</summary>
internal sealed class VideoFile : IDisposable
{
    private static readonly Guid MinimumDisplayAperture = new("d7388766-18fe-48c6-a177-ee894867c8c4");
    private readonly IMFSourceReader _reader;
    private int _stride, _frameHeight, _offsetX, _offsetY;
    private bool _disposed;
    public double Duration { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    private VideoFile(IMFSourceReader reader, double duration)
    {
        _reader = reader; Duration = duration;
        ReadLayout();
    }

    /// <summary>Frame size, row stride and visible area of the decoded frames; read again when the decoder changes them.</summary>
    private void ReadLayout()
    {
        using var current = _reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream);
        ulong size = current.GetUInt64(MediaTypeAttributeKeys.FrameSize);
        int w = (int)(size >> 32), h = (int)(size & 0xFFFFFFFF);
        if (w <= 0 || h <= 0) throw new InvalidOperationException("The recording has no video frames.");
        int stride = current.GetUInt32(MediaTypeAttributeKeys.DefaultStride, out uint s).Success ? unchecked((int)s) : w * 4;
        _stride = stride == 0 ? w * 4 : stride;
        _frameHeight = h;
        (_offsetX, _offsetY, Width, Height) = VisibleArea(current, w, h);
    }

    private void Refresh(SourceReaderFlag flags)
    {
        if ((flags & SourceReaderFlag.CurrentMediaTypeChanged) != 0) ReadLayout();
    }

    /// <summary>
    /// H.264 codes whole 16-pixel blocks, so a 1240-row video decodes as 1248 rows; the display aperture says which part is the picture.
    /// </summary>
    private static (int X, int Y, int W, int H) VisibleArea(IMFMediaType type, int w, int h)
    {
        try
        {
            var blob = type.GetBlob(MinimumDisplayAperture);
            if (blob.Length < 16) return (0, 0, w, h);
            int x = BitConverter.ToInt16(blob, 2), y = BitConverter.ToInt16(blob, 6), cw = BitConverter.ToInt32(blob, 8), ch = BitConverter.ToInt32(blob, 12);
            if (x < 0 || y < 0 || cw <= 0 || ch <= 0 || x + cw > w || y + ch > h) return (0, 0, w, h);
            return (x, y, cw, ch);
        }
        catch (SharpGen.Runtime.SharpGenException) { return (0, 0, w, h); }
    }

    /// <summary>Opens the video stream as 32-bit BGRX frames. Throws if the file has no readable video.</summary>
    public static VideoFile Open(string path)
    {
        MediaFactory.MFStartup(false).CheckError();
        IMFSourceReader? reader = null;
        try
        {
            using (var attrs = MediaFactory.MFCreateAttributes(1))
            {
                attrs.Set(SourceReaderAttributeKeys.EnableVideoProcessing, 1u);
                reader = MediaFactory.MFCreateSourceReaderFromURL(path, attrs);
            }
            double duration = DurationOf(reader);
            reader.SetStreamSelection(SourceReaderIndex.AllStreams, false);
            reader.SetStreamSelection(SourceReaderIndex.FirstVideoStream, true);
            using (var type = MediaFactory.MFCreateMediaType())
            {
                type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                type.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
                reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, type);
            }
            return new VideoFile(reader, duration);
        }
        catch
        {
            reader?.Dispose();
            MediaFactory.MFShutdown();
            throw;
        }
    }

    private static double DurationOf(IMFSourceReader reader)
    {
        var v = reader.GetPresentationAttribute(SourceReaderIndex.MediaSource, PresentationDescriptionAttributeKeys.Duration);
        return v.Value is null ? 0 : Convert.ToUInt64(v.Value) / 10_000_000.0;
    }

    /// <summary>True when the file has a video with some length, i.e. worth keeping; plus its first frame for the library.</summary>
    public static (bool Playable, PixelImage? Poster) Probe(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0) return (false, null);
            using var v = Open(path);
            if (!(v.Duration > 0)) return (false, null);
            return (true, v.FrameAt(0) ?? v.FrameAt(0.5));
        }
        catch (Exception e) when (e is COMException or SharpGen.Runtime.SharpGenException or InvalidOperationException or IOException)
        {
            PinpointLog.Capture.Error($"couldn't read recording: {e.Message}");
            return (false, null);
        }
    }

    /// <summary>The frame shown at <paramref name="seconds"/> (the nearest after a seek), at most <paramref name="maxEdge"/> pixels on its long side.</summary>
    public PixelImage? FrameAt(double seconds, int maxEdge = 0)
    {
        long target = (long)(Math.Max(0, seconds) * 10_000_000);
        _reader.SetCurrentPosition(target);
        IMFSample? previous = null;
        try
        {
            for (int i = 0; i < 600; i++)
            {
                var sample = _reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None, out _, out var flags, out long ts);
                Refresh(flags);
                if (sample is null)
                {
                    if ((flags & (SourceReaderFlag.EndOfStream | SourceReaderFlag.Error)) != 0) break;
                    continue;
                }
                // Seeking lands on the key frame before the time; decode forward to it.
                if (ts + 400_000 < target) { previous?.Dispose(); previous = sample; continue; }
                using (sample) return ToImage(sample, maxEdge);
            }
            return previous is null ? null : ToImage(previous, maxEdge);
        }
        finally { previous?.Dispose(); }
    }

    /// <summary>One small image per requested time (sorted), read in a single pass from the start.</summary>
    public List<(double Time, PixelImage Image)> Sample(IReadOnlyList<double> times, int maxEdge)
    {
        var output = new List<(double, PixelImage)>();
        if (times.Count == 0) return output;
        _reader.SetCurrentPosition(0);
        int next = 0, empty = 0;
        PixelImage? last = null;
        while (next < times.Count)
        {
            using var sample = _reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None, out _, out var flags, out long ts);
            Refresh(flags);
            if (sample is null)
            {
                if ((flags & (SourceReaderFlag.EndOfStream | SourceReaderFlag.Error)) != 0 || ++empty > 1000) break;
                continue;
            }
            empty = 0;
            double t = ts / 10_000_000.0;
            if (t + 0.02 < times[next]) continue;
            last = ToImage(sample, maxEdge);
            while (next < times.Count && times[next] <= t + 0.5) output.Add((times[next++], last));
        }
        // Times past the last decoded frame show the end of the recording.
        if (last is not null) while (next < times.Count) output.Add((times[next++], last));
        return output;
    }

    private PixelImage ToImage(IMFSample sample, int maxEdge)
    {
        using var buffer = sample.ConvertToContiguousBuffer();
        using var twoD = buffer.QueryInterfaceOrNull<IMF2DBuffer>();
        IntPtr scan0;
        int pitch;
        long length = (long)Math.Abs(_stride) * _frameHeight;
        if (twoD is not null) twoD.Lock2D(out scan0, out pitch);
        else
        {
            buffer.Lock(out var data, out _, out int current);
            length = current;
            // A negative default stride means the rows are stored bottom-up.
            scan0 = _stride < 0 ? data + (_frameHeight - 1) * -_stride : data;
            pitch = _stride;
        }
        try
        {
            // Never read past the buffer, whatever the file claims about its frames.
            if (Math.Abs(pitch) < (long)(_offsetX + Width) * 4 || length < (long)Math.Abs(pitch) * _frameHeight || _offsetY + Height > _frameHeight)
                throw new InvalidOperationException("The video frame is smaller than its format says.");
            return Bgrx.ToPixelImage(scan0 + _offsetY * pitch + _offsetX * 4, pitch, Width, Height, maxEdge);
        }
        finally
        {
            if (twoD is not null) twoD.Unlock2D(); else buffer.Unlock();
        }
    }

    /// <summary>The recording's audio, mixed to 16 kHz mono floats for speech recognition. Null when it has no audio track.</summary>
    public static float[]? ReadSpeechAudio(string path)
    {
        MediaFactory.MFStartup(false).CheckError();
        try
        {
            using var reader = MediaFactory.MFCreateSourceReaderFromURL(path, null!);
            reader.SetStreamSelection(SourceReaderIndex.AllStreams, false);
            try { reader.SetStreamSelection(SourceReaderIndex.FirstAudioStream, true); }
            catch (SharpGen.Runtime.SharpGenException) { return null; }
            using (var type = MediaFactory.MFCreateMediaType())
            {
                type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
                type.Set(MediaTypeAttributeKeys.Subtype, AudioFormatGuids.Float);
                reader.SetCurrentMediaType(SourceReaderIndex.FirstAudioStream, type);
            }
            int channels, rate;
            using (var current = reader.GetCurrentMediaType(SourceReaderIndex.FirstAudioStream))
            {
                channels = (int)current.GetUInt32(MediaTypeAttributeKeys.AudioNumChannels);
                rate = (int)current.GetUInt32(MediaTypeAttributeKeys.AudioSamplesPerSecond);
            }
            if (channels <= 0 || rate <= 0) return null;
            var resampler = new LinearResampler(rate, 16000, 1);
            var output = new List<float>();
            for (int empty = 0; empty < 1000;)
            {
                using var sample = reader.ReadSample(SourceReaderIndex.FirstAudioStream, SourceReaderControlFlag.None, out _, out var flags, out _);
                if (sample is null) empty++;
                else
                {
                    empty = 0;
                    using var buffer = sample.ConvertToContiguousBuffer();
                    buffer.Lock(out var data, out _, out int length);
                    try
                    {
                        var floats = new float[length / 4];
                        Marshal.Copy(data, floats, 0, floats.Length);
                        output.AddRange(resampler.Process(AudioMath.ToMono(floats, channels)));
                    }
                    finally { buffer.Unlock(); }
                }
                if ((flags & (SourceReaderFlag.EndOfStream | SourceReaderFlag.Error)) != 0) break;
            }
            return output.ToArray();
        }
        catch (SharpGen.Runtime.SharpGenException e) when (e.HResult == unchecked((int)0xC00D36B3))
        {
            // MF_E_INVALIDSTREAMNUMBER: there's no audio stream.
            return null;
        }
        finally { MediaFactory.MFShutdown(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _reader.Dispose();
        MediaFactory.MFShutdown();
    }
}

internal static class Bgrx
{
    /// <summary>32-bit BGRX rows as an opaque RGBA image; above <paramref name="maxEdge"/> it's point-sampled down (0 = full size).</summary>
    public static PixelImage ToPixelImage(IntPtr scan0, int pitch, int width, int height, int maxEdge)
    {
        double k = maxEdge > 0 && Math.Max(width, height) > maxEdge ? (double)maxEdge / Math.Max(width, height) : 1;
        int w = Math.Max(1, (int)(width * k)), h = Math.Max(1, (int)(height * k));
        var img = new PixelImage(w, h);
        var row = new byte[width * 4];
        var px = img.Rgba;
        for (int y = 0; y < h; y++)
        {
            int sy = Math.Min(height - 1, (int)(y / k));
            Marshal.Copy(scan0 + sy * pitch, row, 0, row.Length);
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Min(width - 1, (int)(x / k)) * 4, d = (y * w + x) * 4;
                px[d] = row[sx + 2]; px[d + 1] = row[sx + 1]; px[d + 2] = row[sx]; px[d + 3] = 255;
            }
        }
        return img;
    }
}
