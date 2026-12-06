using System.Diagnostics;
using System.IO;
using Pinpoint.Core;

namespace Pinpoint.App;

internal sealed partial class AppController
{
    private System.Windows.Threading.DispatcherTimer? _recordingTimer;

    private void StartRecording(RecordTarget target, string? app)
    {
        if (_recorder is { } rc) _ = rc.Record(target, app, AppSettings.Shared.CaptureDelay);
    }

    private void RecordingImported(CaptureMeta meta, PixelImage? poster)
    {
        _lastCapture = meta.Id;
        LibraryChanged?.Invoke();
        if (AppSettings.Shared.OpenEditorAfterCapture && Library.VideoPath(meta.Id) is { } video) OpenInDefaultApp(video);
        else Notify("Recording saved", "Saved to your library. Click to open it.");
        if (poster is not null) PostProcess(meta, poster, StillCapturePublication.Unprotected(poster));
        _ = RecordingHandoffBuilder.Shared.Build(meta.Id, Library);
    }

    public static void OpenInDefaultApp(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            ShowError("Couldn't open the file", e.Message);
        }
    }

    /// <summary>A red tray icon with the elapsed time, and the Stop item, while a recording runs.</summary>
    private void UpdateRecordingUI()
    {
        var state = _recorder?.Current ?? RecordingController.State.Idle;
        bool active = state is RecordingController.State.Recording or RecordingController.State.Finishing;
        if (_stopItem is not null && _stopSeparator is not null)
        {
            _stopItem.Visible = _stopSeparator.Visible = active;
            _stopItem.Text = state == RecordingController.State.Finishing ? "Saving Recording…" : "Stop Recording";
            _stopItem.Enabled = state == RecordingController.State.Recording;
        }
        if (active)
        {
            _recordingIcon ??= MakeRecordingIcon();
            _tray.Icon = _recordingIcon;
            UpdateElapsed();
            if (_recordingTimer is null)
            {
                _recordingTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _recordingTimer.Tick += (_, _) => UpdateElapsed();
                _recordingTimer.Start();
            }
        }
        else
        {
            _recordingTimer?.Stop();
            _recordingTimer = null;
            _tray.Icon = _appIcon;
            _tray.Text = "Pinpoint";
        }
    }

    private void UpdateElapsed()
    {
        if (_recorder?.Current == RecordingController.State.Finishing) { _tray.Text = "Pinpoint is saving the recording"; return; }
        if (_recorder?.StartedAt is not { } start) return;
        _tray.Text = $"Pinpoint is recording {RecordingHandoff.Timestamp((DateTime.UtcNow - start).TotalSeconds)}";
    }

    private static System.Drawing.Icon MakeRecordingIcon()
    {
        using var bmp = new System.Drawing.Bitmap(32, 32);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(System.Drawing.Color.Transparent);
            using var ring = new System.Drawing.Pen(System.Drawing.Color.White, 3);
            using var fill = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(0xE8, 0x1E, 0x25));
            g.FillEllipse(fill, 3, 3, 26, 26);
            g.DrawEllipse(ring, 3, 3, 26, 26);
        }
        var handle = bmp.GetHicon();
        try { return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(handle).Clone(); }
        finally { Native.DestroyIcon(handle); }
    }
}
