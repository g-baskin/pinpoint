using System.IO;
using Pinpoint.Core;

namespace Pinpoint.App;

internal sealed partial class AppController
{
    private readonly List<SelectionOverlay> _overlays = [];
    private bool _capturing;
    private ScrollCaptureSession? _scrollSession;

    private static bool IsRecording(CaptureMode m) => m is CaptureMode.RecordArea or CaptureMode.RecordScreen;

    public async void Capture(CaptureMode mode)
    {
        // Any capture or record shortcut during a countdown cancels it and starts nothing new.
        if (Countdown.IsRunning) { Countdown.Cancel(); return; }
        if (IsRecording(mode) && _recorder is { } rc)
        {
            // The record shortcuts stop a recording in progress.
            if (rc.Current == RecordingController.State.Recording) { rc.Stop(); return; }
            if (rc.Current != RecordingController.State.Idle) return;
        }
        // During a scrolling capture its shortcut means "Done"; other captures wait until it ends.
        if (_scrollSession is { } session) { if (mode == CaptureMode.Scrolling) session.Finish(); return; }
        if (_capturing) return;
        _capturing = true;
        try
        {
            var mouseMonitor = ScreenCapture.MonitorUnderCursor();
            var frontApp = ScreenCapture.ForegroundAppName();
            var frontWindow = Native.GetForegroundWindow();
            if (mode == CaptureMode.RecordScreen) { _capturing = false; StartRecording(new RecordTarget.Screen(mouseMonitor), frontApp); return; }
            // Recordings count down after the area is picked; screenshots before the screen is grabbed.
            int delay = IsRecording(mode) ? 0 : AppSettings.Shared.CaptureDelay;
            if (delay > 0 && !await Countdown.Run(delay, mouseMonitor)) { _capturing = false; return; }
            if (mode == CaptureMode.Screen) { await Finish(await Task.Run(() => ScreenCapture.Screenshot(mouseMonitor)), frontApp); return; }
            if (mode == CaptureMode.AllScreens) { await Finish(await Task.Run(ScreenCapture.ScreenshotAll), frontApp); return; }

            var windows = ScreenCapture.VisibleWindows();
            // Freeze every display and show the picker on all of them at once.
            var monitors = ScreenCapture.Monitors();
            bool recording = mode == CaptureMode.RecordArea;
            // The picker for a recording only needs the picture; the pointer would just get in the way there.
            var frozen = await Task.Run(() => monitors.Select(m => (m, img: recording ? ScreenCapture.CaptureMonitor(m) : ScreenCapture.Screenshot(m))).ToList());
            foreach (var (m, img) in frozen)
            {
                var overlay = new SelectionOverlay(m, img, windows, preferWindow: mode == CaptureMode.Window, allowScrolling: true,
                                                   scrolling: mode == CaptureMode.Scrolling, result => OnSelection(result, img, m, mode, frontApp, frontWindow),
                                                   recording: recording);
                _overlays.Add(overlay);
            }
            foreach (var o in _overlays.Where(o => o.Monitor.Handle != mouseMonitor.Handle)) o.Present(makeKey: false);
            _overlays.FirstOrDefault(o => o.Monitor.Handle == mouseMonitor.Handle)?.Present(makeKey: true);
        }
        catch (Exception e)
        {
            _capturing = false;
            PinpointLog.Capture.Error($"capture failed: {e}");
            ShowError("Couldn't capture the screen", e.Message);
        }
    }

    private async void OnSelection(SelectionResult result, PixelImage frozen, MonitorInfo monitor, CaptureMode mode, string? app, IntPtr frontWindow)
    {
        foreach (var o in _overlays) o.Dismiss();
        _overlays.Clear();
        if (mode == CaptureMode.RecordArea)
        {
            _capturing = false;
            switch (result)
            {
                case SelectionResult.Region r when r.Rect == new RectD(0, 0, frozen.Width, frozen.Height):
                    StartRecording(new RecordTarget.Screen(monitor), app);
                    break;
                case SelectionResult.Region r:
                    StartRecording(new RecordTarget.Area(monitor, r.Rect), app);
                    break;
                case SelectionResult.Window w:
                    StartRecording(new RecordTarget.Window(monitor, w.Info), w.Info.Owner.Length > 0 ? w.Info.Owner : app);
                    break;
            }
            return;
        }
        try
        {
            switch (result)
            {
                case SelectionResult.Region r when frozen.Crop(r.Rect) is { } img:
                    await Finish(img, app);
                    break;
                case SelectionResult.Window w:
                    // Window mode grabs the window itself (even parts hidden behind others); area mode keeps what was on screen.
                    var win = mode == CaptureMode.Window ? await Task.Run(() => ScreenCapture.CaptureWindow(w.Info)) : null;
                    if ((win ?? frozen.Crop(w.Rect)) is { } shot) await Finish(shot, w.Info.Owner.Length > 0 ? w.Info.Owner : app);
                    else _capturing = false;
                    break;
                case SelectionResult.Scrolling s:
                    await StartScrolling(s.Rect.Offset(monitor.Bounds.X, monitor.Bounds.Y), monitor, app, frontWindow);
                    break;
                case SelectionResult.AllScreens:
                    // Let the overlays disappear before grabbing the live screens.
                    await Task.Delay(120);
                    await Finish(await Task.Run(ScreenCapture.ScreenshotAll), app);
                    break;
                default:
                    _capturing = false;
                    break;
            }
        }
        catch (Exception e)
        {
            _capturing = false;
            PinpointLog.Capture.Error($"capture failed: {e}");
            ShowError("Couldn't capture the screen", e.Message);
        }
    }

    private async Task StartScrolling(RectD region, MonitorInfo monitor, string? app, IntPtr frontWindow)
    {
        ScrollCaptureSession? session = null;
        session = new ScrollCaptureSession(region, monitor, frontWindow, async image =>
        {
            if (ReferenceEquals(_scrollSession, session)) _scrollSession = null;
            try
            {
                if (image is not null) await Finish(image, app); else _capturing = false;
            }
            catch (Exception e)
            {
                _capturing = false;
                PinpointLog.Capture.Error($"scrolling capture failed: {e}");
                ShowError("Couldn't finish the scrolling capture", e.Message);
            }
        });
        _scrollSession = session;
        try { await session.StartAsync(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // A session finished during start may already have been replaced by a newer one.
            if (!ReferenceEquals(_scrollSession, session)) return;
            _scrollSession = null;
            _capturing = false;
            PinpointLog.Capture.Error($"scrolling capture failed: {e}");
            ShowError("Couldn't start the scrolling capture", e.Message);
        }
    }

    private async Task Finish(PixelImage image, string? app)
    {
        var settings = AppSettings.Shared;
        bool openEditor = settings.OpenEditorAfterCapture, copy = settings.CopyAfterCapture;
        try
        {
            var name = $"{(string.IsNullOrWhiteSpace(app) ? "Screen" : app)} {DateTime.Now:g}";
            var (meta, review, copied) = await PublishStill(image, name, app, settings.AutoRedactOnCapture, copy, settings.RedactTerms);
            _lastCapture = meta.Id;
            if (openEditor || review)
            {
                Workspace.Open(meta, image);
                ShowMain();
            }
            if (review) NotifyRedactionReview(meta.Id, copy);
            else if (!openEditor) Notify("Captured", copied ? "Saved to your library and copied. Click to open it." : "Saved to your library. Click to open it.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowError("Couldn't save the capture", e.Message);
        }
        finally { _capturing = false; }
    }
}
