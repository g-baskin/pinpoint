using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>Small builders so the code-built UI stays readable.</summary>
internal static class Ui
{
    public static readonly Brush Muted = Frozen(new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x6B)));
    public static readonly Brush AccentBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4)));
    public static readonly Brush AccentSoft = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0x00, 0x78, 0xD4)));
    public static readonly Brush ErrorBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)));
    public static readonly FontFamily SymbolFont = new("Segoe UI Symbol, Segoe UI Emoji, Segoe UI");

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static Button Button(string text, Action click, string? tip = null, bool enabled = true)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(2), ToolTip = tip, IsEnabled = enabled };
        if (tip is not null) AutomationName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    public static Button IconButton(string symbol, Action click, string tip, bool enabled = true)
    {
        var b = Button(symbol, click, tip, enabled);
        b.FontFamily = SymbolFont;
        b.MinWidth = 30;
        b.Padding = new Thickness(6, 2, 6, 2);
        return b;
    }

    public static void AutomationName(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);

    /// <summary>A button that opens a menu of actions.</summary>
    public static Button MenuButton(string text, string tip, params (string Label, Action Action)[] items)
    {
        var menu = new ContextMenu();
        foreach (var (label, action) in items)
        {
            if (label == "-") { menu.Items.Add(new Separator()); continue; }
            var mi = new MenuItem { Header = label };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        var b = Button(text + "  ▾", () => { }, tip);
        b.ContextMenu = menu;
        b.Click += (_, _) => { menu.PlacementTarget = b; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; };
        return b;
    }

    public static TextBlock Label(string text, double size = 12, FontWeight? weight = null, Brush? color = null, bool wrap = true) => new()
    {
        Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = color ?? Brushes.Black,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    public static StackPanel Section(string title, params UIElement[] content)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        p.Children.Add(Label(title, 11, FontWeights.SemiBold, Muted));
        foreach (var c in content) p.Children.Add(c);
        return p;
    }

    public static StackPanel Row(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    public static Separator Divider() => new() { Margin = new Thickness(0, 6, 0, 6) };

    /// <summary>The preset colours as round swatches.</summary>
    public static WrapPanel ColorRow(Rgba? selected, Action<Rgba> pick)
    {
        var p = new WrapPanel();
        foreach (var c in Rgba.Presets)
        {
            bool on = selected is { } s && s.WithAlpha(1) == c;
            var dot = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(2), Cursor = Cursors.Hand,
                Background = AnnotationRenderer.Brush(c), BorderBrush = on ? AccentBrush : Brushes.Gray, BorderThickness = new Thickness(on ? 2.5 : 1),
                ToolTip = ColorName(c), Focusable = true,
            };
            AutomationName(dot, ColorName(c));
            dot.MouseLeftButtonUp += (_, _) => pick(c);
            dot.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) pick(c); };
            p.Children.Add(dot);
        }
        var custom = Button("…", () =>
        {
            using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                pick(new Rgba(dlg.Color.R / 255.0, dlg.Color.G / 255.0, dlg.Color.B / 255.0));
        }, "Custom colour");
        custom.Padding = new Thickness(6, 0, 6, 0);
        p.Children.Add(custom);
        return p;
    }

    private static string ColorName(Rgba c) =>
        c == Rgba.Red ? "Red" : c == Rgba.Orange ? "Orange" : c == Rgba.Yellow ? "Yellow" : c == Rgba.Green ? "Green" :
        c == Rgba.Blue ? "Blue" : c == Rgba.Purple ? "Purple" : c == Rgba.Black ? "Black" : "White";

    /// <summary>A modal one-line (or multi-line) text prompt. Returns null on Cancel.</summary>
    public static string? Prompt(Window? owner, string title, string initial, bool multiline = false)
    {
        var box = new TextBox
        {
            Text = initial, MinWidth = 340, Margin = new Thickness(0, 8, 0, 12), AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multiline ? 70 : 0,
        };
        AutomationName(box, title);
        var w = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner, Owner = owner,
        };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        ok.Click += (_, _) => w.DialogResult = true;
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(Label(title, 13, FontWeights.SemiBold));
        panel.Children.Add(box);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
        w.Content = panel;
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? box.Text : null;
    }
}

/// <summary>"Add more context?": appears next to new markup. Type, talk with the mic (or say “yes” and keep talking), Enter saves.</summary>
internal sealed class NotePrompt : Popup
{
    private readonly EditorModel _model;
    private readonly Guid _id;
    private readonly TextBox _box;
    private bool _answered, _done, _settingText;
    private string _baseText = "";
    private readonly Button _mic;
    private readonly TextBlock _listening, _error;
    private readonly SpeechDictation _speech = SpeechDictation.Shared;

