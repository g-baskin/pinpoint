using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>Scrolling capture: outlines a region, grabs it several times a second while the user scrolls, and stitches the frames.</summary>
internal sealed class ScrollCaptureSession
{
    private readonly RectD _region;          // virtual-screen physical pixels
    private readonly MonitorInfo _monitor;
    private readonly IntPtr _previousWindow;
    private readonly Action<PixelImage?> _completion;
    private readonly ScrollStitcher _stitcher;
    private Window? _outline, _panel;
    private TextBlock? _message, _height;
    private TextBlock? _icon;
    private Task? _loop;
    private bool _running, _ended;

    public ScrollCaptureSession(RectD region, MonitorInfo monitor, IntPtr previousWindow, Action<PixelImage?> completion)
    {
        _region = region.Integral;
        _monitor = monitor;
        _previousWindow = previousWindow;
        _completion = completion;
        _stitcher = new ScrollStitcher(new ScrollStitcher.Options(ScrollbarMargin: (int)(20 * monitor.Scale)));
    }

    /// <summary>Takes the first frame (so problems surface here), then shows the outline and controls and starts following.</summary>
    public async Task StartAsync()
    {
        var first = await Task.Run(() => ScreenCapture.CaptureRect(_region));
        // Finished or cancelled (Ctrl+Shift+5) while the first frame was on its way.
        if (_ended) return;
        _stitcher.Add(first);
        _running = true;
        ShowWindows();
        Status("Start at the top, then scroll down slowly", warning: false);
        // Hand focus back so the page reacts to the mouse wheel and keyboard as usual.
        if (_previousWindow != IntPtr.Zero) Native.SetForegroundWindow(_previousWindow);
        _loop = Follow();
    }

    private async Task Follow()
    {
        while (_running)
        {
            try
            {
                var frame = await Task.Run(() => ScreenCapture.CaptureRect(_region));
                if (!_running) break;
                var step = await Task.Run(() => _stitcher.Add(frame));
                if (!_running) break;
                Show(step);
            }
            catch (Exception e)
            {
                if (!_running) break;
                PinpointLog.Capture.Error($"scrolling frame failed: {e.Message}");
                Status($"Capture paused: {e.Message}", warning: true);
            }
            await Task.Delay(80);
        }
    }

    /// <summary>Stops following and hands back the stitched image.</summary>
    public async void Finish()
    {
        if (_ended) return;
        _ended = true; _running = false;
        Close();
        PixelImage? image = null;
        try
        {
            if (_loop is not null) await _loop;
            image = await Task.Run(_stitcher.MakeImage);
        }
        catch (Exception e) { PinpointLog.Capture.Error($"stitching failed: {e}"); }
        _completion(image);
    }

    public void Cancel()
    {
        if (_ended) return;
        _ended = true; _running = false;
        Close();
        _completion(null);
    }

    private void Show(ScrollStitcher.Step step)
    {
        switch (step.Kind)
        {
            case ScrollStitcher.StepKind.LostTrack: Status("Lost the place. Scroll back up a little, then go slower", warning: true); break;
            case ScrollStitcher.StepKind.Full: Status("Maximum length reached. Click Done", warning: true); break;
            default: Status("Scroll down slowly through the outlined area", warning: false); break;
        }
    }

    private void Status(string message, bool warning)
    {
        if (_message is null || _height is null || _icon is null) return;
        _message.Text = message;
        _height.Text = $"{_stitcher.Height} px tall · Ctrl+Shift+5 also finishes";
        _icon.Text = warning ? "⚠" : "⇣";
        _icon.Foreground = warning ? Brushes.DarkOrange : Ui.AccentBrush;
    }

    // MARK: Windows

    private static void Place(Window w, RectD px, bool clickThrough)
    {
        var h = new WindowInteropHelper(w).EnsureHandle();
        int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
        if (clickThrough) ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED;
        Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex);
        // Keep Pinpoint's own outline and controls out of the frames.
        Native.SetWindowDisplayAffinity(h, Native.WDA_EXCLUDEFROMCAPTURE);
        Native.SetWindowPos(h, Native.HWND_TOPMOST, (int)px.X, (int)px.Y, (int)px.Width, (int)px.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    private void ShowWindows()
    {
        var dash = new Rectangle { Stroke = Ui.AccentBrush, StrokeThickness = 2, StrokeDashArray = [4, 2.5], Margin = new Thickness(1) };
        _outline = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, Content = dash, IsHitTestVisible = false,
        };
        var outline = _outline;
        outline.SourceInitialized += (_, _) => Place(outline, _region.Inset(-4, -4), clickThrough: true);
        // Moving onto a display with another scale makes WPF resize the window; put it back exactly.
        outline.DpiChanged += (_, _) => outline.Dispatcher.BeginInvoke(() => Place(outline, _region.Inset(-4, -4), clickThrough: true));
        outline.Show();

        _icon = new TextBlock { FontSize = 18, FontFamily = Ui.SymbolFont, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        _message = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 12 };
        _height = new TextBlock { FontSize = 11, Foreground = Ui.Muted };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Children = { _message, _height } };
        var done = Ui.Button("Done", Finish, "Finish and open the stitched capture");
        done.IsDefault = true;
        done.FontWeight = FontWeights.SemiBold;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { _icon, text, Ui.Button("Cancel", Cancel), done } };
        _panel = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowInTaskbar = false, ShowActivated = false,
            SizeToContent = SizeToContent.WidthAndHeight, Background = Brushes.White, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1),
            Content = new Border { Padding = new Thickness(14, 10, 14, 10), Child = row }, Title = "Scrolling capture",
        };
        var panel = _panel;
        void PlacePanel()
        {
            double s = VisualTreeHelper.GetDpi(panel).DpiScaleX;
            Place(panel, PanelRect(panel.ActualWidth * s, panel.ActualHeight * s), clickThrough: false);
        }
        panel.Loaded += (_, _) => PlacePanel();
        panel.DpiChanged += (_, _) => panel.Dispatcher.BeginInvoke(PlacePanel);
        panel.Show();
    }

    /// <summary>Below the region if there's room, else above it, else just inside its bottom edge.</summary>
    private RectD PanelRect(double w, double h)
    {
        var vis = _monitor.Bounds;
        double gap = 12 * _monitor.Scale;
        double x = Math.Min(Math.Max(_region.MidX - w / 2, vis.X + 8), vis.MaxX - w - 8);
        double y = _region.MaxY + gap + h <= vis.MaxY ? _region.MaxY + gap
                 : _region.Y - gap - h >= vis.Y ? _region.Y - gap - h
                 : Math.Min(vis.MaxY, _region.MaxY) - h - gap;
        return new RectD(x, y, w, h);
    }

    private void Close()
    {
        _outline?.Close(); _outline = null;
        _panel?.Close(); _panel = null;
    }
}
