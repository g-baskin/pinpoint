using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>The single source of truth for recording state. Every way a recording ends goes through Finish. UI thread only.</summary>
internal sealed class RecordingController(LibraryStore library, Dispatcher ui)
{
    public enum State { Idle, Countdown, Starting, Recording, Finishing }
    private enum Reason { User, Quit, Failed }

    private State _state = State.Idle;
    private ScreenRecorder? _recorder;
    private RecordingOutline? _outline;
    private string? _app;
    private Exception? _startFailure;
    private Action? _quitWhenStarted;
    private Task? _finishing;

    public State Current
    {
        get => _state;
        private set { _state = value; Changed?.Invoke(); }
    }

    public DateTime? StartedAt { get; private set; }
    public event Action? Changed;
    public Action<CaptureMeta, PixelImage?>? Imported { get; set; }
    public Action<string>? Notice { get; set; }
    public Action<string, string>? Error { get; set; }

    /// <summary>Starting, recording or finishing: a file may exist that must be saved before quitting.</summary>
    public bool HoldsRecording => Current is State.Starting or State.Recording or State.Finishing;

    public async Task Record(RecordTarget target, string? app, int delay)
    {
        if (Current != State.Idle) return;
        if (delay > 0)
        {
            Current = State.Countdown;
            bool ok = await Countdown.Run(delay, target.Monitor);
            if (Current != State.Countdown) return;
            if (!ok) { Current = State.Idle; return; }
        }
        Current = State.Starting;
        _app = app;
        _startFailure = null;
        var s = AppSettings.Shared;
        var options = new RecordingOptions(s.ShowPointerInRecordings, s.RecordSystemAudio, s.RecordMicrophone);
        var dir = Path.Combine(Path.GetTempPath(), $"pinpoint-{Guid.NewGuid():N}");
        var rec = new ScreenRecorder(target, options, Path.Combine(dir, RecordingGeometry.FileName(DateTime.UtcNow)));
        rec.Failed += e => ui.BeginInvoke(() => RecorderFailed(rec, e));
        _recorder = rec;
        try
        {
            Directory.CreateDirectory(dir);
            await Task.Run(rec.Start);
        }
        catch (Exception e)
        {
            PinpointLog.Capture.Error($"recording failed to start: {e}");
            await Task.Run(rec.Dispose);
            Reset();
            if (TakeQuit() is { } q) { q(); return; }
            Error?.Invoke("Couldn't start recording", Describe(e) + ".");
            return;
        }
        StartedAt = DateTime.UtcNow;
        Current = State.Recording;
        try { _outline = new RecordingOutline(target, StartedAt.Value, Stop); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            PinpointLog.Capture.Error($"recording outline: {e.Message}");
        }
        if (TakeQuit() is { } quit) { await End(Reason.Quit); quit(); return; }
        if (_startFailure is { } failure) { await End(Reason.Failed, failure); return; }
        if (rec.MicrophoneNote is { } note) Notice?.Invoke(note);
    }

    private Action? TakeQuit()
    {
        var q = _quitWhenStarted;
        _quitWhenStarted = null;
        return q;
    }

    public void Stop() => _ = End(Reason.User);

    /// <summary>Ends the recording once; while it's already finishing, returns that same work so callers can wait for the save.</summary>
    private Task End(Reason reason, Exception? error = null)
    {
        if (Current == State.Recording) _finishing = Finish(reason, error);
        return _finishing ?? Task.CompletedTask;
    }

    /// <summary>Saves any recording in progress, then calls <paramref name="done"/> (used when Pinpoint quits).</summary>
    public async void StopForQuit(Action done)
    {
        switch (Current)
        {
            case State.Idle: done(); break;
            case State.Countdown: Countdown.Cancel(); done(); break;
            case State.Starting: _quitWhenStarted = done; break;
            default:
                // Waits for the whole save, however long moving a big file takes.
                await End(Reason.Quit);
                done();
                break;
        }
    }

    private void RecorderFailed(ScreenRecorder rec, Exception e)
    {
        if (!ReferenceEquals(rec, _recorder)) return;
        switch (Current)
        {
            case State.Starting: _startFailure = e; break;
            case State.Recording: _ = End(Reason.Failed, e); break;
        }
    }

