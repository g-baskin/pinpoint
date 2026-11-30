using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>
/// A red frame around what is being recorded, plus a Stop control with the elapsed time just outside it.
/// Both are excluded from capture, so recordings and screenshots leave them out. Window recordings follow the window.
/// </summary>
internal sealed class RecordingOutline
{
    private const double BorderDip = 3;
    private static readonly Brush Red = Ui.Frozen(new SolidColorBrush(Color.FromRgb(0xE8, 0x1E, 0x25)));
    private readonly Window _frame;
    private readonly Window _controls;
    private readonly TextBlock _time;
    private readonly DateTime _startedAt;
    private readonly DispatcherTimer _clock;
    private readonly DispatcherTimer? _follow;
    private readonly RecordTarget _target;
    private RectD _rect;          // the recorded rect, physical pixels
    private bool _closed;

    public RecordingOutline(RecordTarget target, DateTime startedAtUtc, Action onStop)
    {
        _target = target;
        _startedAt = startedAtUtc;
        _rect = target.ScreenRect;
        _frame = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, IsHitTestVisible = false,
            Content = new Border { BorderBrush = Red, BorderThickness = new Thickness(BorderDip) }, Title = "Recording outline",
        };
        _frame.SourceInitialized += (_, _) => Native.MakeOverlay(new WindowInteropHelper(_frame).Handle, clickThrough: true);
        _frame.DpiChanged += (_, _) => _frame.Dispatcher.BeginInvoke(Place);

        _time = new TextBlock
        {
            Text = "0:00", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Segoe UI"), Margin = new Thickness(8, 0, 10, 0), MinWidth = 34,
        };
        AutomationProperties.SetName(_time, "Elapsed recording time");
        var stop = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { new Rectangle { Width = 9, Height = 9, Fill = Red, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = "Stop" } },
            },
            Padding = new Thickness(10, 3, 10, 3), ToolTip = "Stop recording", Focusable = false,
        };
        AutomationProperties.SetName(stop, "Stop Recording");
        stop.Click += (_, _) => onStop();
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new Ellipse { Width = 12, Height = 12, Fill = Red, VerticalAlignment = VerticalAlignment.Center }, _time, stop },
        };
        _controls = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            Title = "Recording",
            Content = new Border
            {
                Background = Ui.Frozen(new SolidColorBrush(Color.FromArgb(0xE6, 0x20, 0x20, 0x24))), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 6, 6), Child = row,
            },
        };
        _controls.SourceInitialized += (_, _) => Native.MakeOverlay(new WindowInteropHelper(_controls).Handle, clickThrough: false);
        _controls.Loaded += (_, _) => Place();
        _controls.DpiChanged += (_, _) => _controls.Dispatcher.BeginInvoke(Place);
        _frame.Show();
        _controls.Show();
        Place();

        _clock = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Normal, (_, _) => Tick(), _frame.Dispatcher);
        _clock.Start();
        if (target is RecordTarget.Window w)
        {
            _follow = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Normal, (_, _) => Follow(w.Info.Handle), _frame.Dispatcher);
            _follow.Start();
        }
    }

    private void Tick() => _time.Text = RecordingHandoff.Timestamp((DateTime.UtcNow - _startedAt).TotalSeconds);

    /// <summary>Recorded windows can move, resize or be minimised; keep the frame on them.</summary>
    private void Follow(IntPtr hwnd)
    {
        if (_closed) return;
        bool visible = Native.IsWindowVisible(hwnd) && !Native.IsIconic(hwnd);
        if (!visible || Native.WindowFrame(hwnd) is not { } r)
        {
            _frame.Visibility = Visibility.Hidden;
            return;
        }
        if (_frame.Visibility != Visibility.Visible) _frame.Visibility = Visibility.Visible;
        if (r != _rect) { _rect = r; Place(); }
    }

    /// <summary>Draws just outside the rect so it doesn't cover the content; at a display edge it stays on screen.</summary>
    private void Place()
    {
        if (_closed) return;
        var frameHandle = new WindowInteropHelper(_frame).Handle;
        double scale = VisualTreeHelper.GetDpi(_frame).DpiScaleX;
        double b = Math.Ceiling(BorderDip * scale);
        var outer = _rect.Inset(-b, -b);
        // A full-screen recording's frame would land off screen; keep it on the display.
        if (_target is not RecordTarget.Window) outer = outer.Intersect(_target.Monitor.Bounds);
        if (frameHandle != IntPtr.Zero && !outer.IsEmpty)
            Native.SetWindowPos(frameHandle, Native.HWND_TOPMOST, (int)outer.X, (int)outer.Y, (int)outer.Width, (int)outer.Height,
                                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        var controlsHandle = new WindowInteropHelper(_controls).Handle;
        if (controlsHandle == IntPtr.Zero || _controls.ActualWidth <= 0) return;
        double cs = VisualTreeHelper.GetDpi(_controls).DpiScaleX;
        var size = new SizeD(Math.Ceiling(_controls.ActualWidth * cs), Math.Ceiling(_controls.ActualHeight * cs));
        var at = RecordingGeometry.ControlOrigin(outer.IsEmpty ? _rect : outer, size, Native.WorkArea(_rect), gap: Math.Round(10 * cs));
        Native.SetWindowPos(controlsHandle, Native.HWND_TOPMOST, (int)at.X, (int)at.Y, (int)size.Width, (int)size.Height,
                            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _clock.Stop();
        _follow?.Stop();
        _frame.Close();
        _controls.Close();
    }
}
