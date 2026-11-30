using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Pinpoint.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Pinpoint.App;

/// <summary>What to record. Rects are physical pixels; Area's rect is relative to its monitor.</summary>
internal abstract record RecordTarget(MonitorInfo Monitor)
{
    public sealed record Area(MonitorInfo Monitor, RectD Rect) : RecordTarget(Monitor);
    public sealed record Window(MonitorInfo Monitor, WindowInfo Info) : RecordTarget(Monitor);
    public sealed record Screen(MonitorInfo Monitor) : RecordTarget(Monitor);

    /// <summary>The recorded rect on screen (virtual-screen physical pixels), for the outline.</summary>
    public RectD ScreenRect => this switch
    {
        Area a => a.Rect.Offset(Monitor.Bounds.X, Monitor.Bounds.Y),
        Window w => Native.WindowFrame(w.Info.Handle) ?? w.Info.Frame,
        _ => Monitor.Bounds,
    };
}

internal sealed record RecordingOptions(bool Pointer, bool SystemAudio, bool Microphone);

/// <summary>
/// One recording: Windows.Graphics.Capture frames, scaled and converted to NV12 on the GPU, encoded to H.264 by Media Foundation
/// (hardware when the PC has it), plus system audio and the microphone mixed to AAC on the same clock. Start and Stop run on a
/// background (MTA) thread; frames and audio arrive on their own threads. A failure after start is reported through Failed.
/// </summary>
internal sealed class ScreenRecorder : IDisposable
{
    public string Path { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>Why the microphone isn't in the recording (set during Start), or null.</summary>
    public string? MicrophoneNote { get; private set; }
    public event Action<Exception>? Failed;

    private const int Fps = 30;
    private static readonly long FrameTicks = Stopwatch.Frequency / Fps;
    private readonly RecordTarget _target;
    private readonly RecordingOptions _options;
    private readonly object _lock = new();
    private Gpu? _gpu;
    private Mp4Writer? _writer;
    private VideoScaler? _scaler;
    private GraphicsCaptureItem? _item;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private Windows.Graphics.SizeInt32 _poolSize;
    private AudioMixer? _mixer;
    private readonly List<AudioInput> _inputs = [];
    private Thread? _pump;
    private readonly ManualResetEventSlim _stopPump = new();
    private Timer? _idle;
    private long _t0;
    private ID3D11Texture2D? _latest;          // the newest converted frame, kept to fill quiet stretches and the end
    private bool _latestWritten;
    private long _lastWrittenAt = long.MinValue / 2;   // far in the past without overflowing "now - last"
    private long _lastFrameAt;
    private bool _mfStarted, _stopping, _failed;

    public ScreenRecorder(RecordTarget target, RecordingOptions options, string path)
    {
        _target = target; _options = options; Path = path;
    }

    private long Now => Stopwatch.GetTimestamp() - _t0;
    private static long ToHns(long ticks) => (long)(ticks * (10_000_000.0 / Stopwatch.Frequency));

    public void Start()
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new InvalidOperationException("Screen recording needs Windows 10 version 2004 or later.");
        MediaFactory.MFStartup(false).CheckError();
        _mfStarted = true;
        _gpu = new Gpu();
        _item = _target is RecordTarget.Window w ? CaptureInterop.ForWindow(w.Info.Handle) : CaptureInterop.ForMonitor(_target.Monitor.Handle);
        _poolSize = _item.Size;
        var crop = SourceRect(_poolSize);
        (Width, Height) = RecordingGeometry.CappedPixelSize(crop.Width, crop.Height);

        _mixer = new AudioMixer();
        if (_options.SystemAudio) TryAddInput(() => new WasapiLoopbackCapture(), "system audio");
        if (_options.Microphone)
        {
            var mic = TryAddInput(() => new WasapiCapture(), "microphone");
            if (mic is not null) MicrophoneNote = mic;
        }
        _writer = new Mp4Writer(Path, Width, Height, audio: _inputs.Count > 0, _gpu);
        bool window = _target is RecordTarget.Window;
        _item.Closed += (_, _) => Fail(new InvalidOperationException(window ? "The window being recorded was closed" : "The display being recorded was disconnected"));
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_gpu.WinRtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
        _pool.FrameArrived += OnFrame;
        _session = _pool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = _options.Pointer;

        _t0 = Stopwatch.GetTimestamp();
        _lastFrameAt = 0;
        _session.StartCapture();
        foreach (var input in _inputs.ToList())
        {
            // A microphone blocked in Windows privacy settings fails here; record without it rather than not at all.
            if (input.TryStart() is { } problem)
            {
                PinpointLog.Capture.Error($"{input.Label} didn't start: {problem}");
                if (input.Label == "microphone") MicrophoneNote = MicrophoneProblem;
            }
        }
        if (_inputs.Count > 0)
        {
            _pump = new Thread(PumpAudio) { IsBackground = true, Name = "Pinpoint audio mix" };
            _pump.Start();
        }
        _idle = new Timer(_ => OnIdle(), null, 100, 100);
        PinpointLog.Capture.Info($"recording started {Width}x{Height}, hardware encoder requested = {_writer.UsesGpu}, audio inputs = {_inputs.Count}");
    }

