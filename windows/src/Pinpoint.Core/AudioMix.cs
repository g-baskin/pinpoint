namespace Pinpoint.Core;

/// <summary>
/// Mixes system audio and the microphone onto one timeline, counted in 48 kHz stereo frames from the recording's start.
/// Each source writes where its audio belongs by the shared clock, so a source that goes quiet (system audio sends
/// nothing while nothing plays) leaves silence instead of pulling later sound earlier. Thread-safe.
/// </summary>
public sealed class AudioMixer
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    private readonly float[] _ring;
    private readonly int _capacity;
    private readonly object _lock = new();
    private long _emitted;

    public sealed class Source
    {
        internal long WritePos;
        internal bool Started;
    }

    public AudioMixer(int capacityFrames = SampleRate * 4)
    {
        _capacity = Math.Max(1, capacityFrames);
        _ring = new float[_capacity * Channels];
    }

    /// <summary>Frames handed out by <see cref="Read"/> so far: the timeline position of the next frame.</summary>
    public long Emitted { get { lock (_lock) return _emitted; } }

    public const long MaxLag = SampleRate * 3 / 20;    // 150 ms
    public const long SoftLead = SampleRate * 3 / 50;  // 60 ms
    public const long MaxLead = SampleRate * 3 / 10;   // 300 ms

    /// <summary>
    /// Adds interleaved stereo frames that finished arriving at timeline frame <paramref name="nowFrame"/>. Chunks normally follow
    /// on from the last one. A source more than MaxLag behind the clock (system audio that went quiet, or a slow device clock)
    /// jumps ahead and the gap stays silent. One ahead of the clock (its first chunk arrived late, or a fast device clock) drops
    /// a little from each chunk to ease back, or the whole chunk past MaxLead. Frames already read or beyond the buffer are dropped.
    /// </summary>
    public void Write(Source source, ReadOnlySpan<float> stereo, long nowFrame)
    {
        int frames = stereo.Length / Channels;
        if (frames == 0) return;
        long expected = Math.Max(0, nowFrame - frames);
        lock (_lock)
        {
            int skip = 0;
            if (!source.Started) { source.WritePos = expected; source.Started = true; }
            else if (expected - source.WritePos > MaxLag) source.WritePos = expected;
            else
            {
                long ahead = source.WritePos - expected;
                if (ahead > MaxLead) return;
                if (ahead > SoftLead) skip = (int)Math.Min(frames / 8, ahead - SoftLead);
            }
            for (int i = skip; i < frames; i++)
            {
                long pos = source.WritePos + i - skip;
                if (pos < _emitted || pos >= _emitted + _capacity) continue;
                int j = (int)(pos % _capacity) * Channels;
                _ring[j] += stereo[i * 2];
                _ring[j + 1] += stereo[i * 2 + 1];
            }
            source.WritePos += frames - skip;
        }
    }

    /// <summary>Takes the mixed frames up to timeline frame <paramref name="untilFrame"/> (interleaved stereo); silence where nothing was written.</summary>
    public float[] Read(long untilFrame)
    {
        lock (_lock)
        {
            int n = (int)Math.Clamp(untilFrame - _emitted, 0, _capacity);
            var output = new float[n * Channels];
            for (int i = 0; i < n; i++)
            {
                int j = (int)((_emitted + i) % _capacity) * Channels;
                output[i * 2] = _ring[j];
                output[i * 2 + 1] = _ring[j + 1];
                _ring[j] = 0;
                _ring[j + 1] = 0;
            }
            _emitted += n;
            return output;
        }
    }
}

/// <summary>Streaming linear resampler for interleaved audio; keeps its position between chunks so long audio doesn't drift.</summary>
public sealed class LinearResampler
{
    private readonly int _channels;
    private readonly double _step;
    private readonly float[] _last;          // the frame before the next chunk (index -1)
    private double _pos;                     // read position, relative to the first frame of the next chunk
    private bool _primed;

    public int InputRate { get; }
    public int OutputRate { get; }

    public LinearResampler(int inputRate, int outputRate = AudioMixer.SampleRate, int channels = AudioMixer.Channels)
    {
        InputRate = inputRate; OutputRate = outputRate;
        _channels = Math.Max(1, channels);
        _step = inputRate > 0 && outputRate > 0 ? (double)inputRate / outputRate : 1;
        _last = new float[_channels];
    }

