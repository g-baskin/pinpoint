using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>The single Pinpoint window: editor and library, with a recent-captures strip along the bottom.</summary>
internal sealed class MainWindow : Window
{
    private readonly Workspace _ws;
    private readonly DockPanel _top = new() { LastChildFill = false, Margin = new Thickness(8, 6, 8, 6) };
    private readonly ContentControl _center = new();
    private readonly ContentControl _bottom = new();
    private EditorModel? _boundEditor;
    private CanvasHost? _host;
    private CanvasView? _canvas;
    private ContentControl? _sidebarBody;
    private TextBlock? _zoomLabel;
    private readonly TextBox _stripSearch = new() { ToolTip = "Search" };
    private readonly TextBox _librarySearch = new() { VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4) };
    private readonly ContentControl _libraryButtons = new();
    private readonly ContentControl _libraryGrid = new();

    public MainWindow(Workspace ws)
    {
        _ws = ws;
        Title = "Pinpoint";
        Width = 1280; Height = 820; MinWidth = 900; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Pinpoint.ico")) is { } icon)
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(icon.Stream);
        var root = new DockPanel();
        var topBorder = new Border { Child = _top, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 1), Background = Brushes.WhiteSmoke };
        DockPanel.SetDock(topBorder, Dock.Top);
        var bottomBorder = new Border { Child = _bottom, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 1, 0, 0), Background = Brushes.WhiteSmoke };
        DockPanel.SetDock(bottomBorder, Dock.Bottom);
        root.Children.Add(topBorder);
        root.Children.Add(bottomBorder);
        root.Children.Add(_center);
        Content = root;

        ws.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Workspace.Editor) or nameof(Workspace.CurrentMode)) Rebuild();
            else if (e.PropertyName == nameof(Workspace.SidebarTab)) BuildSidebarBody();
        };
        ws.Library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LibraryModel.All) or nameof(LibraryModel.Filtered) or nameof(LibraryModel.Selection)
                or nameof(LibraryModel.Status) or nameof(LibraryModel.Busy) or nameof(LibraryModel.Preparing))
            {
                BuildBottom();
                if (ws.CurrentMode == Workspace.Mode.Library) RefreshLibrary();
            }
        };
        Ui.AutomationName(_stripSearch, "Search captures");
        Ui.AutomationName(_librarySearch, "Search names, tags and text inside screenshots");
        _stripSearch.TextChanged += (_, _) => { if (ws.Library.Query != _stripSearch.Text) ws.Library.Query = _stripSearch.Text; };
        _librarySearch.TextChanged += (_, _) => { if (ws.Library.Query != _librarySearch.Text) ws.Library.Query = _librarySearch.Text; };
        AppSettings.Shared.PropertyChanged += OnSettingsChanged;
        Closed += (_, _) => AppSettings.Shared.PropertyChanged -= OnSettingsChanged;
        PreviewKeyDown += OnShortcut;
        Closing += (_, _) => { Keyboard.ClearFocus(); ws.SaveCurrent(); };
        Rebuild();
    }

    private void Rebuild()
    {
        if (_boundEditor is not null) _boundEditor.PropertyChanged -= OnEditorChanged;
        _boundEditor = _ws.Editor;
        if (_boundEditor is not null) _boundEditor.PropertyChanged += OnEditorChanged;
        BuildTop();
        BuildBottom();
        if (_ws.CurrentMode == Workspace.Mode.Library) { _center.Content = BuildLibrary(); _canvas = null; _host = null; }
        else if (_ws.Editor is { } e) _center.Content = BuildEditor(e);
        else { _center.Content = BuildEmpty(); _canvas = null; _host = null; }
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_ws.SidebarTab == 1) BuildSidebarBody();
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(EditorModel.CanUndo) or nameof(EditorModel.CanRedo) or nameof(EditorModel.Dirty) or nameof(EditorModel.Crop) or nameof(EditorModel.Busy):
                BuildTop();
                if (e.PropertyName == nameof(EditorModel.Busy) && _ws.SidebarTab == 1) BuildSidebarBody();
                break;
            case nameof(EditorModel.Tool):
                BuildTop();
                if (_ws.SidebarTab == 0) BuildSidebarBody();
                break;
            case nameof(EditorModel.SelectedId) or nameof(EditorModel.Annotations):
                if (_ws.SidebarTab == 0) BuildSidebarBody();
                break;
            case nameof(EditorModel.Meta):
                BuildBottom();
                break;
        }
    }

    // MARK: Top bar

    private void BuildTop()
    {
        _top.Children.Clear();
        var capture = Ui.MenuButton("📷 Capture", "Capture (Ctrl+Shift+1). Click for more options.",
            ("Area or Window   Ctrl+Shift+1", () => AppController.Shared?.Capture(CaptureMode.Area)),
            ("Window   Ctrl+Shift+2", () => AppController.Shared?.Capture(CaptureMode.Window)),
            ("Full Screen   Ctrl+Shift+3", () => AppController.Shared?.Capture(CaptureMode.Screen)),
            ("All Screens   Ctrl+Shift+4", () => AppController.Shared?.Capture(CaptureMode.AllScreens)),
            ("Scrolling   Ctrl+Shift+5", () => AppController.Shared?.Capture(CaptureMode.Scrolling)),
            ("-", () => { }),
            ("Open Image…   Ctrl+O", () => AppController.Shared?.OpenImage()));
        Add(capture);
        var editorTab = Toggle("Editor", _ws.CurrentMode == Workspace.Mode.Editor, () => _ws.CurrentMode = Workspace.Mode.Editor);
        var libraryTab = Toggle("Library", _ws.CurrentMode == Workspace.Mode.Library, () => _ws.CurrentMode = Workspace.Mode.Library);
        Add(new Border { Width = 8 });
        Add(editorTab);
        Add(libraryTab);
        Add(Ui.Button("Settings", () => AppController.Shared?.ShowSettings(), "AI provider, capture options and shortcuts"));
        if (_ws.CurrentMode != Workspace.Mode.Editor || _ws.Editor is not { } m) return;
        Add(new Border { Width = 12 });
        foreach (var t in Enum.GetValues<Tool>())
        {
            var b = Ui.IconButton(t.Symbol(), () => m.Tool = t, t.Title());
            if (m.Tool == t) { b.Background = Ui.AccentSoft; b.BorderBrush = Ui.AccentBrush; }
            Add(b);
        }
        var right = new List<UIElement>
        {
            Ui.IconButton("↶", m.Undo, "Undo (Ctrl+Z)", m.CanUndo),
            Ui.IconButton("↷", m.Redo, "Redo (Ctrl+Y)", m.CanRedo),
        };
        if (m.Crop is not null) right.Add(Ui.Button("Reset Crop", () => m.SetCrop(null)));
        right.Add(Ui.Button("Copy", () => m.CopyImage(), "Copy the image with all markup and a notes panel (Ctrl+C). Paste it anywhere."));
        right.Add(Ui.MenuButton("Handoff", "Send this capture and its notes to a coding agent or a teammate",
            ("Copy for AI agent (notes + image path)", m.CopyHandoff),
            ("Copy file path (for a coding CLI)", m.CopyFilePath),
            ("Copy image with notes panel   Ctrl+C", () => m.CopyImage(true)),
            ("Copy image without notes panel", () => m.CopyImage(false)),
            ("Export handoff folder…", m.ExportHandoff)));
        right.Add(Ui.Button("Export…", m.Export, "Export (Ctrl+Shift+E)"));
        var save = Ui.Button(m.Dirty ? "Save" : "Saved", () => m.Save(), "Save to Library (Ctrl+S)");
        if (m.Dirty) save.FontWeight = FontWeights.SemiBold;
        right.Add(save);
        for (int i = right.Count - 1; i >= 0; i--)
        {
            DockPanel.SetDock(right[i], Dock.Right);
            _top.Children.Add(right[i]);
        }
    }

    private void Add(UIElement e)
    {
        DockPanel.SetDock(e, Dock.Left);
        _top.Children.Add(e);
    }

    private static Button Toggle(string text, bool on, Action click)
    {
        var b = Ui.Button(text, click);
        if (on) { b.Background = Ui.AccentSoft; b.BorderBrush = Ui.AccentBrush; b.FontWeight = FontWeights.SemiBold; }
        return b;
    }

    // MARK: Editor

    private UIElement BuildEditor(EditorModel m)
    {
        _canvas = new CanvasView(m);
        _canvas.TextRequested += (title, initial) => Ui.Prompt(this, title, initial, multiline: title == "Callout text");
        _canvas.NoteRequested += (id, listen) => ShowNotePrompt(m, id, listen);
        _host = new CanvasHost(_canvas);
        _host.ZoomChanged += p => { if (_zoomLabel is not null) _zoomLabel.Text = $"{p}%"; };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 420 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(310), MinWidth = 270, MaxWidth = 460 });
        Grid.SetColumn(_host, 0);
        var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Gainsboro };
        Grid.SetColumn(splitter, 1);
        var side = new DockPanel { Background = Brushes.White };
        var tabs = Ui.Row(Toggle("Properties", _ws.SidebarTab == 0, () => _ws.SidebarTab = 0), Toggle("Assistant", _ws.SidebarTab == 1, () => _ws.SidebarTab = 1));
        tabs.Margin = new Thickness(8);
        tabs.HorizontalAlignment = HorizontalAlignment.Center;
        DockPanel.SetDock(tabs, Dock.Top);
        side.Children.Add(tabs);
        _sidebarBody = new ContentControl();
        side.Children.Add(_sidebarBody);
        Grid.SetColumn(side, 2);
        grid.Children.Add(_host);
        grid.Children.Add(splitter);
        grid.Children.Add(side);
        BuildSidebarBody();
        return grid;
    }

    private void ShowNotePrompt(EditorModel m, Guid id, bool autoListen = false)
    {
        if (_canvas is null || m.Annotations.FirstOrDefault(a => a.Id == id) is not { } a) return;
        var anchor = a.Kind is AnnotationKind.Arrow or AnnotationKind.Line ? new RectD(a.End.X - 4, a.End.Y - 4, 8, 8) : a.Bounds;
        var prompt = new NotePrompt(m, id, _canvas, new Rect(anchor.X, anchor.Y, Math.Max(1, anchor.Width), Math.Max(1, anchor.Height)), autoListen);
        prompt.IsOpen = true;
    }

    private void BuildSidebarBody()
    {
        if (_sidebarBody is null || _ws.Editor is not { } m) return;
        // Keep the tab buttons in step with the chosen tab.
        if (_sidebarBody.Parent is DockPanel side && side.Children[0] is StackPanel tabs && tabs.Children.Count == 2)
        {
            foreach (var (b, on) in new[] { ((Button)tabs.Children[0], _ws.SidebarTab == 0), ((Button)tabs.Children[1], _ws.SidebarTab == 1) })
            {
                b.Background = on ? Ui.AccentSoft : SystemColors.ControlBrush;
                b.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
        _sidebarBody.Content = _ws.SidebarTab == 0 ? BuildProperties(m) : BuildAssistant(m);
    }

    private UIElement BuildProperties(EditorModel m)
    {
        var p = new StackPanel { Margin = new Thickness(12) };
        var kind = m.Selected?.Kind ?? m.Tool.Kind();
        if (kind is { } k)
        {
            p.Children.Add(Ui.Label(m.Selected is not null ? $"Selected {k.Raw()}" : CultureInfo.CurrentCulture.TextInfo.ToTitleCase(k.Raw()), 15, FontWeights.SemiBold));
            p.Children.Add(new Border { Height = 8 });
            var styles = QuickStyle.Presets(k);
            if (styles.Count > 0)
            {
                var grid = new WrapPanel();
                foreach (var s in styles)
                {
                    var b = new Button { Content = new Image { Source = s.Preview(k), Width = 58, Height = 40 }, Margin = new Thickness(2), Padding = new Thickness(0), ToolTip = "Apply this style" };
                    Ui.AutomationName(b, "Quick style");
                    b.Click += (_, _) => m.Apply(s);
                    grid.Children.Add(b);
                }
                p.Children.Add(Ui.Section("Quick Styles", grid));
            }
            if (k is not (AnnotationKind.Blur or AnnotationKind.Redact))
                p.Children.Add(Ui.Section(k == AnnotationKind.Callout ? "Bubble / text colour" : "Colour",
                    Ui.ColorRow(m.Color, c => { m.Color = c; m.StyleChanged(); BuildSidebarBody(); })));
            if (k.SupportsFill())
            {
                var none = Ui.Button("None", () => { m.FillColor = null; m.StyleChanged(); BuildSidebarBody(); }, "No fill", m.FillColor is not null);
                p.Children.Add(Ui.Section("Fill", none, Ui.ColorRow(m.FillColor, c => { m.FillColor = c.WithAlpha(k == AnnotationKind.Callout ? 1 : 0.3); m.StyleChanged(); BuildSidebarBody(); })));
            }
            if (k is AnnotationKind.Arrow or AnnotationKind.Line or AnnotationKind.Rectangle or AnnotationKind.Ellipse or AnnotationKind.Callout)
                p.Children.Add(SliderSection("Width", m.LineWidth, 0, 40, v => m.LineWidth = v, m.StyleChanged));
            if (k is AnnotationKind.Text or AnnotationKind.Callout or AnnotationKind.Step)
                p.Children.Add(SliderSection("Size", m.FontSize, 10, 140, v => m.FontSize = v, m.StyleChanged));
            if (k is not (AnnotationKind.Blur or AnnotationKind.Redact or AnnotationKind.Highlight))
            {
                var shadow = new CheckBox { Content = "Shadow", IsChecked = m.Shadow, Margin = new Thickness(0, 0, 0, 12) };
                shadow.Click += (_, _) => { m.Shadow = shadow.IsChecked == true; m.StyleChanged(); };
                p.Children.Add(shadow);
            }
        }
        else if (m.Tool == Tool.Crop)
        {
            p.Children.Add(Ui.Label("Crop", 15, FontWeights.SemiBold));
            p.Children.Add(Ui.Label("Drag over the image to choose what to keep. Press Esc to finish.", 12, color: Ui.Muted));
            if (m.Crop is not null) p.Children.Add(Ui.Button("Reset Crop", () => m.SetCrop(null)));
        }
        else
        {
            p.Children.Add(Ui.Label("Select", 15, FontWeights.SemiBold));
            p.Children.Add(Ui.Label("Click an item to select it, drag to move it, and drag its round handles to resize it. Double-click text to edit it.", 12, color: Ui.Muted));
        }

        if (m.Selected is { } sel && sel.Kind != AnnotationKind.Note)
            p.Children.Add(Ui.Button(sel.HasNote ? "Edit note" : "Add voice note", () => ShowNotePrompt(m, sel.Id, autoListen: true)));
        if (BuildNotes(m) is { } notes) p.Children.Add(notes);

        if (m.Selected is not null)
        {
            p.Children.Add(Ui.Divider());
            p.Children.Add(Ui.Row(Ui.Button("Bring to front", m.BringToFront), Ui.Button("Send to back", m.SendToBack),
                                  Ui.Button("Duplicate", m.DuplicateSelected), Ui.Button("Delete", m.DeleteSelected, "Delete (Del)")));
        }

        p.Children.Add(Ui.Divider());
        p.Children.Add(Ui.Section("Capture", MetaFields(m).ToArray()));
        return new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static StackPanel SliderSection(string title, double value, double min, double max, Action<double> set, Action commit)
    {
        var label = Ui.Label($"{title}  {(int)value}", 11, FontWeights.SemiBold, Ui.Muted);
        var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), SmallChange = 1, LargeChange = 4 };
        Ui.AutomationName(slider, title);
        slider.ValueChanged += (_, e) => { set(e.NewValue); label.Text = $"{title}  {(int)e.NewValue}"; };
        slider.PreviewMouseUp += (_, _) => commit();
        slider.KeyUp += (_, _) => commit();
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        p.Children.Add(label);
        p.Children.Add(slider);
        return p;
    }

    private static IEnumerable<UIElement> MetaFields(EditorModel m)
    {
        var name = new TextBox { Text = m.Meta.Name, Margin = new Thickness(0, 2, 0, 4) };
        Ui.AutomationName(name, "Name");
        name.LostKeyboardFocus += (_, _) => m.SetName(name.Text.Trim().Length == 0 ? m.Meta.Name : name.Text.Trim());
        var tags = new TextBox { Text = string.Join(", ", m.Meta.Tags), Margin = new Thickness(0, 0, 0, 4), ToolTip = "Tags (comma separated)" };
        Ui.AutomationName(tags, "Tags, comma separated");
        tags.LostKeyboardFocus += (_, _) => m.SetTags(tags.Text);
        yield return name;
        yield return tags;
        yield return Ui.Label($"{m.Meta.Width} × {m.Meta.Height} px{(m.Meta.SourceApp is null ? "" : $" • {m.Meta.SourceApp}")}", 11, color: Ui.Muted);
    }

    /// <summary>Every note on this capture, numbered like the badges on the image.</summary>
    private UIElement? BuildNotes(EditorModel m)
    {
        var numbers = Notes.Numbers(m.Annotations);
        var noted = m.Annotations.Where(a => numbers.ContainsKey(a.Id)).ToList();
        if (noted.Count == 0) return null;
        var p = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var head = new DockPanel();
        var copy = Ui.Button("Copy for AI", m.CopyHandoff);
        DockPanel.SetDock(copy, Dock.Right);
        head.Children.Add(copy);
        head.Children.Add(Ui.Label("Notes", 11, FontWeights.SemiBold, Ui.Muted));
        p.Children.Add(head);
        foreach (var a in noted)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var badge = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromRgb(51, 51, 51)),
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 6, 0),
                Child = new TextBlock { Text = numbers[a.Id].ToString(CultureInfo.InvariantCulture), Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            DockPanel.SetDock(badge, Dock.Left);
            var box = new TextBox { Text = a.Note ?? "", TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Ui.AutomationName(box, $"Note {numbers[a.Id]}");
            var id = a.Id;
            box.LostKeyboardFocus += (_, _) => m.SetNote(id, box.Text);
            row.Children.Add(badge);
            row.Children.Add(box);
            p.Children.Add(row);
        }
        return p;
    }

    private UIElement BuildAssistant(EditorModel m)
    {
        var settings = AppSettings.Shared;
        var dock = new DockPanel { Margin = new Thickness(10) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var modelLabel = Ui.Label(settings.IsAIConfigured ? settings.Current.Model.Length == 0 ? settings.Current.Kind.DisplayName() : settings.Current.Model : "Not set up", 11, color: Ui.Muted, wrap: false);
        DockPanel.SetDock(modelLabel, Dock.Right);
        head.Children.Add(modelLabel);
        head.Children.Add(Ui.Label("✨ Assistant", 15, FontWeights.SemiBold));
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);

        var actions = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 8), IsEnabled = !m.Busy };
        actions.Children.Add(Ui.MenuButton("Auto-redact", "Cover emails, keys, card numbers, faces and your redact words",
            ("Blur", () => m.AutoRedact(AnnotationKind.Blur)), ("Black boxes", () => m.AutoRedact(AnnotationKind.Redact))));
        actions.Children.Add(Ui.Button("Copy text", m.ExtractText, "Copy all text found in the image"));
        actions.Children.Add(Ui.Button("Summarize", m.Summarize));
        actions.Children.Add(Ui.Button("Name & tag", m.NameAndTag));
        DockPanel.SetDock(actions, Dock.Top);
        dock.Children.Add(actions);

        if (!settings.IsAIConfigured)
        {
            var setup = Ui.Button("Set up AI in Settings…", () => AppController.Shared?.ShowSettings());
            DockPanel.SetDock(setup, Dock.Bottom);
            dock.Children.Add(setup);
        }
        var input = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var prompt = new TextBox { TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, MaxHeight = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Ui.AutomationName(prompt, "Tell the assistant what to do");
        void Send() { var t = prompt.Text; prompt.Text = ""; m.RunAgent(t); }
        prompt.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Send(); e.Handled = true; } };
        var go = m.Busy ? Ui.IconButton("■", m.CancelAI, "Stop") : Ui.IconButton("➤", Send, "Send (Enter)");
        DockPanel.SetDock(go, Dock.Right);
        input.Children.Add(go);
        input.Children.Add(prompt);
        DockPanel.SetDock(input, Dock.Bottom);
        dock.Children.Add(input);

        var list = new StackPanel();
        if (m.Log.Count == 0)
            list.Children.Add(Ui.Label("Ask for an edit, for example:\n• “Point an arrow at the Save button”\n• “Blur every email and face”\n• “Number the steps in the menu”\n• “Crop to the dialog”", 12, color: Ui.Muted));
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Background = Brushes.White };
        void AddRow(LogEntry e)
        {
            var tb = new TextBox
            {
                Text = e.Role == LogRole.Error ? "⚠ " + e.Text : e.Text, IsReadOnly = true, BorderThickness = new Thickness(0), TextWrapping = TextWrapping.Wrap,
                Background = e.Role == LogRole.User ? Ui.AccentSoft : Brushes.Transparent, Padding = new Thickness(e.Role == LogRole.User ? 6 : 0),
                Margin = new Thickness(0, 3, 0, 3),
                FontWeight = e.Role == LogRole.User ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = e.Role == LogRole.Error ? Ui.ErrorBrush : e.Role == LogRole.Tool ? Ui.Muted : Brushes.Black,
                FontFamily = e.Role == LogRole.Tool ? new FontFamily("Consolas") : new FontFamily("Segoe UI"),
                FontSize = e.Role == LogRole.Tool ? 11 : 12,
            };
            list.Children.Add(tb);
        }
        foreach (var e in m.Log) AddRow(e);
        if (m.Busy) list.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 6, 0, 0) });
        m.Log.CollectionChanged += OnLog;
        void OnLog(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (!scroll.IsLoaded && scroll.Parent is null) { m.Log.CollectionChanged -= OnLog; return; }
            foreach (LogEntry n in e.NewItems ?? Array.Empty<LogEntry>()) { if (list.Children.Count == 1 && m.Log.Count == 1 && list.Children[0] is TextBlock) list.Children.Clear(); AddRow(n); }
            scroll.ScrollToEnd();
        }
        scroll.Unloaded += (_, _) => m.Log.CollectionChanged -= OnLog;
        scroll.Loaded += (_, _) => scroll.ScrollToEnd();
        dock.Children.Add(new Border { BorderBrush = Brushes.Gainsboro, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(6), Child = scroll });
        return dock;
    }

    private UIElement BuildEmpty()
    {
        var p = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        p.Children.Add(new TextBlock { Text = "📷", FontSize = 54, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brushes.Gray, FontFamily = Ui.SymbolFont });
        p.Children.Add(Ui.Label("Press Ctrl+Shift+1 to capture, or pick a recent capture below.", 13, color: Brushes.LightGray));
        var b = Ui.Button("Capture Now", () => AppController.Shared?.Capture(CaptureMode.Area));
        b.HorizontalAlignment = HorizontalAlignment.Center;
        b.Margin = new Thickness(0, 12, 0, 0);
        p.Children.Add(b);
        return new Border { Background = new SolidColorBrush(Color.FromRgb(41, 41, 41)), Child = p };
    }

    // MARK: Bottom strip

    private void BuildBottom()
    {
        var lib = _ws.Library;
        if (_ws.CurrentMode == Workspace.Mode.Library)
        {
            _bottom.Content = new TextBlock
            {
                Text = lib.Status.Length == 0 ? $"{lib.Filtered.Count} captures • {lib.Selection.Count} selected" : lib.Status,
                ToolTip = lib.Status.Length == 0 ? null : lib.Status,
                Margin = new Thickness(10, 4, 10, 4), Foreground = Ui.Muted, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            return;
        }
        var dock = new DockPanel { Margin = new Thickness(10, 4, 10, 4), Height = 80 };
        var left = new StackPanel { Width = 150, VerticalAlignment = VerticalAlignment.Center };
        Detach(_stripSearch);
        if (_stripSearch.Text != lib.Query) _stripSearch.Text = lib.Query;
        left.Children.Add(_stripSearch);
        left.Children.Add(Ui.Label($"{lib.Filtered.Count} captures", 10, color: Ui.Muted));
        DockPanel.SetDock(left, Dock.Left);
        dock.Children.Add(left);
        if (_host is not null)
        {
            _zoomLabel = new TextBlock { Text = $"{_host.Percent}%", Width = 44, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
            var zoom = Ui.Row(Ui.IconButton("−", () => _host?.ZoomBy(1 / 1.25), "Zoom out (Ctrl+-)"), _zoomLabel,
                              Ui.IconButton("+", () => _host?.ZoomBy(1.25), "Zoom in (Ctrl++)"),
                              Ui.Button("Fit", () => _host?.Fit(), "Fit to window (Ctrl+0)"), Ui.Button("100%", () => _host?.ActualSize(), "Actual pixels"));
            DockPanel.SetDock(zoom, Dock.Right);
            dock.Children.Add(zoom);
        }
        var strip = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var meta in lib.Filtered.Take(150))
        {
            bool current = _ws.Editor?.Meta.Id == meta.Id;
            var thumb = new Border
            {
                Width = 92, Height = 62, Margin = new Thickness(4, 6, 4, 6), CornerRadius = new CornerRadius(6), ClipToBounds = true, Cursor = Cursors.Hand,
                BorderBrush = current ? Ui.AccentBrush : Brushes.LightGray, BorderThickness = new Thickness(current ? 3 : 1),
                Background = lib.Thumb(meta.Id) is { } img ? new ImageBrush(img) { Stretch = Stretch.UniformToFill } : Brushes.Gainsboro,
                ToolTip = meta.Name, Focusable = true,
            };
            if (meta.IsRecording) thumb.Child = RecordingBadge(small: true);
            Ui.AutomationName(thumb, meta.IsRecording ? $"Recording: {meta.Name}" : meta.Name);
            var id = meta.Id;
            thumb.MouseLeftButtonUp += (_, _) => { Keyboard.ClearFocus(); _ws.Open(id); };
            thumb.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ws.Open(id); };
            thumb.ContextMenu = CaptureMenu(id, includeOpen: false);
            strip.Children.Add(thumb);
        }
        dock.Children.Add(new ScrollViewer { Content = strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        _bottom.Content = dock;
    }

    private ContextMenu CaptureMenu(Guid id, bool includeOpen)
    {
        var lib = _ws.Library;
        var menu = new ContextMenu();
        void Item(string label, Action a) { var mi = new MenuItem { Header = label }; mi.Click += (_, _) => a(); menu.Items.Add(mi); }
        bool recording = lib.Store.Meta(id)?.IsRecording == true;
        if (recording)
        {
            Item("Play Recording", () => _ws.Open(id));
            Item("Copy for AI agent", () => lib.CopyForAgent(id));
            Item("Export Handoff Folder…", () => lib.ExportHandoff(id, this));
            menu.Items.Add(new Separator());
            Item("Copy Preview Image", () => lib.Copy(id));
        }
        else
        {
            if (includeOpen) Item("Open in Editor", () => _ws.Open(id));
            Item("Copy Image", () => lib.Copy(id));
        }
        Item("Copy File Path", () => lib.CopyPath(id));
        Item("Show in File Explorer", () => AppController.RevealInExplorer(lib.Store.SharePath(id)));
        menu.Items.Add(new Separator());
        Item("Move to Recycle Bin", () =>
        {
            var ids = lib.Selection.Contains(id) ? lib.Selection.ToList() : [id];
            lib.Delete(ids);
            _ws.CloseIfDeleted();
        });
        return menu;
    }

    // MARK: Library

    /// <summary>"▶ Recording" in the corner of a recording's thumbnail.</summary>
    private static Border RecordingBadge(bool small) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x10, 0x10, 0x10)), CornerRadius = new CornerRadius(4),
        Padding = new Thickness(small ? 3 : 6, 1, small ? 3 : 6, 1), Margin = new Thickness(small ? 3 : 5),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
        Child = new TextBlock { Text = small ? "▶" : "▶ Recording", Foreground = Brushes.White, FontSize = small ? 9 : 10, FontWeight = FontWeights.SemiBold },
    };

    private static void Detach(FrameworkElement e)
    {
        if (e.Parent is Panel p) p.Children.Remove(e);
        else if (e.Parent is Decorator d) d.Child = null;
    }

    private UIElement BuildLibrary()
    {
        var dock = new DockPanel();
        var bar = new DockPanel { Margin = new Thickness(10) };
        DockPanel.SetDock(_libraryButtons, Dock.Right);
        Detach(_libraryButtons);
        bar.Children.Add(_libraryButtons);
        Detach(_librarySearch);
        if (_librarySearch.Text != _ws.Library.Query) _librarySearch.Text = _ws.Library.Query;
        bar.Children.Add(_librarySearch);
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        if (_libraryGrid.Parent is Panel old) old.Children.Remove(_libraryGrid);
        dock.Children.Add(_libraryGrid);
        RefreshLibrary();
        return dock;
    }

    private void RefreshLibrary()
    {
        var lib = _ws.Library;
        var buttons = Ui.Row(
            Ui.Button("✨ Auto-name", lib.AutoTag, "AI names and tags the selected captures (or all un-named ones)", !lib.Busy),
            Ui.Button("Make Guide", lib.MakeGuide, "Turn the selected captures, in the order you picked them, into a step-by-step guide", lib.Selection.Count > 0 && !lib.Busy),
            Ui.Button("Open Folder", () => AppController.Shared?.OpenLibraryFolder(), "Open the library folder"));
        if (lib.Busy || lib.Preparing > 0) buttons.Children.Insert(0, new ProgressBar { IsIndeterminate = true, Width = 60, Height = 6, Margin = new Thickness(8, 0, 8, 0) });
        _libraryButtons.Content = buttons;
        var filtered = lib.Filtered;
        if (filtered.Count == 0)
        {
            _libraryGrid.Content = new TextBlock
            {
                Text = lib.All.Count == 0 ? "No captures yet. Press Ctrl+Shift+1 to grab part of the screen." : $"Nothing matches “{lib.Query}”.",
                Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            return;
        }
        var wrap = new WrapPanel { Margin = new Thickness(10) };
        foreach (var m in filtered) wrap.Children.Add(Card(m));
        _libraryGrid.Content = new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private UIElement Card(CaptureMeta m)
    {
        var lib = _ws.Library;
        int order = lib.Selection.IndexOf(m.Id);
        var image = new Grid { Height = 120, Background = new SolidColorBrush(Color.FromArgb(16, 0, 0, 0)) };
        if (lib.Thumb(m.Id) is { } img) image.Children.Add(new Image { Source = img, Stretch = Stretch.Uniform });
        if (m.IsRecording) image.Children.Add(RecordingBadge(small: false));
        if (order >= 0)
        {
            image.Children.Add(new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Ui.AccentBrush, Margin = new Thickness(5),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = (order + 1).ToString(CultureInfo.InvariantCulture), Foreground = Brushes.White, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
        }
        var p = new StackPanel();
        p.Children.Add(image);
        p.Children.Add(Ui.Label(m.Name, 12, FontWeights.Medium, wrap: false));
        var sub = string.Join("  ", new[] { m.Created.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) }.Concat(m.Tags.Take(3).Select(t => "#" + t)));
        p.Children.Add(Ui.Label(sub, 10, color: Ui.Muted, wrap: false));
        var card = new Border
        {
            Width = 200, Margin = new Thickness(7), Padding = new Thickness(6), CornerRadius = new CornerRadius(10), Child = p,
            BorderBrush = order >= 0 ? Ui.AccentBrush : Brushes.Transparent, BorderThickness = new Thickness(2), Background = Brushes.White,
            Cursor = Cursors.Hand, Focusable = true, ToolTip = m.Name,
        };
        Ui.AutomationName(card, m.IsRecording ? $"Recording: {m.Name}" : m.Name);
        var id = m.Id;
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.ClickCount >= 2) { _ws.Open(id); return; }
            lib.Toggle(id, extend: Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        };
        card.PreviewMouseLeftButtonDown += (_, e) => { if (e.ClickCount >= 2) { _ws.Open(id); e.Handled = true; } };
        card.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) _ws.Open(id);
            else if (e.Key == Key.Space) lib.Toggle(id, extend: true);
        };
        card.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            var path = lib.Store.SharePath(id);
            DragDrop.DoDragDrop(card, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);
        };
        card.ContextMenu = CaptureMenu(id, includeOpen: true);
        return card;
    }

    // MARK: Shortcuts

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control && e.Key == Key.O) { AppController.Shared?.OpenImage(); e.Handled = true; return; }
        if (_ws.Editor is not { } m || _ws.CurrentMode != Workspace.Mode.Editor) return;
        // Save works from anywhere; other shortcuts are left to text boxes.
        if (mods == ModifierKeys.Control && e.Key == Key.S) { Keyboard.ClearFocus(); m.Save(); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBox) return;
        switch (mods, e.Key)
        {
            case (ModifierKeys.Control, Key.Z): m.Undo(); break;
            case (ModifierKeys.Control, Key.Y) or (ModifierKeys.Control | ModifierKeys.Shift, Key.Z): m.Redo(); break;
            case (ModifierKeys.Control, Key.C): m.CopyImage(); break;
            case (ModifierKeys.Control, Key.S): m.Save(); break;
            case (ModifierKeys.Control | ModifierKeys.Shift, Key.E): m.Export(); break;
            case (ModifierKeys.Control, Key.A): m.Tool = Tool.Select; m.SelectedId = m.Annotations.LastOrDefault()?.Id; break;
            case (ModifierKeys.Control, Key.D): m.DuplicateSelected(); break;
            case (ModifierKeys.Control, Key.D0): _host?.Fit(); break;
            case (ModifierKeys.Control, Key.OemPlus or Key.Add): _host?.ZoomBy(1.25); break;
            case (ModifierKeys.Control, Key.OemMinus or Key.Subtract): _host?.ZoomBy(1 / 1.25); break;
            default: return;
        }
        e.Handled = true;
    }
}
