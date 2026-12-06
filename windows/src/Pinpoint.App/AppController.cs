using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Pinpoint.Core;
using Forms = System.Windows.Forms;

namespace Pinpoint.App;

internal enum CaptureMode { Area, Window, Screen, AllScreens, Scrolling, RecordArea, RecordScreen }

/// <summary>The tray app: shortcuts, the capture flow and background naming of new captures.</summary>
internal sealed partial class AppController : IDisposable
{
    public static AppController? Shared { get; private set; }
    public static event Action? LibraryChanged;
    public static void RaiseLibraryChanged() => LibraryChanged?.Invoke();

    public LibraryStore Library { get; } = new();
    public WindowsVision Vision { get; } = new();
    private readonly Forms.NotifyIcon _tray = new();
    private readonly HotKeyCenter _hotKeys = new();
    private Guid? _lastCapture;
    private RecordingController? _recorder;
    private Forms.ToolStripMenuItem? _stopItem, _micItem;
    private Forms.ToolStripSeparator? _stopSeparator;
    private readonly List<(int Seconds, Forms.ToolStripMenuItem Item)> _delayItems = [];
    private System.Drawing.Icon? _appIcon, _recordingIcon;
    private Action? _balloonAction;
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