    /// <summary>Starts an audio input; returns a note when it couldn't be used (null when it works).</summary>
    private string? TryAddInput(Func<WasapiCapture> make, string label)
    {
        try
        {
            var input = new AudioInput(make(), _mixer!, () => Now * AudioMixer.SampleRate / Stopwatch.Frequency, label);
            _inputs.Add(input);
            return null;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            PinpointLog.Capture.Error($"{label} unavailable: {e.Message}");
            return label == "microphone" ? MicrophoneProblem : null;
        }
    }

    private const string MicrophoneProblem =
        "Recording without the microphone: Windows didn't let Pinpoint use it, or there isn't one. Check Settings → Privacy & security → Microphone, and that desktop apps may use it.";

    /// <summary>The part of the captured texture to record: the picked area, or everything.</summary>
    private RectD SourceRect(Windows.Graphics.SizeInt32 content)
    {
        var all = new RectD(0, 0, content.Width, content.Height);
        if (_target is not RecordTarget.Area a) return all;
        var r = a.Rect.Integral.Intersect(all);
        return r.IsEmpty ? all : r;
    }

    private void OnFrame(Direct3D11CaptureFramePool pool, object _)
    {
        try
        {
            using var frame = pool.TryGetNextFrame();
            if (frame is null) return;
            lock (_lock)
            {
                if (_stopping || _writer is null || _gpu is null) return;
                var size = frame.ContentSize;
                if (size.Width != _poolSize.Width || size.Height != _poolSize.Height)
                {
                    // A window changed size: keep recording at the original output size, letterboxed.
                    _poolSize = size;
                    pool.Recreate(_gpu.WinRtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
                    return;
                }
                using var texture = CaptureInterop.Texture(frame.Surface);
                var desc = texture.Description;
                if (_scaler is null || _scaler.InputWidth != desc.Width || _scaler.InputHeight != desc.Height)
                {
                    _scaler?.Dispose();
                    _scaler = new VideoScaler(_gpu, (int)desc.Width, (int)desc.Height, Width, Height);
                }
                var src = SourceRect(size);
                var fit = RecordingGeometry.FitRect(src.Width, src.Height, Width, Height);
                var converted = _scaler.Convert(texture, src, fit);
                _latest?.Dispose();
                _latest = converted;
                _latestWritten = false;
                _lastFrameAt = Now;
                WriteLatestIfDue(_lastFrameAt);
            }
        }
        catch (Exception e)
        {
            // This runs on a capture thread: an escaping exception would end the app.
            Fail(e);
        }
    }

    /// <summary>At most 30 frames a second; the newest frame waits for the idle timer if it came too soon.</summary>
    private void WriteLatestIfDue(long now)
    {
        // Three quarters of a frame, so 30 fps content that arrives a little early isn't held back and then replaced.
        if (_latest is null || _latestWritten || now - _lastWrittenAt < FrameTicks * 3 / 4) return;
        _writer!.WriteVideo(_latest, ToHns(now), ToHns(FrameTicks));
        _latestWritten = true;
        _lastWrittenAt = now;
    }

    private void OnIdle()
    {
        try
        {
            lock (_lock)
            {
                if (_stopping || _writer is null) return;
                long now = Now;
                WriteLatestIfDue(now);
                // A still screen sends no frames; repeat the last one each second so players and seeking stay smooth.
                if (_latest is not null && now - _lastWrittenAt >= Stopwatch.Frequency)
                {
                    _writer.WriteVideo(_latest, ToHns(now), ToHns(FrameTicks));
                    _lastWrittenAt = now;
                }
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private void PumpAudio()
    {
        // Mix a little behind the clock so every input's latest chunk has arrived.
        long lag = AudioMixer.SampleRate / 4;
        try
        {
            while (!_stopPump.Wait(20))
                WriteAudio(Now * AudioMixer.SampleRate / Stopwatch.Frequency - lag);
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private void WriteAudio(long untilFrame)
    {
        var mixer = _mixer!;
        long start = mixer.Emitted;
        var samples = mixer.Read(untilFrame);
        int frames = samples.Length / AudioMixer.Channels;
        if (frames == 0) return;
        _writer!.WriteAudio(AudioMath.ToPcm16(samples), start * 10_000_000 / AudioMixer.SampleRate, (long)frames * 10_000_000 / AudioMixer.SampleRate);
    }

    private void Fail(Exception e)
    {
        lock (_lock)
        {
            if (_stopping || _failed) return;
            _failed = true;
        }
        PinpointLog.Capture.Error($"recording failed: {e}");
        Failed?.Invoke(e);
    }

    /// <summary>Stops capturing and finishes the file. Safe to call after a failure; never throws.</summary>
    public void Stop()
    {
        long end;
        lock (_lock)
        {
            if (_stopping) return;
            _stopping = true;
            end = Now;
        }
        _idle?.Dispose();
        Try(() => _session?.Dispose(), "session");
        Try(() => _pool?.Dispose(), "frame pool");
        foreach (var input in _inputs) input.Stop();
        _stopPump.Set();
        bool pumpDone = _pump?.Join(2000) ?? true;
        if (_writer is not null)
        {
            if (_mixer is not null && _inputs.Count > 0 && pumpDone)
                Try(() => WriteAudio(end * AudioMixer.SampleRate / Stopwatch.Frequency), "final audio");
            // Show the last frame up to the moment Stop was pressed.
            if (_latest is not null && end - FrameTicks > _lastWrittenAt)
                Try(() => _writer.WriteVideo(_latest, ToHns(end - FrameTicks), ToHns(FrameTicks)), "final frame");
            Try(_writer.Finish, "finish file");
        }
        PinpointLog.Capture.Info("recording stopped");
    }

    private static void Try(Action a, string what)
    {
        try { a(); }
        catch (Exception e) { PinpointLog.Capture.Error($"stopping recording ({what}): {e.Message}"); }
    }

    public void Dispose()
    {
        Stop();
        foreach (var input in _inputs) input.Dispose();
        _latest?.Dispose();
        _scaler?.Dispose();
        _writer?.Dispose();
        _gpu?.Dispose();
        _stopPump.Dispose();
        if (_mfStarted) { MediaFactory.MFShutdown(); _mfStarted = false; }
    }
}

/// <summary>A WASAPI input (system audio loopback or the microphone) feeding the mixer at the shared clock.</summary>
internal sealed class AudioInput : IDisposable
{
    private static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");
    private readonly WasapiCapture _capture;
    private readonly AudioMixer _mixer;
    private readonly AudioMixer.Source _source = new();
    private readonly LinearResampler _resampler;
    private readonly Func<long> _nowFrame;
    private readonly int _channels, _bits;
    private readonly bool _isFloat;
    private readonly ManualResetEventSlim _stopped = new();
    private readonly string _label;
    private bool _started;
    public string Label => _label;

    public AudioInput(WasapiCapture capture, AudioMixer mixer, Func<long> nowFrame, string label)
    {
        _capture = capture; _mixer = mixer; _nowFrame = nowFrame; _label = label;
        var f = capture.WaveFormat;
        _channels = f.Channels;
        _bits = f.BitsPerSample;
        _isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat || (f is WaveFormatExtensible x && x.SubFormat == FloatSubtype);
        if (_channels <= 0 || _bits is not (16 or 24 or 32)) throw new InvalidOperationException($"unsupported {label} format {f}");
        _resampler = new LinearResampler(f.SampleRate);
        capture.DataAvailable += OnData;
        capture.RecordingStopped += (_, e) =>
        {
            if (e.Exception is not null) PinpointLog.Capture.Error($"{_label} stopped: {e.Exception.Message}");
            _stopped.Set();
        };
    }

    /// <summary>Starts capturing; returns what went wrong, or null.</summary>
    public string? TryStart()
    {
        try
        {
            _capture.StartRecording();
            _started = true;
            return null;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            return e.Message;
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        try
        {
            if (e.BytesRecorded <= 0) return;
            var stereo = AudioMath.ToStereoFloat(e.Buffer.AsSpan(0, e.BytesRecorded), _channels, _bits, _isFloat);
            _mixer.Write(_source, _resampler.Process(stereo), _nowFrame());
        }
        catch (Exception ex) { PinpointLog.Capture.Error($"{_label} data: {ex.Message}"); }
    }

    public void Stop()
    {
        if (!_started) return;
        _started = false;
        try
        {
            _capture.StopRecording();
            _stopped.Wait(1000);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException) { PinpointLog.Capture.Error($"{_label} stop: {e.Message}"); }
    }

    public void Dispose()
    {
        _capture.DataAvailable -= OnData;
        try { _capture.Dispose(); } catch (COMException) { }
        _stopped.Dispose();
    }
}

/// <summary>A hardware D3D11 device that Windows.Graphics.Capture, the video processor and Media Foundation share.</summary>
internal sealed class Gpu : IDisposable
{
    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    public ID3D11VideoDevice VideoDevice { get; }
    public ID3D11VideoContext VideoContext { get; }
    public IDirect3DDevice WinRtDevice { get; }

    public Gpu(bool video = true)
    {
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0];
        var flags = DeviceCreationFlags.BgraSupport | (video ? DeviceCreationFlags.VideoSupport : DeviceCreationFlags.None);
        var result = D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, flags, levels, out ID3D11Device? device, out ID3D11DeviceContext? context);
        if (result.Failure || device is null || context is null)
            throw new InvalidOperationException("This PC's graphics driver can't record video (no Direct3D 11 video support).");
        Device = device;
        Context = context;
        // Media Foundation uses the device from its own threads.
        using (var mt = device.QueryInterface<ID3D11Multithread>()) mt.SetMultithreadProtected(true);
        VideoDevice = video ? device.QueryInterface<ID3D11VideoDevice>() : null!;
        VideoContext = video ? context.QueryInterface<ID3D11VideoContext>() : null!;
        WinRtDevice = CaptureInterop.WrapDevice(device);
    }

    public void Dispose()
    {
        (WinRtDevice as IDisposable)?.Dispose();
        VideoContext?.Dispose();
        VideoDevice?.Dispose();
        Context.Dispose();
        Device.Dispose();
    }
}

/// <summary>Crops, scales and converts BGRA capture frames to NV12 with the GPU's video processor.</summary>
internal sealed class VideoScaler : IDisposable
{
    private readonly Gpu _gpu;
    private readonly ID3D11VideoProcessorEnumerator _enumerator;
    private readonly ID3D11VideoProcessor _processor;
    private readonly int _outWidth, _outHeight;
    public uint InputWidth { get; }
    public uint InputHeight { get; }

    public VideoScaler(Gpu gpu, int inWidth, int inHeight, int outWidth, int outHeight)
    {
        _gpu = gpu;
        InputWidth = (uint)inWidth; InputHeight = (uint)inHeight;
        _outWidth = outWidth; _outHeight = outHeight;
        var desc = new VideoProcessorContentDescription
        {
            InputFrameFormat = VideoFrameFormat.Progressive,
            InputFrameRate = new Rational(30, 1),
            InputWidth = (uint)inWidth,
            InputHeight = (uint)inHeight,
            OutputFrameRate = new Rational(30, 1),
            OutputWidth = (uint)outWidth,
            OutputHeight = (uint)outHeight,
            Usage = VideoUsage.PlaybackNormal,
        };
        _enumerator = gpu.VideoDevice.CreateVideoProcessorEnumerator(desc);
        _processor = gpu.VideoDevice.CreateVideoProcessor(_enumerator, 0);
        gpu.VideoContext.VideoProcessorSetStreamFrameFormat(_processor, 0, VideoFrameFormat.Progressive);
        gpu.VideoContext.VideoProcessorSetStreamAutoProcessingMode(_processor, 0, false);
        gpu.VideoContext.VideoProcessorSetOutputBackgroundColor(_processor, false, new VideoColor { Rgba = new VideoColorRgba { R = 0, G = 0, B = 0, A = 1 } });
    }

    /// <summary>A new NV12 texture (owned by the caller) holding <paramref name="src"/> fitted into <paramref name="dest"/>.</summary>
    public ID3D11Texture2D Convert(ID3D11Texture2D input, RectD src, (int X, int Y, int Width, int Height) dest)
    {
        // A fresh texture per frame: the encoder may still be reading the previous one.
        var desc = new Texture2DDescription(Format.NV12, (uint)_outWidth, (uint)_outHeight, 1, 1, BindFlags.RenderTarget,
                                            ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None);
        var output = _gpu.Device.CreateTexture2D(in desc);
        try
        {
            using var outView = _gpu.VideoDevice.CreateVideoProcessorOutputView(output, _enumerator,
                new VideoProcessorOutputViewDescription { ViewDimension = VideoProcessorOutputViewDimension.Texture2D });
            using var inView = _gpu.VideoDevice.CreateVideoProcessorInputView(input, _enumerator,
                new VideoProcessorInputViewDescription { ViewDimension = VideoProcessorInputViewDimension.Texture2D });
            var ctx = _gpu.VideoContext;
            ctx.VideoProcessorSetStreamSourceRect(_processor, 0, true, new Vortice.RawRect((int)src.X, (int)src.Y, (int)src.MaxX, (int)src.MaxY));
            ctx.VideoProcessorSetStreamDestRect(_processor, 0, true, new Vortice.RawRect(dest.X, dest.Y, dest.X + dest.Width, dest.Y + dest.Height));
            ctx.VideoProcessorSetOutputTargetRect(_processor, true, new Vortice.RawRect(0, 0, _outWidth, _outHeight));
            var streams = new[] { new VideoProcessorStream { Enable = true, InputSurface = inView } };
            ctx.VideoProcessorBlt(_processor, outView, 0, 1, streams).CheckError();
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _processor.Dispose();
        _enumerator.Dispose();
    }
}

/// <summary>
/// An MP4 file written by Media Foundation's sink writer: H.264 video from NV12 GPU textures (hardware encoder when available)
/// and optional AAC audio from 48 kHz stereo PCM. Falls back to copying frames to memory when the GPU path can't be set up.
/// </summary>
internal sealed class Mp4Writer : IDisposable
{
    private static readonly Guid IidTexture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private readonly object _lock = new();
    private readonly Gpu _gpu;
    private readonly int _width, _height;
    private IMFSinkWriter? _writer;
    private IMFDXGIDeviceManager? _manager;
    private ID3D11Texture2D? _staging;
    private int _video, _audio = -1;
    private bool _finished;
    public bool UsesGpu { get; private set; }

    public Mp4Writer(string path, int width, int height, bool audio, Gpu gpu)
    {
        _gpu = gpu; _width = width; _height = height;
        try
        {
            _manager = MediaFactory.MFCreateDXGIDeviceManager();
            _manager.ResetDevice(gpu.Device).CheckError();
            Open(path, audio, gpu: true);
            UsesGpu = true;
        }
        catch (Exception e) when (e is COMException or SharpGen.Runtime.SharpGenException)
        {
            PinpointLog.Capture.Error($"GPU encoder setup failed, using system memory: {e.Message}");
            _writer?.Dispose();
            _writer = null;
            _manager?.Dispose();
            _manager = null;
            if (File.Exists(path)) File.Delete(path);
            Open(path, audio, gpu: false);
        }
    }

    private static ulong Pack(uint hi, uint lo) => (ulong)hi << 32 | lo;

    private void Open(string path, bool audio, bool gpu)
    {
        using var attrs = MediaFactory.MFCreateAttributes(4);
        attrs.Set(SinkWriterAttributeKeys.ReadwriteEnableHardwareTransforms, 1u);
        // Live capture: a throttled write could block while the file waits for the other stream, which needs the same lock.
        attrs.Set(SinkWriterAttributeKeys.DisableThrottling, 1u);
        attrs.Set(TranscodeAttributeKeys.TranscodeContainertype, TranscodeContainerTypeGuids.Mpeg4);
        if (gpu) attrs.Set(SinkWriterAttributeKeys.D3DManager, _manager!);
        _writer = MediaFactory.MFCreateSinkWriterFromURL(path, null!, attrs);

        uint bitrate = (uint)Math.Clamp(_width * (long)_height * 30 / 10, 2_000_000, 12_000_000);
        using (var output = MediaFactory.MFCreateMediaType())
        {
            output.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            output.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
            output.Set(MediaTypeAttributeKeys.AvgBitrate, bitrate);
            output.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);     // progressive
            output.Set(MediaTypeAttributeKeys.FrameSize, Pack((uint)_width, (uint)_height));
            output.Set(MediaTypeAttributeKeys.FrameRate, Pack(30, 1));
            output.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pack(1, 1));
            output.Set(MediaTypeAttributeKeys.Mpeg2Profile, 77u);     // H.264 Main
            _video = _writer.AddStream(output);
        }
        using (var input = MediaFactory.MFCreateMediaType())
        {
            input.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            input.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
            input.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
            input.Set(MediaTypeAttributeKeys.FrameSize, Pack((uint)_width, (uint)_height));
            input.Set(MediaTypeAttributeKeys.FrameRate, Pack(30, 1));
            input.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pack(1, 1));
            input.Set(MediaTypeAttributeKeys.DefaultStride, (uint)_width);
            _writer.SetInputMediaType(_video, input, null!);
        }
        if (audio)
        {
            using (var output = MediaFactory.MFCreateMediaType())
            {
                output.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
                output.Set(MediaTypeAttributeKeys.Subtype, AudioFormatGuids.Aac);
                output.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
                output.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)AudioMixer.SampleRate);
                output.Set(MediaTypeAttributeKeys.AudioNumChannels, (uint)AudioMixer.Channels);
                output.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, 24000u);   // 192 kbit/s
                _audio = _writer.AddStream(output);
            }
            using var input = MediaFactory.MFCreateMediaType();
            input.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
            input.Set(MediaTypeAttributeKeys.Subtype, AudioFormatGuids.Pcm);
            input.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
            input.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)AudioMixer.SampleRate);
            input.Set(MediaTypeAttributeKeys.AudioNumChannels, (uint)AudioMixer.Channels);
            input.Set(MediaTypeAttributeKeys.AudioBlockAlignment, (uint)(AudioMixer.Channels * 2));
            input.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, (uint)(AudioMixer.SampleRate * AudioMixer.Channels * 2));
            _writer.SetInputMediaType(_audio, input, null!);
        }
        _writer.BeginWriting();
    }

    public void WriteVideo(ID3D11Texture2D nv12, long time, long duration)
    {
        lock (_lock)
        {
            if (_finished || _writer is null) return;
            using var buffer = UsesGpu ? GpuBuffer(nv12) : MemoryBuffer(nv12);
            using var sample = MediaFactory.MFCreateSample();
            sample.AddBuffer(buffer);
            sample.SampleTime = time;
            sample.SampleDuration = duration;
            _writer.WriteSample(_video, sample);
        }
    }

    private static IMFMediaBuffer GpuBuffer(ID3D11Texture2D texture)
    {
        var buffer = MediaFactory.MFCreateDXGISurfaceBuffer(IidTexture2D, texture, 0, false);
        using var twoD = buffer.QueryInterface<IMF2DBuffer>();
        buffer.CurrentLength = twoD.ContiguousLength;
        return buffer;
    }

    /// <summary>Copies an NV12 texture into system memory for a software encoder.</summary>
    private IMFMediaBuffer MemoryBuffer(ID3D11Texture2D texture)
    {
        if (_staging is null)
        {
            var desc = new Texture2DDescription(Format.NV12, (uint)_width, (uint)_height, 1, 1, BindFlags.None,
                                                ResourceUsage.Staging, CpuAccessFlags.Read, 1, 0, ResourceOptionFlags.None);
            _staging = _gpu.Device.CreateTexture2D(in desc);
        }
        _gpu.Context.CopyResource(_staging, texture);
        int size = _width * _height * 3 / 2;
        var buffer = MediaFactory.MFCreateMemoryBuffer(size);
        var mapped = _gpu.Context.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            buffer.Lock(out var dst, out _, out _);
            try
            {
                // Y plane (height rows), then the interleaved UV plane (height / 2 rows), both at the texture's row pitch.
                for (int row = 0; row < _height * 3 / 2; row++)
                    CopyRow(mapped.DataPointer + row * (int)mapped.RowPitch, dst + row * _width, _width);
            }
            finally { buffer.Unlock(); }
        }
        finally { _gpu.Context.Unmap(_staging, 0); }
        buffer.CurrentLength = size;
        return buffer;
    }

    private static unsafe void CopyRow(IntPtr src, IntPtr dst, int bytes) =>
        Buffer.MemoryCopy((void*)src, (void*)dst, bytes, bytes);

    public void WriteAudio(byte[] pcm, long time, long duration)
    {
        lock (_lock)
        {
            if (_finished || _writer is null || _audio < 0 || pcm.Length == 0) return;
            using var buffer = MediaFactory.MFCreateMemoryBuffer(pcm.Length);
            buffer.Lock(out var dst, out _, out _);
            try { Marshal.Copy(pcm, 0, dst, pcm.Length); }
            finally { buffer.Unlock(); }
            buffer.CurrentLength = pcm.Length;
            using var sample = MediaFactory.MFCreateSample();
            sample.AddBuffer(buffer);
            sample.SampleTime = time;
            sample.SampleDuration = duration;
            _writer.WriteSample(_audio, sample);
        }
    }

    public void Finish()
    {
        lock (_lock)
        {
            if (_finished || _writer is null) return;
            _finished = true;
            _writer.Finalize();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _finished = true;
            _writer?.Dispose();
            _writer = null;
        }
        _staging?.Dispose();
        _manager?.Dispose();
    }
}

