using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Pinpoint.Core;
using Forms = System.Windows.Forms;

namespace Pinpoint.App;

internal enum CaptureMode { Area, Window, Screen, AllScreens, Scrolling, RecordArea, RecordScreen }

/// <summary>The tray app: shortcuts, the capture flow and background naming of new captures.</summary>
internal sealed class AppController : IDisposable
{
    public static AppController? Shared { get; private set; }
    public static event Action? LibraryChanged;
    public static void RaiseLibraryChanged() => LibraryChanged?.Invoke();

    public LibraryStore Library { get; } = new();
    public WindowsVision Vision { get; } = new();
    private readonly Forms.NotifyIcon _tray = new();
    private readonly HotKeyCenter _hotKeys = new();
    private readonly List<SelectionOverlay> _overlays = [];
    private bool _capturing;
    private bool _importingImages;
    private Guid? _lastCapture;
    private MainWindow? _main;
    private SettingsWindow? _settings;
    private ScrollCaptureSession? _scrollSession;
    private RecordingController? _recorder;
    private Forms.ToolStripMenuItem? _stopItem, _micItem;
    private Forms.ToolStripSeparator? _stopSeparator;
    private readonly List<(int Seconds, Forms.ToolStripMenuItem Item)> _delayItems = [];
    private System.Windows.Threading.DispatcherTimer? _recordingTimer;
    private System.Drawing.Icon? _appIcon, _recordingIcon;
    private Action? _balloonAction;
    private Forms.ToolStripMenuItem? _updateItem;
    private System.Windows.Threading.DispatcherTimer? _updateTimer;
    private ReleaseInfo? _availableUpdate;
    private bool _checkingUpdates;
    // The component form also resolves when another assembly (the UI tests) is the entry point.
    public const string IconUri = "pack://application:,,,/Pinpoint;component/Assets/Pinpoint.ico";
    public Workspace Workspace { get; }

    public AppController()
    {
        Shared = this;
        Workspace = new Workspace(Library);
    }

