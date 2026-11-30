using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Pinpoint.Core;
using Forms = System.Windows.Forms;

namespace Pinpoint.App;

internal enum CaptureMode { Area, Window, Screen, AllScreens }

/// <summary>The tray app: shortcuts, the capture flow and background naming of new captures.</summary>
internal sealed class AppController : IDisposable
{
    public static AppController? Shared { get; private set; }
    public static event Action? LibraryChanged;

    public LibraryStore Library { get; } = new();
    public WindowsVision Vision { get; } = new();
    private readonly Forms.NotifyIcon _tray = new();
    private readonly HotKeyCenter _hotKeys = new();
    private readonly List<SelectionOverlay> _overlays = [];
    private bool _capturing;
    private Guid? _lastCapture;

    public AppController() { Shared = this; }

    public void Start()
    {
        using (var s = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Pinpoint.ico"))?.Stream)
            _tray.Icon = s is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(s);
        _tray.Text = "Pinpoint";
        _tray.ContextMenuStrip = BuildMenu();
        _tray.DoubleClick += (_, _) => OpenLibraryFolder();
        _tray.BalloonTipClicked += (_, _) => { if (_lastCapture is { } id) RevealInExplorer(Library.BestPath(id)); };
        _tray.Visible = true;

        const ModifierKeys mods = ModifierKeys.Control | ModifierKeys.Shift;
        var failed = new List<string>();
        void Reg(int id, Key key, string label, Action a) { if (!_hotKeys.Register(id, mods, key, a)) failed.Add($"Ctrl+Shift+{label}"); }
        Reg(1, Key.D1, "1", () => Capture(CaptureMode.Area));
        Reg(2, Key.D2, "2", () => Capture(CaptureMode.Window));
        Reg(3, Key.D3, "3", () => Capture(CaptureMode.Screen));
        Reg(5, Key.D4, "4", () => Capture(CaptureMode.AllScreens));
        Reg(4, Key.L, "L", OpenLibraryFolder);
        PinpointLog.App.Info($"launched; {Screens()} display(s); OCR available = {Vision.OcrAvailable}");
        if (failed.Count > 0)
            Notify("Some shortcuts are taken", $"Another app already uses {string.Join(", ", failed)}. Use the Pinpoint icon in the taskbar corner instead.");
        else
            Notify("Pinpoint is running", "Press Ctrl+Shift+1 to capture, or use the Pinpoint icon in the taskbar corner.");
    }

    private static int Screens() => ScreenCapture.Monitors().Count;

    private Forms.ContextMenuStrip BuildMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        void Item(string title, string keys, Action a)
        {
            var i = new Forms.ToolStripMenuItem(title) { ShortcutKeyDisplayString = keys };
            i.Click += (_, _) => a();
            menu.Items.Add(i);
        }
        Item("Capture Area or Window", "Ctrl+Shift+1", () => Capture(CaptureMode.Area));
        Item("Capture Window", "Ctrl+Shift+2", () => Capture(CaptureMode.Window));
        Item("Capture Full Screen", "Ctrl+Shift+3", () => Capture(CaptureMode.Screen));
        Item("Capture All Screens", "Ctrl+Shift+4", () => Capture(CaptureMode.AllScreens));
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item("Open Library Folder", "Ctrl+Shift+L", OpenLibraryFolder);
        Item("Open Log Folder", "", () => OpenFolder(AppPaths.LogsDir));
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item("Quit Pinpoint", "", () => Application.Current.Shutdown());
        return menu;
    }

    // MARK: Capture flow