    public NotePrompt(EditorModel model, Guid id, UIElement target, Rect anchor, bool autoListen)
    {
        _model = model;
        _id = id;
        var a = model.Annotations.FirstOrDefault(x => x.Id == id);
        bool isPin = a?.Kind == AnnotationKind.Note;
        PlacementTarget = target;
        PlacementRectangle = anchor;
        Placement = PlacementMode.Right;
        StaysOpen = false;
        AllowsTransparency = true;
        _box = new TextBox
        {
            Text = a?.Note ?? "", Width = 340, MinHeight = 48, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false,
            Margin = new Thickness(0, 6, 0, 8), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 140,
        };
        Ui.AutomationName(_box, isPin ? "Note" : "More context");
        _answered = _box.Text.Length > 0;
        _box.TextChanged += (_, e) =>
        {
            if (_settingText) return;
            // Typing while dictating takes over from the mic.
            if (_speech.IsListening) { _speech.Stop(); return; }
            // A dictation app pastes a whole phrase at once: treat a leading "yes" or a lone "no" as the answer.
            if (_answered || _box.Text.Length < 2 || e.Changes.All(c => c.AddedLength < 2)) return;
            _answered = true;
            var (skip, text) = NoteAnswer.Interpret(_box.Text);
            if (skip) { _box.Text = ""; Skip(); }
            else if (text != _box.Text) { _box.Text = text; _box.CaretIndex = text.Length; }
        };
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { Save(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Skip(); e.Handled = true; }
        };
        _mic = Ui.IconButton("🎤", ToggleListening, "Talk (click again to stop)");
        _listening = Ui.Label("", 11, FontWeights.SemiBold, Ui.ErrorBrush, wrap: false);
        _error = Ui.Label("", 11, color: Ui.ErrorBrush);
        _error.Width = 340;
        _error.Visibility = Visibility.Collapsed;
        var save = Ui.Button("Save", Save, "Save the note (Enter)");
        save.IsDefault = true;
        var skipBtn = Ui.Button("Skip", Skip, "Close without a note (Esc)");
        bool external = ExternalDictation.Active;
        var hint = Ui.Label(external ? "Use your dictation app's shortcut to talk" : "Enter saves · Win+H for voice typing", 11, color: Ui.Muted);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(6, 0, 6, 0);
        var panel = new StackPanel { Margin = new Thickness(12) };
        var title = new DockPanel();
        DockPanel.SetDock(_listening, Dock.Right);
        title.Children.Add(_listening);
        title.Children.Add(Ui.Label(isPin ? "What's this note about?" : "Add more context?", 14, FontWeights.SemiBold));
        panel.Children.Add(title);
        panel.Children.Add(_box);
        panel.Children.Add(_error);
        var buttons = new DockPanel();
        DockPanel.SetDock(skipBtn, Dock.Right);
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(_mic, Dock.Left);
        buttons.Children.Add(skipBtn);
        buttons.Children.Add(save);
        buttons.Children.Add(_mic);
        buttons.Children.Add(hint);
        panel.Children.Add(buttons);
        Child = new Border
        {
            Background = Brushes.White, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Child = panel, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.3 }, Margin = new Thickness(8),
        };
        _speech.PropertyChanged += OnSpeech;
        Opened += (_, _) =>
        {
            _box.Focus();
            _box.CaretIndex = _box.Text.Length;
            // Keep the note box focused so a dictation app can type straight into it.
            if (autoListen && !external && _box.Text.Length == 0) StartListening(stopAfterSilence: TimeSpan.FromSeconds(2.2), autoAnswer: true);
        };
        // Clicking elsewhere keeps what was typed, like the macOS popover.
        Closed += (_, _) =>
        {
            _speech.PropertyChanged -= OnSpeech;
            _speech.Stop();
            if (!_done) Finish(save: _box.Text.Trim().Length > 0);
        };
    }

    private void OnSpeech(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        _listening.Text = _speech.IsListening ? "● Listening…" : "";
        _mic.Background = _speech.IsListening ? Ui.AccentSoft : SystemColors.ControlBrush;
        _error.Text = _speech.LastError ?? "";
        _error.Visibility = string.IsNullOrEmpty(_speech.LastError) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ToggleListening()
    {
        if (_speech.IsListening) _speech.Stop();
        else StartListening(stopAfterSilence: null, autoAnswer: false);
        _box.Focus();
    }

    private async void StartListening(TimeSpan? stopAfterSilence, bool autoAnswer)
    {
        _baseText = _box.Text.Length == 0 || _box.Text.EndsWith(' ') ? _box.Text : _box.Text + " ";
        await _speech.StartAsync(stopAfterSilence, (text, isFinal) =>
        {
            if (_done) return;
            _settingText = true;
            _box.Text = _baseText + text;
            _box.CaretIndex = _box.Text.Length;
            _settingText = false;
            if (!isFinal || !autoAnswer || _answered || text.Trim().Length == 0) return;
            _answered = true;
            var (skip, cleaned) = NoteAnswer.Interpret(text);
            if (skip) { _box.Text = ""; Skip(); return; }
            _settingText = true;
            _box.Text = _baseText + cleaned;
            _box.CaretIndex = _box.Text.Length;
            _settingText = false;
        });
        OnSpeech(null, new System.ComponentModel.PropertyChangedEventArgs(null));
    }

    private void Save() { Finish(save: true); IsOpen = false; }
    private void Skip() { Finish(save: false); IsOpen = false; }

    private void Finish(bool save)
    {
        if (_done) return;
        _done = true;
        if (save) { _model.SetNote(_id, _box.Text); return; }
        // An empty pin is pointless: remove it. Other markup stays, just without a note.
        var a = _model.Annotations.FirstOrDefault(x => x.Id == _id);
        if (a?.Kind == AnnotationKind.Note && string.IsNullOrEmpty(a.Note)) _model.Remove(_id);
    }
}
