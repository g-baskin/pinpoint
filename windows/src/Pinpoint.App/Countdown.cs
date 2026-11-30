using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pinpoint.App;

/// <summary>A small countdown shown before a delayed screenshot or recording. Esc, a click on it, or Cancel stops it.</summary>
internal static class Countdown
{
    private static Window? _window;
    private static DispatcherTimer? _timer;
    private static TextBlock? _number;
    private static int _remaining;
    private static TaskCompletionSource<bool>? _done;

    public static bool IsRunning => _done is not null;

    /// <summary>True when the countdown reached zero, false when it was cancelled.</summary>
    public static async Task<bool> Run(int seconds, MonitorInfo monitor)
    {
        if (seconds <= 0) return true;
        Cancel();
        var done = new TaskCompletionSource<bool>();
        _done = done;
        _remaining = seconds;
        _number = new TextBlock
        {
            FontSize = 84, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
            FontFamily = new FontFamily("Segoe UI"),
        };
        AutomationProperties.SetLiveSetting(_number, AutomationLiveSetting.Assertive);
        var hint = new TextBlock
        {
            Text = "Esc or click to cancel", FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
        };
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Width = 180, Height = 180, Title = "Capture countdown",
            WindowStartupLocation = WindowStartupLocation.Manual, Cursor = Cursors.Hand,
            Content = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xB8, 0, 0, 0)), CornerRadius = new CornerRadius(28),
                Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _number, hint } },
            },
        };
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            // The countdown must never end up in the screenshot it counts down to.
            Native.SetWindowDisplayAffinity(h, Native.WDA_EXCLUDEFROMCAPTURE);
            double s = monitor.Scale;
            int size = (int)Math.Round(180 * s);
            Native.SetWindowPos(h, Native.HWND_TOPMOST, (int)(monitor.Bounds.MidX - size / 2.0), (int)(monitor.Bounds.MidY - size / 2.0), size, size,
                                Native.SWP_SHOWWINDOW);
        };
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Cancel(); } };
        w.MouseLeftButtonDown += (_, _) => Cancel();
        _window = w;
        Show();
        w.Show();
        w.Activate();
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Tick(), w.Dispatcher);
        _timer.Start();
        bool completed = await done.Task;
        // Give the window a moment to leave the screen before anything is captured.
        if (completed) await Task.Delay(150);
        return completed;
    }

    public static void Cancel() => End(false);

    private static void Show()
    {
        if (_number is null) return;
        _number.Text = _remaining.ToString(CultureInfo.CurrentCulture);
        AutomationProperties.SetName(_number, $"Capture countdown, {_remaining} seconds. Press Escape or click to cancel.");
        UIElementAutomationPeer.FromElement(_number)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static void Tick()
    {
        _remaining--;
        if (_remaining <= 0) End(true); else Show();
    }

    private static void End(bool completed)
    {
        _timer?.Stop();
        _timer = null;
        _window?.Close();
        _window = null;
        _number = null;
        var done = _done;
        _done = null;
        done?.TrySetResult(completed);
    }
}
