using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.Core;

namespace Pinpoint.App;

internal abstract record SelectionResult
{
    /// <summary>Pixels in the frozen display image.</summary>
    public sealed record Region(RectD Rect) : SelectionResult;
    public sealed record Window(WindowInfo Info, RectD Rect) : SelectionResult;
    public sealed record AllScreens : SelectionResult;
    public sealed record Scrolling(RectD Rect) : SelectionResult;
    public sealed record Cancelled : SelectionResult;
}

/// <summary>
/// Full-screen overlay over a frozen screenshot of one display. Drag = region; click = window or panel; edge, F or Enter = whole display;
/// A = all displays; S = scrolling capture of the next pick (when available); Esc or right-click = cancel.
/// </summary>
internal sealed class SelectionOverlay : System.Windows.Window
{
    private Action<SelectionResult>? _completion;
    public MonitorInfo Monitor { get; }
    private readonly SelectionView _view;
    private bool _closed;

    public SelectionOverlay(MonitorInfo monitor, PixelImage frozen, IReadOnlyList<WindowInfo> windows, bool preferWindow,
                            bool allowScrolling, bool scrolling, Action<SelectionResult> completion)
    {
        Monitor = monitor;
        _completion = completion;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Background = Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = monitor.Bounds.X / monitor.Scale;
        Top = monitor.Bounds.Y / monitor.Scale;
        Width = monitor.Bounds.Width / monitor.Scale;
        Height = monitor.Bounds.Height / monitor.Scale;
        _view = new SelectionView(monitor, frozen, windows, preferWindow, allowScrolling, scrolling) { Finish = Finish };
        Content = _view;
        SourceInitialized += (_, _) => PlaceExactly();
        // Moving onto a display with another scale makes WPF resize the window; put it back over the whole display.
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(PlaceExactly);
        PreviewKeyDown += (_, e) => _view.OnKey(e);
        MouseEnter += (_, _) => { if (!IsActive) Activate(); };
        Closed += (_, _) =>
        {
            _closed = true;
            // Closed some other way (Alt+F4): count it as Cancel so the other displays' pickers close too.
            var c = _completion;
            _completion = null;
            c?.Invoke(new SelectionResult.Cancelled());
        };
    }

    private void PlaceExactly()
    {
        var b = Monitor.Bounds;
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, Native.HWND_TOPMOST, (int)b.X, (int)b.Y, (int)b.Width, (int)b.Height,
                            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    /// <summary>One overlay per display; the one under the mouse gets keyboard focus (Esc, Enter).</summary>
    public void Present(bool makeKey)
    {
        Show();
        PlaceExactly();
        if (makeKey)
        {
            Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
            _view.Focus();
        }
    }

    /// <summary>Closes without reporting (used when a selection finished on another display).</summary>
    public void Dismiss()
    {
        _completion = null;
        if (!_closed) Close();
    }

    private void Finish(SelectionResult r)
    {
        var c = _completion;
        _completion = null;
        if (!_closed) Close();
        c?.Invoke(r);
    }
}

internal sealed class SelectionView : FrameworkElement
{
    private readonly MonitorInfo _monitor;
    private readonly PixelImage _frozen;
    private readonly BitmapSource _image;
    private readonly IReadOnlyList<WindowInfo> _windows;
    private readonly bool _preferWindow, _allowScrolling;
    public Action<SelectionResult>? Finish { get; set; }

    /// <summary>Part = a panel, toolbar or dialog inside a window found by smart selection (level i of n; 0 is the whole window).</summary>
    private abstract record Hover
    {
        public sealed record Win(WindowInfo Info, RectD Rect) : Hover;
        public sealed record Part(WindowInfo Info, RectD Rect, int Level, int Levels) : Hover;
        public sealed record Screen : Hover;
    }

    private enum ToolButton { FullScreen, AllScreens, Scrolling, Cancel }

    private PointD? _dragStart;       // pixels
    private RectD? _dragRect;         // pixels
    private Hover? _hover;
    private ToolButton? _hoverButton;
    private bool _pressedButton;
    private PointD _mouse = new(-100, -100);   // pixels
    private const double EdgeMarginDip = 10;   // this close to a display edge targets the whole display
    private readonly Dictionary<IntPtr, UIRegionDetector.Node> _regionCache = [];
    private int _levelOffset;                  // 0 = smallest part under the mouse; scrolling up steps out
    private RectD? _lastLeaf;
    private bool _scrollMode;