/// <summary>COM interop Windows.Graphics.Capture needs: capture items for an HMONITOR or HWND, and D3D11 objects behind WinRT wrappers.</summary>
internal static unsafe class CaptureInterop
{
    private static readonly Guid IidCaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid IidCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid IidDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid IidTexture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    public static IDirect3DDevice WrapDevice(ID3D11Device device)
    {
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var raw));
        try { return MarshalInterface<IDirect3DDevice>.FromAbi(raw); }
        finally { Marshal.Release(raw); }
    }

    public static GraphicsCaptureItem ForMonitor(IntPtr monitor) => CreateItem(monitor, slot: 4);
    public static GraphicsCaptureItem ForWindow(IntPtr window) => CreateItem(window, slot: 3);

    // IGraphicsCaptureItemInterop: IUnknown's three methods, then CreateForWindow (3) and CreateForMonitor (4).
    private static GraphicsCaptureItem CreateItem(IntPtr handle, int slot)
    {
        var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var iidInterop = IidCaptureItemInterop;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(factory.ThisPtr, ref iidInterop, out var interop));
        try
        {
            var create = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)(*(IntPtr**)interop)[slot];
            var iid = IidCaptureItem;
            IntPtr item;
            int hr = create(interop, handle, &iid, &item);
            if (hr < 0) throw new InvalidOperationException($"Windows couldn't start capturing that {(slot == 4 ? "display" : "window")} (0x{hr:X8}).");
            try { return GraphicsCaptureItem.FromAbi(item); }
            finally { Marshal.Release(item); }
        }
        finally { Marshal.Release(interop); }
    }

    /// <summary>The D3D11 texture behind a capture frame's surface (the caller disposes it).</summary>
    public static ID3D11Texture2D Texture(IDirect3DSurface surface)
    {
        var unknown = MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        try
        {
            var iidAccess = IidDxgiInterfaceAccess;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, ref iidAccess, out var access));
            try
            {
                // IDirect3DDxgiInterfaceAccess::GetInterface is the first method after IUnknown.
                var get = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)(*(IntPtr**)access)[3];
                var iid = IidTexture2D;
                IntPtr texture;
                Marshal.ThrowExceptionForHR(get(access, &iid, &texture));
                return new ID3D11Texture2D(texture);
            }
            finally { Marshal.Release(access); }
        }
        finally { MarshalInterface<IDirect3DSurface>.DisposeAbi(unknown); }
    }
}

