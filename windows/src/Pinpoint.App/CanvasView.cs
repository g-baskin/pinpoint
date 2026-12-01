using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>
/// The drawing surface. Its coordinate space is image pixels; the enclosing ScrollViewer zooms it with a LayoutTransform.
/// Handles all mouse and keyboard editing.
/// </summary>
internal sealed class CanvasView : FrameworkElement
{
    private readonly EditorModel _model;
    private readonly VisualCollection _children;
    private ContainerVisual _items = new();
    private readonly DrawingVisual _overlay = new();

    private abstract record DragState
    {
        public sealed record Create(Annotation A) : DragState;
        public sealed record Move(Guid Id, PointD From, Annotation Original) : DragState;
        public sealed record Handle(Guid Id, bool IsStart, Annotation Original) : DragState;
        public sealed record CropDrag(PointD Start) : DragState;
    }

    private DragState? _drag;
    private Annotation? _preview;
    private RectD? _cropPreview;
    // A click-away popup opened on mouse-down would close again on mouse-up, so note prompts wait for the button to come up.
    private (Guid Id, bool Listen)? _pendingNote;

    /// <summary>Current zoom (screen DIPs per image pixel), for handle and hit sizes.</summary>
    public double Zoom { get; set; } = 1;

    public event Action<Guid, bool>? NoteRequested;
    public event Func<string, string, string?>? TextRequested;

    public CanvasView(EditorModel model)
    {
        _model = model;
        _children = new VisualCollection(this) { _items, _overlay };
        Width = model.ImageSize.Width;
        Height = model.ImageSize.Height;
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        model.Changed += Rebuild;
        Unloaded += (_, _) => model.Changed -= Rebuild;
        Rebuild();
    }

    protected override int VisualChildrenCount => _children.Count;
    protected override Visual GetVisualChild(int index) => _children[index];

    private Cursor ToolCursor => _model.Tool == Tool.Select ? Cursors.Arrow : _model.Tool == Tool.Text ? Cursors.IBeam : Cursors.Cross;

    public void Rebuild()
    {
        var items = _model.Annotations.ToList();
        if (_preview is { } p)
        {
            int i = _drag is DragState.Create ? -1 : items.FindIndex(a => a.Id == p.Id);
            if (i >= 0) items[i] = p; else items.Add(p);
        }
        var fresh = AnnotationRenderer.Build(items, _model.ImageSize, _model.Pixelated);
        // VisualCollection's indexer throws if the slot is occupied, so swap the child out explicitly.
        _children.RemoveAt(0);
        _children.Insert(0, fresh);
        _items = fresh;
        DrawOverlay(items);
        Cursor = ToolCursor;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc) =>
        dc.DrawImage(_model.BaseBitmap, new Rect(0, 0, _model.ImageSize.Width, _model.ImageSize.Height));