    public async void Capture(CaptureMode mode)
    {
        if (_capturing) return;
        _capturing = true;
        try
        {
            var mouseMonitor = ScreenCapture.MonitorUnderCursor();
            var frontApp = ScreenCapture.ForegroundAppName();
            if (mode == CaptureMode.Screen) { await Finish(await Task.Run(() => ScreenCapture.CaptureMonitor(mouseMonitor)), frontApp); return; }
            if (mode == CaptureMode.AllScreens) { await Finish(await Task.Run(ScreenCapture.CaptureAll), frontApp); return; }

            var windows = ScreenCapture.VisibleWindows();
            // Freeze every display and show the picker on all of them at once.
            var monitors = ScreenCapture.Monitors();
            var frozen = await Task.Run(() => monitors.Select(m => (m, img: ScreenCapture.CaptureMonitor(m))).ToList());
            foreach (var (m, img) in frozen)
            {
                var overlay = new SelectionOverlay(m, img, windows, preferWindow: mode == CaptureMode.Window, allowScrolling: false, scrolling: false,
                                                   result => OnSelection(result, img, mode, frontApp));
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

    private async void OnSelection(SelectionResult result, PixelImage frozen, CaptureMode mode, string? app)
    {
        foreach (var o in _overlays) o.Dismiss();
        _overlays.Clear();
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
                case SelectionResult.AllScreens:
                    // Let the overlays disappear before grabbing the live screens.
                    await Task.Delay(120);
                    await Finish(await Task.Run(ScreenCapture.CaptureAll), app);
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

    private async Task Finish(PixelImage image, string? app)
    {
        _capturing = false;
        var name = $"{(string.IsNullOrWhiteSpace(app) ? "Screen" : app)} {DateTime.Now:g}";
        CaptureMeta meta;
        try { meta = await Task.Run(() => Library.Create(image, name, app)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowError("Couldn't save the capture", e.Message);
            return;
        }
        _lastCapture = meta.Id;
        LibraryChanged?.Invoke();
        if (AppSettings.Shared.CopyAfterCapture)
        {
            try { Bitmaps.CopyToClipboard(image); }
            catch (System.Runtime.InteropServices.COMException e)
            {
                PinpointLog.Capture.Error($"clipboard busy: {e.Message}");
            }
        }
        Notify("Captured", AppSettings.Shared.CopyAfterCapture ? "Saved to your library and copied. Click to show the file." : "Saved to your library. Click to show the file.");
        PostProcess(meta, image);
    }

    /// <summary>Background: OCR for search and an offline name, then the optional AI name and tags.</summary>
    public void PostProcess(CaptureMeta meta, PixelImage image)
    {
        var settings = AppSettings.Shared;
        ILLMClient? client = null;
        if (settings.AutoNameWithAI && settings.IsAIConfigured)
        {
            try { client = settings.MakeClient(fast: true); }
            catch (LLMException e) { PinpointLog.Ai.Error($"AI naming unavailable: {e.Message}"); }
        }
        _ = Task.Run(async () =>
        {
            if (Library.Meta(meta.Id) is not { } m) return;
            Analysis analysis;
            try { analysis = Analyzer.Analyze(Vision, image, faces: false); }
            catch (Exception e) { PinpointLog.Capture.Error($"OCR failed: {e.Message}"); analysis = Analysis.Empty; }
            m.OcrText = analysis.FullText;
            m.Name = Analyzer.SuggestedName(analysis.Lines, meta.SourceApp);
            if (client is not null)
            {
                try
                {
                    var (n, tags) = await new Assistants(client).NameAndTagsAsync(image, m.OcrText, m.SourceApp);
                    m.Name = n; m.Tags = tags; m.AiNamed = true;
                }
                catch (Exception e) when (e is LLMException or System.Net.Http.HttpRequestException or TaskCanceledException)
                {
                    PinpointLog.Ai.Error($"AI naming failed: {e.Message}");
                }
            }
            try { Library.WriteMeta(m); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { PinpointLog.Storage.Error($"couldn't save capture info: {e.Message}"); }
            _ = Application.Current.Dispatcher.BeginInvoke(() => LibraryChanged?.Invoke());
        });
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

    public void Notify(string title, string text) => _tray.ShowBalloonTip(4000, title, text, Forms.ToolTipIcon.None);

    public static void ShowError(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public void Dispose()
    {
        _hotKeys.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
    }
}