/// <summary>A single screenshot of a display with the pointer in it, through Windows.Graphics.Capture (GDI leaves the pointer out).</summary>
internal static class PointerShot
{
    public static PixelImage Capture(MonitorInfo monitor)
    {
        // Not disposed: a frame that arrives after the timeout may still set it.
        var got = new ManualResetEventSlim();
        using var gpu = new Gpu(video: false);
        var item = CaptureInterop.ForMonitor(monitor.Handle);
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(gpu.WinRtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = true;
        PixelImage? image = null;
        Exception? error = null;
        void OnFrame(Direct3D11CaptureFramePool p, object _)
        {
            if (got.IsSet) return;
            try
            {
                using var frame = p.TryGetNextFrame();
                if (frame is null) return;
                image = Read(gpu, frame);
            }
            catch (Exception e) { error = e; }
            got.Set();
        }
        pool.FrameArrived += OnFrame;
        session.StartCapture();
        bool arrived = got.Wait(2000);
        pool.FrameArrived -= OnFrame;
        if (error is not null) throw new InvalidOperationException($"Couldn't read the screen: {error.Message}", error);
        if (!arrived || image is null) throw new TimeoutException("Windows didn't send a picture of the screen.");
        return image;
    }

    private static PixelImage Read(Gpu gpu, Direct3D11CaptureFrame frame)
    {
        using var texture = CaptureInterop.Texture(frame.Surface);
        var size = frame.ContentSize;
        var full = texture.Description;
        uint w = (uint)Math.Min(size.Width, (int)full.Width), h = (uint)Math.Min(size.Height, (int)full.Height);
        var desc = new Texture2DDescription(Format.B8G8R8A8_UNorm, w, h, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read, 1, 0,
                                            ResourceOptionFlags.None);
        using var staging = gpu.Device.CreateTexture2D(in desc);
        gpu.Context.CopySubresourceRegion(staging, 0, 0, 0, 0, texture, 0, new Vortice.Mathematics.Box(0, 0, 0, (int)w, (int)h, 1));
        var mapped = gpu.Context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try { return Bgrx.ToPixelImage(mapped.DataPointer, (int)mapped.RowPitch, (int)w, (int)h, 0); }
        finally { gpu.Context.Unmap(staging, 0); }
    }
}