    private static readonly Brush Accent = Frozen(new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4)));
    private static readonly Brush CropDim = Frozen(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)));

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private void DrawOverlay(List<Annotation> items)
    {
        double s = Math.Max(0.01, Zoom);
        using var dc = _overlay.RenderOpen();
        var full = new Rect(0, 0, _model.ImageSize.Width, _model.ImageSize.Height);
        // Crop: dim everything outside it.
        if ((_cropPreview ?? _model.Crop) is { } c)
        {
            var keep = new Rect(c.X, c.Y, c.Width, c.Height);
            dc.DrawGeometry(CropDim, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(keep)));
            dc.DrawRectangle(null, new Pen(Brushes.White, 1.5 / s) { DashStyle = new DashStyle([4, 2.7], 0) }, keep);
        }
        if (_model.SelectedId is { } id && items.FirstOrDefault(a => a.Id == id) is { } sel)
        {
            var b = sel.Bounds.Inset(-3 / s, -3 / s);
            if (!b.IsNull) dc.DrawRectangle(null, new Pen(Accent, 1.5 / s) { DashStyle = new DashStyle([3.3, 2], 0) }, new Rect(b.X, b.Y, b.Width, b.Height));
            if (HasHandles(sel))
                foreach (var p in new[] { sel.Start, sel.End })
                    dc.DrawEllipse(Brushes.White, new Pen(Accent, 1.5 / s), new Point(p.X, p.Y), 5 / s, 5 / s);
        }
    }

    private static bool HasHandles(Annotation a) => a.Kind is not (AnnotationKind.Text or AnnotationKind.Step);

    // MARK: Mouse

    private PointD Pos(MouseEventArgs e) { var p = e.GetPosition(this); return new PointD(p.X, p.Y); }

    private PointD Clamp(PointD p) => new(Math.Clamp(p.X, 0, _model.ImageSize.Width), Math.Clamp(p.Y, 0, _model.ImageSize.Height));

    private Annotation? Hit(PointD p)
    {
        for (int i = _model.Annotations.Count - 1; i >= 0; i--)
            if (_model.Annotations[i].HitTest(p, 6 / Zoom)) return _model.Annotations[i];
        return null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var p = Pos(e);
        var cp = Clamp(p);

        // Handles of the selected item win.
        if (_model.Selected is { } sel && HasHandles(sel))
        {
            double r = 8 / Zoom;
            if (GeometryMath.Hypot(p.X - sel.Start.X, p.Y - sel.Start.Y) <= r) { Begin(new DragState.Handle(sel.Id, true, sel), sel); return; }
            if (GeometryMath.Hypot(p.X - sel.End.X, p.Y - sel.End.Y) <= r) { Begin(new DragState.Handle(sel.Id, false, sel), sel); return; }
        }

        switch (_model.Tool)
        {
            case Tool.Crop:
                Begin(new DragState.CropDrag(cp), null);
                break;
            case Tool.Select:
                if (Hit(p) is { } a)
                {
                    _model.SelectedId = a.Id;
                    if (e.ClickCount == 2)
                    {
                        if (a.Kind is AnnotationKind.Text or AnnotationKind.Step or AnnotationKind.Callout) EditText(a);
                        else _pendingNote = (a.Id, false);
                        return;
                    }
                    Begin(new DragState.Move(a.Id, p, a), a);
                }
                else _model.SelectedId = null;
                break;
            case Tool.Text:
                if (Hit(p) is { Kind: AnnotationKind.Text } t) { _model.SelectedId = t.Id; EditText(t); return; }
                var na = _model.NewAnnotation(AnnotationKind.Text, cp);
                if (TextRequested?.Invoke("Add text", "") is { Length: > 0 } s) { na.Text = s; _model.Add(na); }
                break;
            case Tool.Step:
                _model.Add(_model.NewAnnotation(AnnotationKind.Step, cp));
                break;
            case Tool.Note:
                if (Hit(p) is { Kind: AnnotationKind.Note } n) { _model.SelectedId = n.Id; _pendingNote = (n.Id, false); return; }
                var pin = _model.NewAnnotation(AnnotationKind.Note, cp);
                _model.Add(pin);
                _pendingNote = (pin.Id, AppSettings.Shared.ListenOnPrompt);
                break;
            default:
                // Clicking the selected item with a drawing tool moves it instead of drawing on top.
                if (Hit(p) is { } hit && e.ClickCount == 1 && _model.SelectedId == hit.Id) { Begin(new DragState.Move(hit.Id, p, hit), hit); return; }
                if (_model.Tool.Kind() is { } kind)
                {
                    _model.SelectedId = null;
                    var created = _model.NewAnnotation(kind, cp);
                    Begin(new DragState.Create(created), created);
                }
                break;
        }
        e.Handled = true;
    }

    private void Begin(DragState d, Annotation? preview)
    {
        _drag = d;
        _preview = preview;
        CaptureMouse();
        Rebuild();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag is null || e.LeftButton != MouseButtonState.Pressed) return;
        var p = Pos(e);
        var cp = Clamp(p);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (_drag)
        {
            case DragState.Create c:
                var end = shift ? Constrained(c.A.Start, cp, c.A.Kind.IsBox()) : cp;
                _preview = c.A with { End = end };
                break;
            case DragState.Move m:
                _preview = m.Original.OffsetBy(p.X - m.From.X, p.Y - m.From.Y);
                break;
            case DragState.Handle h when _preview is { } a:
                _preview = h.IsStart ? a with { Start = cp } : a with { End = cp };
                break;
            case DragState.CropDrag cd:
                _cropPreview = RectD.FromPoints(cd.Start, cp);
                break;
        }
        Rebuild();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var drag = _drag;
        var preview = _preview;
        var crop = _cropPreview;
        _drag = null; _preview = null; _cropPreview = null;
        ReleaseMouseCapture();
        if (_pendingNote is { } note)
        {
            _pendingNote = null;
            Dispatcher.BeginInvoke(() => NoteRequested?.Invoke(note.Id, note.Listen));
        }
        double minSize = 4 / Zoom;
        switch (drag)
        {
            case DragState.Create when preview is { } a:
                if (a.Kind is AnnotationKind.Arrow or AnnotationKind.Line)
                {
                    if (GeometryMath.Hypot(a.End.X - a.Start.X, a.End.Y - a.Start.Y) >= minSize) { _model.Add(a); AskForContext(a); }
                }
                else if (a.Kind == AnnotationKind.Callout)
                {
                    var c = a;
                    if (c.Rect.Width < 40 || c.Rect.Height < 20)   // a click: make a sensible default bubble
                        c = c with { End = Clamp(new PointD(a.Start.X + a.FontSize * 9, a.Start.Y + a.FontSize * 2.6)) };
                    Rebuild();
                    if (TextRequested?.Invoke("Callout text", "") is { Length: > 0 } t) _model.Add(c with { Text = t });
                }
                else if (a.Rect.Width >= minSize && a.Rect.Height >= minSize) { _model.Add(a); AskForContext(a); }
                break;
            case DragState.Move or DragState.Handle when preview is { } moved:
                _model.Replace(moved);
                break;
            case DragState.CropDrag when crop is { Width: >= 8, Height: >= 8 } c2:
                _model.SetCrop(c2.Integral);
                break;
        }
        Rebuild();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // Capture lost mid-drag (Alt+Tab, a dialog): drop the unfinished edit.
        if (_drag is null) return;
        _drag = null; _preview = null; _cropPreview = null;
        Rebuild();
    }

    /// <summary>After drawing an arrow or shape, offer to add context (if enabled in Settings).</summary>
    private void AskForContext(Annotation a)
    {
        if (!AppSettings.Shared.AskForContext || a.Kind is not (AnnotationKind.Arrow or AnnotationKind.Line or AnnotationKind.Rectangle or AnnotationKind.Ellipse or AnnotationKind.Highlight)) return;
        Dispatcher.BeginInvoke(() => NoteRequested?.Invoke(a.Id, AppSettings.Shared.ListenOnPrompt));
    }

    private static PointD Constrained(PointD a, PointD b, bool box)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        if (box)
        {
            double m = Math.Max(Math.Abs(dx), Math.Abs(dy));
            return new PointD(a.X + (dx < 0 ? -m : m), a.Y + (dy < 0 ? -m : m));
        }
        // Snap lines to 45°.
        double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4), len = GeometryMath.Hypot(dx, dy);
        return new PointD(a.X + Math.Cos(angle) * len, a.Y + Math.Sin(angle) * len);
    }

    private void EditText(Annotation a)
    {
        var title = a.Kind == AnnotationKind.Step ? "Step label" : a.Kind == AnnotationKind.Callout ? "Callout text" : "Edit text";
        if (TextRequested?.Invoke(title, a.Text ?? "") is { } t) _model.SetText(a.Id, t);
    }

    // MARK: Keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        switch (e.Key)
        {
            case Key.Delete or Key.Back: _model.DeleteSelected(); break;
            case Key.Escape:
                _model.SelectedId = null;
                if (_model.Tool == Tool.Crop) _model.Tool = Tool.Select;
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down when _model.Selected is not null:
                double step = mods.HasFlag(ModifierKeys.Shift) ? 10 : 1;
                _model.Nudge(e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0, e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0);
                break;
            default:
                if (mods == ModifierKeys.None && Enum.GetValues<Tool>().FirstOrDefault(t => KeyFor(t) == e.Key) is var tool && KeyFor(tool) == e.Key)
                {
                    _model.Tool = tool;
                    break;
                }
                return;
        }
        e.Handled = true;
    }

    private static Key KeyFor(Tool t) => Enum.Parse<Key>(t.Key().ToString());
}