    private static readonly Typeface LabelFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private static readonly Typeface ButtonFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Accent = Freeze(new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4)));
    private static readonly Brush Dim = Freeze(new SolidColorBrush(Color.FromArgb(97, 0, 0, 0)));
    private static readonly Brush LabelBg = Freeze(new SolidColorBrush(Color.FromArgb(191, 0, 0, 0)));
    private static readonly Brush ButtonBg = Freeze(new SolidColorBrush(Color.FromArgb(199, 0, 0, 0)));
    private static readonly Pen ButtonEdge = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(64, 255, 255, 255))), 1));
    private static readonly Pen CrossPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255))), 0.5));

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public SelectionView(MonitorInfo monitor, PixelImage frozen, IReadOnlyList<WindowInfo> windows, bool preferWindow, bool allowScrolling, bool scrolling)
    {
        _monitor = monitor; _frozen = frozen; _windows = windows; _preferWindow = preferWindow;
        _allowScrolling = allowScrolling; _scrollMode = scrolling && allowScrolling;
        _image = Bitmaps.ToBitmapSource(frozen);
        Focusable = true;
        Cursor = Cursors.Cross;
    }

    // DIPs per frozen-image pixel.
    private double K => ActualWidth > 0 ? ActualWidth / _frozen.Width : 1 / _monitor.Scale;
    private RectD FullPixels => new(0, 0, _frozen.Width, _frozen.Height);
    private Rect ToDip(RectD r) => new(r.X * K, r.Y * K, Math.Max(0, r.Width * K), Math.Max(0, r.Height * K));
    private PointD ToPixels(Point p) => new(Math.Clamp(p.X / K, 0, _frozen.Width), Math.Clamp(p.Y / K, 0, _frozen.Height));

    private static bool IsUsable(RectD r) => !r.IsNull && !r.IsEmpty && double.IsFinite(r.X) && double.IsFinite(r.Y) && double.IsFinite(r.Width) && double.IsFinite(r.Height);

    // MARK: Geometry (pixels)

    private RectD WindowRect(WindowInfo w) => w.Frame.Offset(-_monitor.Bounds.X, -_monitor.Bounds.Y);

    private (WindowInfo, RectD)? WindowAt(PointD p)
    {
        foreach (var w in _windows)
        {
            var r = WindowRect(w);
            if (!r.Contains(p)) continue;
            var visible = r.Intersect(FullPixels);
            return IsUsable(visible) ? (w, visible) : null;
        }
        return null;
    }

    private bool NearEdge(PointD p)
    {
        double m = EdgeMarginDip / K;
        return p.X <= m || p.X >= _frozen.Width - m || p.Y <= m || p.Y >= _frozen.Height - m;
    }

    /// <summary>Smart selection: nested UI regions under <paramref name="p"/>, from the whole window (index 0) down to the smallest part.</summary>
    private List<RectD> RegionPath(WindowInfo w, RectD visible, PointD p)
    {
        if (_preferWindow) return [visible];
        if (!_regionCache.TryGetValue(w.Handle, out var node))
            _regionCache[w.Handle] = node = UIRegionDetector.Detect(_frozen, visible);
        double minSide = 12 / K;
        var path = node.PathTo(p).Select(r => r.Intersect(visible)).Where(r => IsUsable(r) && r.Width >= minSide && r.Height >= minSide).ToList();
        if (path.Count == 0) return [visible];
        return [visible, .. path[0] == visible ? path.Skip(1) : path];
    }

    private Hover? HoverAt(PointD p)
    {
        if (ButtonAt(new Point(p.X * K, p.Y * K)) is not null) return null;
        if (NearEdge(p)) return new Hover.Screen();
        if (WindowAt(p) is { } w)
        {
            var path = RegionPath(w.Item1, w.Item2, p);
            if (path[^1] != _lastLeaf) { _lastLeaf = path[^1]; _levelOffset = 0; }
            _levelOffset = Math.Max(0, Math.Min(_levelOffset, path.Count - 1));
            int idx = path.Count - 1 - _levelOffset;
            return idx == 0 ? new Hover.Win(w.Item1, w.Item2) : new Hover.Part(w.Item1, path[idx], idx, path.Count - 1);
        }
        return new Hover.Screen();   // bare desktop
    }

    private RectD RectOf(Hover h) => h switch
    {
        Hover.Win w => w.Rect,
        Hover.Part p => p.Rect,
        _ => FullPixels,
    };

    /// <summary>Wheel up or Up arrow = bigger (towards the whole window); wheel down or Down arrow = smaller.</summary>
    private void StepLevel(int delta)
    {
        _levelOffset = Math.Max(0, _levelOffset + delta);
        _hover = HoverAt(_mouse);
        InvalidateVisual();
    }

    // MARK: Toolbar (DIPs)

    private string Title(ToolButton b) => b switch
    {
        ToolButton.Scrolling => "Scrolling  (S)",
        ToolButton.FullScreen => "Full Screen  (F)",
        ToolButton.AllScreens => "All Screens  (A)",
        _ => "Cancel  (Esc / right-click)",
    };

    private IEnumerable<ToolButton> Buttons => Enum.GetValues<ToolButton>().Where(b => b != ToolButton.Scrolling || _allowScrolling);

    private FormattedText Text(string s, Typeface face, double size) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private List<(ToolButton, Rect)> ToolbarRects()
    {
        const double h = 34, gap = 8;
        var items = Buttons.Select(b => (b, w: Text(Title(b), ButtonFace, 13).Width + 28)).ToList();
        double total = items.Sum(i => i.w) + gap * (items.Count - 1);
        double x = ActualWidth / 2 - total / 2, y = ActualHeight - h - 46;
        var o = new List<(ToolButton, Rect)>();
        foreach (var (b, w) in items) { o.Add((b, new Rect(x, y, w, h))); x += w + gap; }
        return o;
    }

    private ToolButton? ButtonAt(Point p)
    {
        foreach (var (b, r) in ToolbarRects())
        {
            var hit = r;
            hit.Inflate(2, 2);
            if (hit.Contains(p)) return b;
        }
        return null;
    }

    // MARK: Drawing

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawImage(_image, bounds);
        RectD? candidate = _dragRect ?? (_hover is null ? null : RectOf(_hover));
        RectD? sel = candidate is { } c && IsUsable(c) ? c : null;
        Geometry dim = new RectangleGeometry(bounds);
        if (sel is { } s0) dim = new CombinedGeometry(GeometryCombineMode.Exclude, dim, new RectangleGeometry(ToDip(s0)));
        dc.DrawGeometry(Dim, null, dim);

        var screenInfo = $"{_monitor.Name} · {_frozen.Width} × {_frozen.Height}";
        if (sel is { } s)
        {
            bool whole = s == FullPixels;
            var d = ToDip(s);
            var border = whole ? new Rect(d.X + 2, d.Y + 2, Math.Max(0, d.Width - 4), Math.Max(0, d.Height - 4)) : new Rect(d.X - 1, d.Y - 1, d.Width + 2, d.Height + 2);
            dc.DrawRectangle(null, new Pen(Accent, whole ? 4 : 2), border);
            var label = $"{(int)s.Width} × {(int)s.Height}";
            if (_dragRect is null && _hover is { } h)
            {
                label = h switch
                {
                    Hover.Win w => $"{w.Info.Owner}{(w.Info.Title.Length == 0 ? "" : " — " + w.Info.Title)}   {label}{(_preferWindow ? "" : "   Scroll down for panels")}",
                    Hover.Part p => $"Part of {p.Info.Owner} · {label} · level {p.Level} of {p.Levels}   Scroll up = bigger, down = smaller",
                    _ => $"Whole screen · {screenInfo}   Click to capture",
                };
            }
            var at = whole ? new Point(ActualWidth / 2 - 160, ActualHeight / 2 - 14) : new Point(d.X, d.Y > 30 ? d.Y - 28 : d.Bottom + 6);
            DrawLabel(dc, label, at);
        }
        if (_dragStart is null)
        {
            DrawLabel(dc, _scrollMode
                ? "Scrolling capture: click the part that scrolls (such as a sidebar) or drag an area, then scroll down slowly from the top · S to turn off"
                : $"Drag an area · Click a panel or window (scroll for bigger/smaller) · Edge = whole screen · Right-click to cancel     {screenInfo}",
                new Point(ActualWidth / 2 - 420, 14));
            DrawToolbar(dc);
            if (_hoverButton is null && IsKeyboardFocusWithin && _mouse.X >= 0)
            {
                double mx = _mouse.X * K, my = _mouse.Y * K;
                dc.DrawLine(CrossPen, new Point(mx, 0), new Point(mx, ActualHeight));
                dc.DrawLine(CrossPen, new Point(0, my), new Point(ActualWidth, my));
            }
        }
    }

    private void DrawToolbar(DrawingContext dc)
    {
        foreach (var (b, r) in ToolbarRects())
        {
            bool hot = _hoverButton == b || (b == ToolButton.Scrolling && _scrollMode);
            dc.DrawRoundedRectangle(hot ? Accent : ButtonBg, ButtonEdge, r, 9, 9);
            var t = Text(Title(b), ButtonFace, 13);
            dc.DrawText(t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2));
        }
    }

    private static string SafeLabel(string s)
    {
        var cleaned = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return cleaned.Length > 140 ? cleaned[..140] + "…" : cleaned;
    }

    private void DrawLabel(DrawingContext dc, string raw, Point p)
    {
        var s = SafeLabel(raw);
        if (s.Length == 0 || !double.IsFinite(p.X) || !double.IsFinite(p.Y)) return;
        var t = Text(s, LabelFace, 12);
        double w = t.Width + 14, h = t.Height + 8;
        var bg = new Rect(Math.Min(Math.Max(4, p.X), Math.Max(4, ActualWidth - w - 4)), Math.Min(Math.Max(4, p.Y), Math.Max(4, ActualHeight - h - 4)), w, h);
        dc.DrawRoundedRectangle(LabelBg, null, bg, 6, 6);
        dc.DrawText(t, new Point(bg.X + 7, bg.Y + 4));
    }

    // MARK: Input

    private void Perform(ToolButton b)
    {
        switch (b)
        {
            case ToolButton.FullScreen: Pick(FullPixels); break;
            case ToolButton.AllScreens: Finish?.Invoke(new SelectionResult.AllScreens()); break;
            case ToolButton.Scrolling: ToggleScrollMode(); break;
            default: Finish?.Invoke(new SelectionResult.Cancelled()); break;
        }
    }

    private void ToggleScrollMode()
    {
        if (!_allowScrolling) return;
        _scrollMode = !_scrollMode;
        InvalidateVisual();
    }

    /// <summary>Reports a picked area as a still capture, or as the area to follow in scrolling mode.</summary>
    private void Pick(RectD r, WindowInfo? w = null)
    {
        var px = r.Integral.Intersect(FullPixels);
        if (!IsUsable(px)) { Finish?.Invoke(new SelectionResult.Cancelled()); return; }
        if (_scrollMode) Finish?.Invoke(new SelectionResult.Scrolling(px));
        else if (w is not null) Finish?.Invoke(new SelectionResult.Window(w, px));
        else Finish?.Invoke(new SelectionResult.Region(px));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var dip = e.GetPosition(this);
        _mouse = ToPixels(dip);
        if (_dragStart is { } s && e.LeftButton == MouseButtonState.Pressed)
        {
            var r = RectD.FromPoints(s, _mouse);
            _dragRect = (r.Width * K > 3 || r.Height * K > 3) && IsUsable(r) ? r : null;
        }
        else
        {
            _hoverButton = ButtonAt(dip);
            _hover = HoverAt(_mouse);
            Cursor = _hoverButton is null ? Cursors.Cross : Cursors.Hand;
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_dragStart is not null) return;
        _hover = null; _hoverButton = null; _mouse = new PointD(-100, -100);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var dip = e.GetPosition(this);
        if (ButtonAt(dip) is { } b) { _pressedButton = true; Perform(b); return; }
        _pressedButton = false;
        _dragStart = ToPixels(dip);
        _dragRect = null;
        CaptureMouse();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) => Finish?.Invoke(new SelectionResult.Cancelled());

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton is MouseButton.Middle or MouseButton.XButton1 or MouseButton.XButton2) Finish?.Invoke(new SelectionResult.Cancelled());
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        if (_pressedButton) { _pressedButton = false; return; }
        if (_dragStart is null) return;
        _dragStart = null;
        if (_dragRect is { } r && IsUsable(r) && r.Width >= 4 && r.Height >= 4) { Pick(r); return; }
        switch (HoverAt(ToPixels(e.GetPosition(this))))
        {
            case Hover.Win w: Pick(w.Rect, w.Info); break;
            case Hover.Part p: Pick(p.Rect); break;
            default: Pick(FullPixels); break;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        int steps = e.Delta / 120;
        if (steps == 0) steps = Math.Sign(e.Delta);
        StepLevel(steps);
    }

    public void OnKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Finish?.Invoke(new SelectionResult.Cancelled()); break;
            case Key.Enter or Key.F: Pick(FullPixels); break;
            case Key.A: Finish?.Invoke(new SelectionResult.AllScreens()); break;
            case Key.S: ToggleScrollMode(); break;
            case Key.Up: StepLevel(1); break;
            case Key.Down: StepLevel(-1); break;
            default: return;
        }
        e.Handled = true;
    }
}