    /// <summary>The one place a recording ends. Runs once; later calls while finishing are ignored.</summary>
    private async Task Finish(Reason reason, Exception? error = null)
    {
        if (Current != State.Recording || _recorder is not { } rec) return;
        Current = State.Finishing;
        HideOutline();
        // Disposing closes the file so it can be read and moved into the library.
        await Task.Run(rec.Dispose);
        var (playable, poster) = await Task.Run(() => VideoFile.Probe(rec.Path));
        CaptureMeta? imported = null;
        Action? after = null;
        if (playable)
        {
            var name = $"{(string.IsNullOrWhiteSpace(_app) ? "Screen" : _app)} recording {DateTime.Now:g}";
            var app = _app;
            try
            {
                imported = await Task.Run(() => library.CreateRecording(rec.Path, poster, rec.Width, rec.Height, name, app));
                if (reason == Reason.Failed)
                {
                    var text = $"Recording stopped early: {Describe(error)}. Saved what was recorded.";
                    after = () => Notice?.Invoke(text);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or LibraryException)
            {
                PinpointLog.Storage.Error($"couldn't save recording: {e.Message}");
                var kept = await Task.Run(() => Rescue(rec.Path));
                var text = kept is null ? e.Message : $"{e.Message}\n\nThe video was kept at {kept}.";
                if (reason != Reason.Quit) after = () => Error?.Invoke("Couldn't save the recording to the library", text);
            }
        }
        else
        {
            // Unreadable here doesn't always mean worthless; keep anything that was written.
            var kept = await Task.Run(() => Rescue(rec.Path));
            var where = kept is null ? "Nothing was saved." : $"The video file was kept at {kept}.";
            if (reason == Reason.Quit) PinpointLog.Capture.Error("recording produced no playable video on quit");
            else if (reason == Reason.Failed) after = () => Error?.Invoke("Recording stopped", $"{Describe(error)}. {where}");
            else after = () => Error?.Invoke("Recording failed", $"The recording didn't produce a playable video. {where}");
        }
        // Reset before any dialog, so a modal message never holds the recorder in the finishing state.
        Reset();
        if (imported is not null) Imported?.Invoke(imported, poster);
        after?.Invoke();
    }

    /// <summary>Moves a non-empty video out of the temp folder to Videos\Pinpoint before cleanup; returns where, or null.</summary>
    private static string? Rescue(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0) return null;
            var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrEmpty(videos)) videos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");
            var dir = Path.Combine(videos, "Pinpoint");
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, Path.GetFileName(path));
            if (File.Exists(dest)) dest = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(path)} {Guid.NewGuid():N}.mp4");
            File.Move(path, dest);
            return dest;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            PinpointLog.Storage.Error($"couldn't keep the recording: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Windows is signing out or shutting down: finish the file and add it to the library right now, on this thread.
    /// There's no time for dialogs or the handoff; those happen next time.
    /// </summary>
    public void SaveForSessionEnd()
    {
        if (Current != State.Recording || _recorder is not { } rec) return;
        Current = State.Finishing;
        HideOutline();
        try
        {
            rec.Dispose();
            var (playable, poster) = VideoFile.Probe(rec.Path);
            if (playable) library.CreateRecording(rec.Path, poster, rec.Width, rec.Height, $"{(string.IsNullOrWhiteSpace(_app) ? "Screen" : _app)} recording {DateTime.Now:g}", _app);
            else Rescue(rec.Path);
        }
        catch (Exception e)
        {
            PinpointLog.Capture.Error($"saving the recording at sign-out: {e.Message}");
            Rescue(rec.Path);
        }
        Reset();
    }

    /// <summary>Removes temp folders left by a recording that never finished (Pinpoint or Windows stopped mid-way), after a day.</summary>
    public static void CleanUpOldTempFolders()
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(Path.GetTempPath(), "pinpoint-*"))
            {
                var name = Path.GetFileName(dir);
                if (name.Length != "pinpoint-".Length + 32 || !Guid.TryParseExact(name["pinpoint-".Length..], "N", out _)) continue;
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) < TimeSpan.FromDays(1)) continue;
                try { Directory.Delete(dir, true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { PinpointLog.Capture.Error($"temp cleanup: {e.Message}"); }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { PinpointLog.Capture.Error($"temp cleanup: {e.Message}"); }
    }

    private void Reset()
    {
        if (_recorder?.Path is { } path && Path.GetDirectoryName(path) is { } dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { PinpointLog.Capture.Error($"temp cleanup: {e.Message}"); }
        }
        HideOutline();
        _recorder = null;
        StartedAt = null;
        _app = null;
        _startFailure = null;
        _finishing = null;
        Current = State.Idle;
    }

    private void HideOutline()
    {
        _outline?.Close();
        _outline = null;
    }

    private static string Describe(Exception? e)
    {
        var text = (e?.Message ?? "").Trim().TrimEnd('.', ' ');
        return text.Length == 0 ? (e is COMException c ? $"error 0x{c.HResult:X8}" : "an unknown error") : text;
    }
}