/// <summary>Scrolls and zooms the canvas; keeps the image centred when it's smaller than the view.</summary>
internal sealed class CanvasHost : ScrollViewer
{
    private readonly CanvasView _canvas;
    private readonly ScaleTransform _scale = new(1, 1);
    private bool _fitMode = true;
    public event Action<int>? ZoomChanged;

    public CanvasHost(CanvasView canvas)
    {
        _canvas = canvas;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Background = new SolidColorBrush(Color.FromRgb(41, 41, 41));
        Focusable = false;
        canvas.LayoutTransform = _scale;
        canvas.HorizontalAlignment = HorizontalAlignment.Center;
        canvas.VerticalAlignment = VerticalAlignment.Center;
        Content = canvas;
        SizeChanged += (_, _) => { if (_fitMode) Fit(scrollToStart: false); };
        Loaded += (_, _) => { Fit(); canvas.Focus(); };
    }

    private double DpiScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public int Percent => (int)Math.Round(_scale.ScaleX * DpiScale * 100);

    private void SetScale(double s)
    {
        s = Math.Clamp(s, 0.03, 8);
        _scale.ScaleX = _scale.ScaleY = s;
        _canvas.Zoom = s;
        _canvas.Rebuild();
        ZoomChanged?.Invoke(Percent);
    }

    /// <summary>Fits the image; a long scrolling capture fits its width (or height) at no more than 100% and scrolls.</summary>
    public void Fit(bool scrollToStart = true)
    {
        double w = _canvas.Width, h = _canvas.Height, aw = ActualWidth - 40, ah = ActualHeight - 40;
        if (w <= 0 || h <= 0 || aw <= 0 || ah <= 0) return;
        SetScale(ZoomFit.Scale(new SizeD(w, h), new SizeD(aw, ah), 1 / DpiScale));
        if (scrollToStart) ScrollToHome();
        _fitMode = true;
    }

    /// <summary>100% = one image pixel per screen pixel.</summary>
    public void ActualSize() { SetScale(1 / DpiScale); _fitMode = false; }

    public void ZoomBy(double f) { SetScale(_scale.ScaleX * f); _fitMode = false; }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            ZoomBy(e.Delta > 0 ? 1.15 : 1 / 1.15);
            e.Handled = true;
            return;
        }
        base.OnPreviewMouseWheel(e);
    }
}