    /// <summary>Linear interpolation; enough for voice and system sound in a screen recording.</summary>
    public float[] Process(ReadOnlySpan<float> input)
    {
        int c = _channels, frames = input.Length / c;
        if (frames == 0) return [];
        if (InputRate == OutputRate) return input[..(frames * c)].ToArray();
        if (!_primed) { input[..c].CopyTo(_last); _primed = true; }
        var output = new List<float>((int)(frames / _step + 2) * c);
        while (_pos <= frames - 1)
        {
            int i = (int)Math.Floor(_pos);
            float t = (float)(_pos - i);
            for (int ch = 0; ch < c; ch++)
            {
                float a = i < 0 ? _last[ch] : input[i * c + ch];
                float b = i + 1 < frames ? input[(i + 1) * c + ch] : a;   // exactly on the last frame: t is 0
                output.Add(a + (b - a) * t);
            }
            _pos += _step;
        }
        _pos -= frames;
        input.Slice((frames - 1) * c, c).CopyTo(_last);
        return output.ToArray();
    }
}

public static class AudioMath
{
    /// <summary>
    /// Raw capture bytes (PCM 16/24/32-bit or 32-bit float, any channel count) as interleaved stereo floats. With three or more
    /// channels (Windows order: front left, front right, centre, ...) the centre, which carries dialogue, is mixed into both sides.
    /// </summary>
    public static float[] ToStereoFloat(ReadOnlySpan<byte> data, int channels, int bitsPerSample, bool isFloat)
    {
        int bytesPer = bitsPerSample / 8;
        if (channels <= 0 || bytesPer <= 0) return [];
        int frames = data.Length / (bytesPer * channels);
        var output = new float[frames * 2];
        for (int f = 0; f < frames; f++)
        {
            int at = f * bytesPer * channels;
            float l = Sample(data, at, bitsPerSample, isFloat);
            float r = channels > 1 ? Sample(data, at + bytesPer, bitsPerSample, isFloat) : l;
            if (channels >= 3)
            {
                float c = Sample(data, at + 2 * bytesPer, bitsPerSample, isFloat) * 0.7071f;
                l += c;
                r += c;
            }
            output[f * 2] = l;
            output[f * 2 + 1] = r;
        }
        return output;
    }

    private static float Sample(ReadOnlySpan<byte> d, int i, int bits, bool isFloat) => (bits, isFloat) switch
    {
        (32, true) => BitConverter.ToSingle(d.Slice(i, 4)),
        (16, _) => BitConverter.ToInt16(d.Slice(i, 2)) / 32768f,
        (24, _) => ((d[i] << 8 | d[i + 1] << 16 | d[i + 2] << 24) >> 8) / 8388608f,
        (32, false) => BitConverter.ToInt32(d.Slice(i, 4)) / 2147483648f,
        _ => 0,
    };

    /// <summary>Interleaved floats as little-endian 16-bit PCM, clipped to range.</summary>
    public static byte[] ToPcm16(ReadOnlySpan<float> samples)
    {
        var output = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            float v = float.IsFinite(samples[i]) ? Math.Clamp(samples[i], -1f, 1f) : 0;
            short s = (short)Math.Round(v * 32767);
            output[i * 2] = (byte)s;
            output[i * 2 + 1] = (byte)(s >> 8);
        }
        return output;
    }

    /// <summary>Interleaved audio averaged to one channel.</summary>
    public static float[] ToMono(ReadOnlySpan<float> interleaved, int channels)
    {
        if (channels <= 0) return [];
        int frames = interleaved.Length / channels;
        var mono = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++) sum += interleaved[f * channels + c];
            mono[f] = sum / channels;
        }
        return mono;
    }

    /// <summary>
    /// Quiet microphones make speech recognition hear nothing, so raise the peak to about -1 dB (at most 30×).
    /// Returns the gain applied; 1 when the audio is silent or already loud enough.
    /// </summary>
    public static float Normalize(Span<float> samples)
    {
        float peak = 0;
        foreach (var s in samples) if (float.IsFinite(s)) peak = Math.Max(peak, Math.Abs(s));
        if (peak <= 0.0005f) return 1;
        float gain = Math.Min(0.9f / peak, 30);
        if (gain <= 1.5f) return 1;
        for (int i = 0; i < samples.Length; i++) samples[i] *= gain;
        return gain;
    }
}