    public void Start()
    {
        using (var s = Application.GetResourceStream(new Uri(IconUri))?.Stream)
            _appIcon = s is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(s);
        _tray.Icon = _appIcon;
        _recorder = new RecordingController(Library, Application.Current.Dispatcher)
        {
            Imported = RecordingImported,
            Notice = text => Notify("Recording", text),
            Error = ShowError,
        };
        _recorder.Changed += UpdateRecordingUI;
        _ = Task.Run(RecordingController.CleanUpOldTempFolders);
        AppSettings.Shared.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.RecordMicrophone) or nameof(AppSettings.CaptureDelay) or null) UpdateMenuChecks();
            if (e.PropertyName is nameof(AppSettings.StartMenuShortcut)) SyncWindowsIntegration();
            if (e.PropertyName is nameof(AppSettings.CheckForUpdates) && AppSettings.Shared.CheckForUpdates) _ = CheckForUpdates(userAsked: false);
        };
        SyncWindowsIntegration();
        _tray.Text = "Pinpoint";
        _tray.ContextMenuStrip = BuildMenu();
        _tray.DoubleClick += (_, _) => ShowMain();
        _tray.BalloonTipClicked += (_, _) => _balloonAction?.Invoke();
        _tray.Visible = true;

        const ModifierKeys mods = ModifierKeys.Control | ModifierKeys.Shift;
        var failed = new List<string>();
        void Reg(int id, Key key, string label, Action a) { if (!_hotKeys.Register(id, mods, key, a)) failed.Add($"Ctrl+Shift+{label}"); }
        Reg(1, Key.D1, "1", () => Capture(CaptureMode.Area));
        Reg(2, Key.D2, "2", () => Capture(CaptureMode.Window));
        Reg(3, Key.D3, "3", () => Capture(CaptureMode.Screen));
        Reg(5, Key.D4, "4", () => Capture(CaptureMode.AllScreens));
        Reg(6, Key.D5, "5", () => Capture(CaptureMode.Scrolling));
        Reg(7, Key.D6, "6", () => Capture(CaptureMode.RecordArea));
        Reg(8, Key.D7, "7", () => Capture(CaptureMode.RecordScreen));
        Reg(4, Key.L, "L", ShowLibrary);
        PinpointLog.App.Info($"launched; {Screens()} display(s); OCR available = {Vision.OcrAvailable}");
        if (failed.Count > 0)
            Notify("Some shortcuts are taken", $"Another app already uses {string.Join(", ", failed)}. Use the Pinpoint icon in the taskbar corner instead.");
        StartUpdateChecks();
        // Opening Pinpoint shows its window, like any normal app; it keeps running in the taskbar corner after you close it.
        ShowMain();
    }

    private static void SyncWindowsIntegration()
    {
        bool shortcut = AppSettings.Shared.StartMenuShortcut;
        _ = Task.Run(() => WindowsIntegration.Sync(shortcut));
    }

    private static int Screens() => ScreenCapture.Monitors().Count;

    private Forms.ContextMenuStrip BuildMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        Forms.ToolStripMenuItem Item(string title, string keys, Action a)
        {
            var i = new Forms.ToolStripMenuItem(title) { ShortcutKeyDisplayString = keys };
            i.Click += (_, _) => a();
            menu.Items.Add(i);
            return i;
        }
        _stopItem = Item("Stop Recording", "Ctrl+Shift+6", () => { if (_recorder?.Current == RecordingController.State.Recording) _recorder.Stop(); });
        _stopItem.Font = new System.Drawing.Font(_stopItem.Font, System.Drawing.FontStyle.Bold);
        _stopSeparator = new Forms.ToolStripSeparator();
        menu.Items.Add(_stopSeparator);
        Item("Capture Area or Window", "Ctrl+Shift+1", () => Capture(CaptureMode.Area));
        Item("Capture Window", "Ctrl+Shift+2", () => Capture(CaptureMode.Window));
        Item("Capture Full Screen", "Ctrl+Shift+3", () => Capture(CaptureMode.Screen));
        Item("Capture All Screens", "Ctrl+Shift+4", () => Capture(CaptureMode.AllScreens));
        Item("Scrolling Capture", "Ctrl+Shift+5", () => Capture(CaptureMode.Scrolling));
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item("Record Area or Window", "Ctrl+Shift+6", () => Capture(CaptureMode.RecordArea));
        Item("Record Full Screen", "Ctrl+Shift+7", () => Capture(CaptureMode.RecordScreen));
        _micItem = Item("Record Microphone", "", () => AppSettings.Shared.RecordMicrophone = !AppSettings.Shared.RecordMicrophone);
        var delay = new Forms.ToolStripMenuItem("Capture Delay");
        foreach (var seconds in CaptureDelay.Options)
        {
            var d = new Forms.ToolStripMenuItem(CaptureDelay.Label(seconds));
            d.Click += (_, _) => AppSettings.Shared.CaptureDelay = seconds;
            delay.DropDownItems.Add(d);
            _delayItems.Add((seconds, d));
        }
        menu.Items.Add(delay);
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item("Open Pinpoint", "", () => ShowMain());
        Item("Open Image…", "", OpenImage);
        Item("Library", "Ctrl+Shift+L", ShowLibrary);
        Item("Settings…", "", ShowSettings);
        Item("Open Log Folder", "", () => OpenFolder(AppPaths.LogsDir));
        _updateItem = Item("Update Available", "", () => { if (_availableUpdate is { } u) OpenReleasePage(u.Page); });
        _updateItem.Font = new System.Drawing.Font(_updateItem.Font, System.Drawing.FontStyle.Bold);
        _updateItem.Visible = false;
        Item("Check for Updates…", "", () => _ = CheckForUpdates(userAsked: true));
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item("Quit Pinpoint", "", Quit);
        UpdateMenuChecks();
        _stopItem.Visible = _stopSeparator.Visible = false;
        return menu;
    }

    private void UpdateMenuChecks()
    {
        if (_micItem is not null) _micItem.Checked = AppSettings.Shared.RecordMicrophone;
        foreach (var (seconds, item) in _delayItems) item.Checked = AppSettings.Shared.CaptureDelay == seconds;
    }

    /// <summary>Windows is signing out: save any recording now (called from SessionEnding, so it can't wait).</summary>
    public void SaveRecordingForSessionEnd() => _recorder?.SaveForSessionEnd();

    /// <summary>A recording in progress is stopped and saved to the library before Pinpoint quits.</summary>
    public void Quit()
    {
        if (_recorder is { HoldsRecording: true } or { Current: RecordingController.State.Countdown })
            _recorder.StopForQuit(() => Application.Current.Shutdown());
        else
        {
            Countdown.Cancel();
            Application.Current.Shutdown();
        }
    }

    // MARK: Capture flow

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

    private async Task<(CaptureMeta Meta, bool Review, bool Copied)> PublishStill(PixelImage image, string name, string? app,
        bool protect, bool copy, IReadOnlyList<string> terms)
    {
        var (meta, publication, saveFailed) = await Task.Run(() =>
        {
            var publication = StillCapturePublication.Prepare(image, protect, copy, terms,
                (pixels, words) => Analyzer.AnalyzeForPublication(Vision, pixels, words), StillCapturePublication.Flatten);
            var original = Library.Create(image, name, app);
            if (protect && publication.Image is { } rendered)
            {
                var marked = original with { Annotations = [.. publication.Annotations] };
                try { Library.Save(marked, rendered); return (marked, publication, false); }
                catch (Exception) { PinpointLog.Storage.Error("Couldn't save automatic redactions"); }
                return (original, publication, true);
            }
            return (original, publication, false);
        });
        bool copied = false;
        if (!saveFailed)
        {
            try { copied = publication.Copy(Bitmaps.CopyToClipboard); }
            catch (Exception) { PinpointLog.Capture.Error("Couldn't write capture to clipboard"); }
        }
        LibraryChanged?.Invoke();
        PostProcess(meta, image, publication);
        return (meta, saveFailed || publication.NeedsReview(copied), copied);
    }

    private void NotifyRedactionReview(Guid id, bool copyRequested) =>
        Notify(copyRequested ? "Capture not copied" : "Image needs redaction review",
            "The original was kept in your library. Review the image in the editor before sharing.",
            () => { Workspace.Open(id); ShowMain(); });

    // MARK: Recording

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

    /// <summary>Background: OCR for search and an offline name, then the optional AI name and tags.</summary>
    private void PostProcess(CaptureMeta meta, PixelImage image, StillCapturePublication publication)
    {
        var settings = AppSettings.Shared;
        ILLMClient? client = null;
        if (!publication.IsProtected && settings.AutoNameWithAI && settings.IsAIConfigured)
        {
            try { client = settings.MakeClient(fast: true); }
            catch (LLMException e) { PinpointLog.Ai.Error($"AI naming unavailable: {e.Message}"); }
        }
        var originalName = meta.Name;
        _ = Task.Run(async () =>
        {
            var m = meta.DeepCopy();
            Analysis analysis;
            try { analysis = Analyzer.Analyze(Vision, image, faces: false); }
            catch (Exception e) { PinpointLog.Capture.Error($"OCR failed: {e.Message}"); analysis = Analysis.Empty; }
            m.OcrText = analysis.FullText;
            m.Name = Analyzer.SuggestedName(analysis.Lines, meta.SourceApp);
            if (meta.IsRecording)
            {
                var fallback = Analyzer.SuggestedName([], meta.SourceApp);
                m.Name = m.Name == fallback ? meta.Name : $"Recording: {m.Name}";
            }
            if (client is not null)
            {
                try
                {
                    await publication.NameWithAIAsync(async allowedImage =>
                    {
                        var (n, tags) = await new Assistants(client).NameAndTagsAsync(allowedImage, m.OcrText, m.SourceApp);
                        m.Name = n; m.Tags = tags; m.AiNamed = true;
                    });
                }
                catch (Exception e) when (e is LLMException or System.Net.Http.HttpRequestException or TaskCanceledException)
                {
                    PinpointLog.Ai.Error($"AI naming failed: {e.Message}");
                }
            }
            _ = Application.Current.Dispatcher.BeginInvoke(() =>
            {
                // Re-read what's on disk now: the user may have saved markup, renamed or deleted the capture meanwhile.
                if (Library.Meta(m.Id) is not { } fresh) return;
                if (fresh.Name == originalName) fresh.Name = m.Name;
                if (fresh.Tags.Count == 0) fresh.Tags = m.Tags;
                fresh.OcrText = m.OcrText;
                fresh.AiNamed |= m.AiNamed;
                var toWrite = fresh;
                if (Workspace.Editor is { } ed && ed.Meta.Id == m.Id)
                {
                    if (ed.Meta.Name == originalName) ed.SetName(m.Name);
                    if (ed.Meta.Tags.Count == 0) ed.SetTags(string.Join(", ", m.Tags));
                    ed.Meta.OcrText = m.OcrText;
                    ed.Meta.AiNamed |= m.AiNamed;
                    toWrite = fresh with { Name = ed.Meta.Name, Tags = [.. ed.Meta.Tags] };
                }
                try { Library.WriteMeta(toWrite); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { PinpointLog.Storage.Error($"couldn't save capture info: {e.Message}"); }
                LibraryChanged?.Invoke();
            });
        });
    }

    // MARK: Windows

    public void ShowMain(Workspace.Mode? mode = null)
    {
        if (_main is null)
        {
            _main = new MainWindow(Workspace);
            _main.Closed += (_, _) => _main = null;
        }
        if (mode is { } m) Workspace.CurrentMode = m;
        Workspace.Library.Reload();
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    public void ShowLibrary() => ShowMain(Workspace.Mode.Library);

    public void ShowSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow();
            _settings.Closed += (_, _) => _settings = null;
        }
        _settings.Show();
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    public async void OpenImage()
    {
        if (_importingImages) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|All files|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog(_main) != true) return;
        _importingImages = true;
        try
        {
            bool protect = AppSettings.Shared.AutoRedactOnCapture;
            var terms = AppSettings.Shared.RedactTerms;
            var failed = new List<string>();
            Guid? reviewTarget = null;
            foreach (var path in dlg.FileNames)
            {
                if (ImageFiles.Load(path) is not { } img) { failed.Add($"{Path.GetFileName(path)}: not a readable image"); continue; }
                try
                {
                    var (meta, review, _) = await PublishStill(img, Path.GetFileNameWithoutExtension(path), null, protect, false, terms);
                    Workspace.Open(meta, img);
                    if (review) reviewTarget = meta.Id;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add($"{Path.GetFileName(path)}: {e.Message}"); }
            }
            if (reviewTarget is { } id && Workspace.Editor?.Meta.Id != id) Workspace.Open(id);
            ShowMain();
            if (reviewTarget is { } reviewId) NotifyRedactionReview(reviewId, copyRequested: false);
            if (failed.Count > 0) ShowError($"Couldn't open {(failed.Count == 1 ? "1 file" : $"{failed.Count} files")}", string.Join("\n", failed));
        }
        finally { _importingImages = false; }
    }

    // MARK: Updates

    /// <summary>First check shortly after launch, then every 6 hours; each one only asks GitHub if a day has passed.</summary>
    private void StartUpdateChecks()
    {
        _updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
            _ = CheckForUpdates(userAsked: false);
        };
        _updateTimer.Start();
    }

    private async Task CheckForUpdates(bool userAsked)
    {
        var s = AppSettings.Shared;
        if (_checkingUpdates) return;
        if (!userAsked && (!s.CheckForUpdates || !UpdateCheck.IsDue(s.LastUpdateCheck, DateTimeOffset.UtcNow))) return;
        _checkingUpdates = true;
        try
        {
            var latest = await UpdateCheck.FetchLatestAsync();
            s.LastUpdateCheck = DateTimeOffset.UtcNow;
            var current = UpdateCheck.CurrentVersion;
            bool newer = latest is not null && UpdateCheck.IsNewer(latest.Version, current);
            _availableUpdate = newer ? latest : null;
            if (_updateItem is not null)
            {
                _updateItem.Visible = newer;
                if (newer) _updateItem.Text = $"Update Available: {latest!.Version}…";
            }
            PinpointLog.App.Info($"update check: latest {latest?.Version ?? "unknown"}, running {current}");
            if (newer && userAsked)
            {
                var answer = MessageBox.Show($"Pinpoint {latest!.Version} is available (you have {current}). Open the download page?",
                                             "Update available", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (answer == MessageBoxResult.Yes) OpenReleasePage(latest.Page);
            }
            else if (newer && s.NotifiedUpdateVersion != latest!.Version)
            {
                s.NotifiedUpdateVersion = latest.Version;
                var page = latest.Page;
                Notify("Update available", $"Pinpoint {latest.Version} is available. Click to open the download page.", () => OpenReleasePage(page));
            }
            else if (userAsked)
            {
                string message = latest is null ? "Couldn't read the latest release from GitHub. Try again later."
                    : UpdateCheck.ParseVersion(current) == (0, 0, 0) ? $"This is a development build. The latest release is {latest.Version}."
                    : $"You're up to date. Pinpoint {current} is the latest version.";
                MessageBox.Show(message, "Check for Updates", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (LLMException e)
        {
            PinpointLog.App.Error($"update check failed: {e.Message}");
            if (userAsked) ShowError("Couldn't check for updates", e.Message);
        }
        finally { _checkingUpdates = false; }
    }

    private static void OpenReleasePage(Uri page)
    {
        var url = UpdateCheck.IsAllowedPage(page) ? page : UpdateCheck.ReleasesPage;
        try { Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowError("Couldn't open the download page", e.Message);
        }
    }

    // MARK: Helpers

    public void OpenLibraryFolder() => OpenFolder(Library.Root);

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
    }

    public static void RevealInExplorer(string file) =>
        Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{file}\"", UseShellExecute = false });

    /// <summary>A tray balloon; clicking it runs <paramref name="onClick"/>, or by default opens the latest capture.</summary>
    public void Notify(string title, string text, Action? onClick = null)
    {
        _balloonAction = onClick ?? OpenLastCapture;
        _tray.ShowBalloonTip(4000, title, text, Forms.ToolTipIcon.None);
    }

    private void OpenLastCapture()
    {
        if (_lastCapture is not { } id) return;
        Workspace.Open(id);
        ShowMain();
    }

    public static void ShowError(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Workspace.SaveCurrent();
        _hotKeys.Dispose();
        _recordingTimer?.Stop();
        _updateTimer?.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        _recordingIcon?.Dispose();
    }
}
