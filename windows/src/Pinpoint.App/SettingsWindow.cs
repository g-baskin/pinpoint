using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>AI provider and sign-in, capturing and recording, what happens after each capture, notes, displays, shortcuts and Windows integration.</summary>
internal sealed class SettingsWindow : Window
{
    private readonly AppSettings _s = AppSettings.Shared;
    private readonly ContentControl _provider = new();
    private readonly TextBlock _status = Ui.Label("", 11, color: Ui.Muted);
    private List<string> _models = [];
    private CancellationTokenSource? _signIn;
    private bool _working;
    private CheckBox? _mic;
    private readonly ContentControl _model = new();

    public SettingsWindow()
    {
        Title = "Pinpoint Settings";
        Width = 560; Height = 720; MinWidth = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var p = new StackPanel { Margin = new Thickness(16) };
        p.Children.Add(Group("AI provider", _provider));
        p.Children.Add(Group("Capturing", CapturingSection()));
        p.Children.Add(Group("Recording", RecordingSection()));
        p.Children.Add(Group("After each capture", AfterCapture()));
        p.Children.Add(Group("Voice notes", NotesSection()));
        p.Children.Add(Group("Displays", Displays()));
        p.Children.Add(Group("Shortcuts", Shortcuts()));
        p.Children.Add(Group("Library", LibrarySection()));
        p.Children.Add(Group("Windows", WindowsSection()));
        Content = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        BuildProvider();
        // The taskbar-corner menu can change the microphone setting while this window is open.
        void OnSetting(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (_mic is not null && e.PropertyName is nameof(AppSettings.RecordMicrophone) or null) _mic.IsChecked = _s.RecordMicrophone;
        }
        _s.PropertyChanged += OnSetting;
        WhisperModel.Changed += BuildModel;
        Closed += (_, _) =>
        {
            _signIn?.Cancel();
            _s.PropertyChanged -= OnSetting;
            WhisperModel.Changed -= BuildModel;
        };
    }

    private static GroupBox Group(string title, UIElement content) =>
        new() { Header = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold }, Content = content, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(8) };

    private static CheckBox Check(string text, bool value, Action<bool> set)
    {
        var c = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value, Margin = new Thickness(0, 3, 0, 3) };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    private static TextBlock Hint(string text) => Ui.Label(text, 11, color: Ui.Muted);

    private static StackPanel Field(string label, UIElement input)
    {
        var p = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        p.Children.Add(Ui.Label(label, 11, FontWeights.SemiBold, Ui.Muted));
        p.Children.Add(input);
        if (input is FrameworkElement fe) Ui.AutomationName(fe, label);
        return p;
    }

    // MARK: Provider

    private void BuildProvider()
    {
        var p = new StackPanel();
        var kinds = RawEnum<ProviderKind>.All.ToList();
        var picker = new ComboBox { ItemsSource = kinds.Select(k => k.DisplayName()).ToList(), SelectedIndex = kinds.IndexOf(_s.Provider) };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0 || kinds[picker.SelectedIndex] == _s.Provider) return;
            _s.Provider = kinds[picker.SelectedIndex];
            _models = [];
            _status.Text = "";
            BuildProvider();
        };
        p.Children.Add(Field("Provider", picker));
        var cur = _s.Current;
        if (cur.Kind == ProviderKind.Chatgpt) { p.Children.Add(ChatGPTRow()); p.Children.Add(ChatGPTModelRow()); }
        else p.Children.Add(ModelRow(cur));

        if (cur.Kind == ProviderKind.Codex)
        {
            p.Children.Add(Field("Codex path (blank = find automatically)", Text(cur.BaseUrl, v => _s.SetProvider(_s.Current with { BaseUrl = v.Trim() }))));
            p.Children.Add(Hint("Uses OpenAI's Codex CLI signed in with your ChatGPT account (`codex login`). Slower than signing in directly."));
        }
        else if (cur.Kind != ProviderKind.Chatgpt)
            p.Children.Add(Field("Base URL", Text(cur.BaseUrl, v => _s.SetProvider(_s.Current with { BaseUrl = v.Trim() }))));
        if (cur.Kind == ProviderKind.Openrouter)
            p.Children.Add(Hint("Get a key at openrouter.ai/keys. Fetch models lists every model OpenRouter offers; pick one that supports images and tools."));
        if (cur.Kind.NeedsKey() || cur.Kind == ProviderKind.Custom) p.Children.Add(KeyRow(cur.Kind));
        if (cur.Kind == ProviderKind.Ollama)
            p.Children.Add(Hint("Runs on your PC with no key. Install Ollama and pull a vision model, for example `ollama pull qwen2.5vl`."));

        var test = Ui.Button("Test connection", Test, enabled: !_working);
        var row = Ui.Row(test);
        if (_working) row.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 50, Height = 6, Margin = new Thickness(6, 0, 6, 0) });
        p.Children.Add(row);
        if (_status.Parent is Panel old) old.Children.Remove(_status);
        p.Children.Add(_status);
        _provider.Content = p;
    }

    private static TextBox Text(string value, Action<string> commit)
    {
        var t = new TextBox { Text = value, Padding = new Thickness(3) };
        t.LostFocus += (_, _) => commit(t.Text);
        return t;
    }

    private UIElement ModelRow(ProviderSettings cur)
    {
        var box = new ComboBox { IsEditable = true, Text = cur.Model, ItemsSource = _models, MinWidth = 260 };
        void Commit() { if (box.Text.Trim() != _s.Current.Model) _s.SetProvider(_s.Current with { Model = box.Text.Trim() }); }
        box.LostFocus += (_, _) => Commit();
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is string m) { box.Text = m; Commit(); } };
        var fetch = Ui.Button("Fetch models", FetchModels, "List the models this provider offers", !_working);
        var row = new DockPanel();
        DockPanel.SetDock(fetch, Dock.Right);
        row.Children.Add(fetch);
        row.Children.Add(box);
        return Field("Model", row);
    }

    private UIElement KeyRow(ProviderKind kind)
    {
        bool saved = _s.ApiKey(kind).Length > 0;
        var box = new PasswordBox { Padding = new Thickness(3), ToolTip = saved ? "A key is saved. Paste a new one to replace it." : "Paste your API key" };
        var save = Ui.Button("Save", () =>
        {
            _status.Text = _s.SetApiKey(box.Password, kind)
                ? "Key saved (encrypted for your Windows account)."
                : "Couldn't save the key. Check that your user folder is writable and try again.";
            box.Clear();
            BuildProvider();
        });
        var row = new DockPanel();
        DockPanel.SetDock(save, Dock.Right);
        row.Children.Add(save);
        row.Children.Add(box);
        var f = Field(saved ? "API key (saved; paste to replace)" : "API key", row);
        Ui.AutomationName(box, "API key");
        return f;
    }

    private UIElement ChatGPTRow()
    {
        var account = ChatGPTAccount.Shared;
        var p = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        if (account.IsSignedIn)
        {
            var row = new DockPanel();
            var signOut = Ui.Button("Sign out", async () =>
            {
                await account.SignOutAsync();
                _s.Touch();
                _status.Text = "Signed out.";
                BuildProvider();
            });
            DockPanel.SetDock(signOut, Dock.Right);
            row.Children.Add(signOut);
            row.Children.Add(Ui.Label($"✔ Signed in{(account.Email is { } e ? $" as {e}" : "")}", 12, FontWeights.SemiBold, new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10))));
            p.Children.Add(row);
        }
        else
        {
            var row = Ui.Row(Ui.Button("Sign in with ChatGPT", SignIn, enabled: _signIn is null));
            if (_signIn is not null)
            {
                row.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 50, Height = 6, Margin = new Thickness(6, 0, 6, 0) });
                row.Children.Add(Ui.Button("Cancel", () => _signIn?.Cancel()));
            }
            p.Children.Add(row);
            p.Children.Add(Hint("Opens your browser. Sign in to ChatGPT and allow “Use your ChatGPT plan” for Pinpoint. AI requests then use your plan's limits, not an API key."));
        }
        return p;
    }

    /// <summary>Auto (recommended) or a specific model from the plan.</summary>
    private UIElement ChatGPTModelRow()
    {
        var cur = _s.Current.Model;
        var items = new List<string> { "Auto: best for Pinpoint (recommended)" };
        var ids = new List<string> { ModelPicker.Auto };
        foreach (var m in ModelPicker.Ranked(_models).Concat(_models.Where(x => ModelPicker.Score(x) is null))) { items.Add(m); ids.Add(m); }
        if (!ModelPicker.IsAuto(cur) && !ids.Contains(cur)) { items.Add(cur); ids.Add(cur); }
        var box = new ComboBox { ItemsSource = items, SelectedIndex = Math.Max(0, ids.IndexOf(ModelPicker.IsAuto(cur) ? ModelPicker.Auto : cur)) };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) _s.SetProvider(_s.Current with { Model = ids[box.SelectedIndex] }); };
        var p = new StackPanel();
        p.Children.Add(Field("Model", box));
        if (ModelPicker.IsAuto(cur) && ChatGPTAccount.Shared.IsSignedIn)
        {
            var info = Hint("Checking your plan's models…");
            p.Children.Add(info);
            _ = LoadAutoPicks(info, refresh: false);
        }
        return p;
    }

    private async Task LoadAutoPicks(TextBlock? info, bool refresh)
    {
        try
        {
            var list = await ChatGPTAccount.Shared.CachedModelsAsync(refresh);
            bool changed = !list.SequenceEqual(_models);
            _models = list;
            var best = ModelPicker.Best(list) ?? "none";
            var fast = ModelPicker.Best(list, fast: true) ?? best;
            if (info is not null) info.Text = $"Auto is using {best} for edits and {fast} for quick naming. It re-checks daily, so new models are picked up automatically.";
            // A second pass finds the same list, so this rebuilds at most once.
            if (changed && IsLoaded) BuildProvider();
        }
        catch (LLMException e) { _status.Text = e.Message; }
    }

    private async void SignIn()
    {
        _status.Text = "Waiting for you to finish signing in in your browser…";
        _signIn = new CancellationTokenSource();
        BuildProvider();
        try
        {
            await ChatGPTAccount.Shared.SignInAsync(url => Dispatcher.BeginInvoke(() => OpenUrl(url)), _signIn.Token);
            Activate();
            _status.Text = "Signed in. Loading your models…";
            _s.Touch();
            await LoadAutoPicks(null, refresh: true);
            _status.Text = $"Signed in ✓. {_models.Count} models on your plan.";
        }
        catch (LLMException e) { _status.Text = e.Message; }
        catch (System.Net.Http.HttpRequestException e) { _status.Text = $"Couldn't reach ChatGPT: {e.Message}"; }
        finally
        {
            _signIn?.Dispose();
            _signIn = null;
            _s.Touch();
            if (IsLoaded) BuildProvider();
        }
    }

    private static void OpenUrl(Uri url)
    {
        // Only open the sign-in page itself, never an arbitrary scheme.
        if (url.Scheme != Uri.UriSchemeHttps) return;
        Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
    }

    private async void FetchModels()
    {
        _working = true; _status.Text = ""; BuildProvider();
        var s = _s.Current;
        try
        {
            _models = await s.ListModelsAsync(_s.ApiKey(s.Kind));
            _status.Text = $"Found {_models.Count} models. Open the Model list to pick one.";
        }
        catch (Exception e) when (e is LLMException or System.Net.Http.HttpRequestException or System.Text.Json.JsonException) { _status.Text = e.Message; }
        _working = false;
        BuildProvider();
    }

    private async void Test()
    {
        // Commit any half-typed field first.
        if (Keyboard.FocusedElement is TextBox or ComboBox) _provider.Focus();
        _working = true; _status.Text = ""; BuildProvider();
        try
        {
            var c = _s.MakeClient();
            var r = await c.AskAsync("", "Reply with the single word: ready", maxTokens: 20);
            r = r.Trim();
            _status.Text = $"Connected ✓ ({(r.Length > 30 ? r[..30] : r)})";
        }
        catch (Exception e) when (e is LLMException or System.Net.Http.HttpRequestException) { _status.Text = e.Message; }
        _working = false;
        BuildProvider();
    }

    // MARK: Other sections

    private UIElement CapturingSection()
    {
        var p = new StackPanel();
        var options = CaptureDelay.Options.ToList();
        var delay = new ComboBox { ItemsSource = options.Select(CaptureDelay.Label).ToList(), SelectedIndex = Math.Max(0, options.IndexOf(_s.CaptureDelay)), Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        delay.SelectionChanged += (_, _) => { if (delay.SelectedIndex >= 0) _s.CaptureDelay = options[delay.SelectedIndex]; };
        p.Children.Add(Field("Delay before capture", delay));
        p.Children.Add(Hint("Counts down before the screen is grabbed, so you can open a menu first. For recordings it starts after you pick the area. Esc or a click cancels it."));
        p.Children.Add(Check("Show the pointer in screenshots", _s.ShowPointerInScreenshots, v => _s.ShowPointerInScreenshots = v));
        return p;
    }

    private UIElement RecordingSection()
    {
        var p = new StackPanel();
        p.Children.Add(Check("Show the pointer in recordings", _s.ShowPointerInRecordings, v => _s.ShowPointerInRecordings = v));
        p.Children.Add(Check("Record system audio", _s.RecordSystemAudio, v => _s.RecordSystemAudio = v));
        _mic = Check("Record the microphone", _s.RecordMicrophone, v => _s.RecordMicrophone = v);
        p.Children.Add(_mic);
        p.Children.Add(Hint("Recordings are saved as MP4 files in your library. Stop with the Stop button next to the recording, the taskbar-corner icon, or the record shortcut again."));
        p.Children.Add(_model);
        BuildModel();
        return p;
    }

    /// <summary>The transcript model: what it is, whether it's here, and download or remove.</summary>
    private void BuildModel()
    {
        var info = WhisperModel.Info;
        var p = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        p.Children.Add(Ui.Label("Transcripts for recording handoffs", 12, FontWeights.SemiBold));
        string state = WhisperModel.IsDownloading ? "Downloading…"
            : WhisperModel.IsInstalled ? $"The speech model is on this PC ({info.SizeLabel})."
            : $"Needs a one-time {info.SizeLabel} speech model download from Hugging Face. Recordings and your voice stay on this PC.";
        p.Children.Add(Hint(state));
        var row = Ui.Row();
        if (WhisperModel.IsInstalled)
            row.Children.Add(Ui.Button("Remove model", () =>
            {
                WhisperModel.Remove();
                _s.DeclinedTranscriptModel = true;
            }, "Delete the speech model; handoffs then have key frames only"));
        else
            row.Children.Add(Ui.Button("Download model", async () =>
            {
                var download = WhisperModel.EnsureAsync(this, userAsked: true);
                BuildModel();
                await download;
            },
                                       "Download the speech model for transcripts", enabled: !WhisperModel.IsDownloading));
        p.Children.Add(row);
        _model.Content = p;
    }

    private UIElement AfterCapture()
    {
        var p = new StackPanel();
        p.Children.Add(Check("Copy to clipboard", _s.CopyAfterCapture, v => _s.CopyAfterCapture = v));
        p.Children.Add(Check("Open in editor", _s.OpenEditorAfterCapture, v => _s.OpenEditorAfterCapture = v));
        p.Children.Add(Check("Redact sensitive info before automatic copy (on-device)", _s.AutoRedactOnCapture, v => _s.AutoRedactOnCapture = v));
        var words = new TextBox { Text = _s.CustomRedactTerms, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 44, Padding = new Thickness(3) };
        words.LostFocus += (_, _) => _s.CustomRedactTerms = words.Text;
        p.Children.Add(Field("Always redact these words (comma separated, for example Storewren, Acme Corp)", words));
        p.Children.Add(Hint("Auto-redact covers emails, API keys and tokens, account and ad IDs (Meta act_…, pixel IDs, Stripe, Google Ads and Analytics), phone and card numbers, IP addresses, SSNs, faces, and these words. OCR can miss sensitive details even when it finds a match. Review copied images before sharing. If a copy is blocked, the original stays in your library and opens in the editor."));
        p.Children.Add(Check("Name & tag with AI", _s.AutoNameWithAI, v => _s.AutoNameWithAI = v));
        return p;
    }

    private UIElement NotesSection()
    {
        var p = new StackPanel();
        p.Children.Add(Check("After drawing an arrow or shape, ask “Add more context?”", _s.AskForContext, v => _s.AskForContext = v));
        var sources = new[] { ("auto", "Auto: use my dictation app if it's running"), ("builtin", "Always Pinpoint's built-in dictation") };
        var picker = new ComboBox { ItemsSource = sources.Select(x => x.Item2).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(sources, x => x.Item1 == _s.DictationSource)) };
        picker.SelectionChanged += (_, _) => { if (picker.SelectedIndex >= 0) _s.DictationSource = sources[picker.SelectedIndex].Item1; };
        p.Children.Add(Field("Dictation", picker));
        p.Children.Add(Hint(ExternalDictation.IsRunning()
            ? "A dictation app is running. Use its shortcut to talk; it types straight into the note box."
            : "No dictation app detected, so Pinpoint uses Windows speech recognition. You can also press Win+H in the note box for Windows voice typing."));
        p.Children.Add(Check("Built-in: start listening when the prompt opens (say “yes” and talk, or “no”)", _s.ListenOnPrompt, v => _s.ListenOnPrompt = v));
        p.Children.Add(Hint("Built-in dictation uses Windows speech recognition, which needs Online speech recognition turned on in Windows Settings > Privacy & security > Speech. Press M for the Note pin tool. Notes are numbered on the image and included when you copy for an AI agent."));
        return p;
    }

    private static UIElement Displays()
    {
        var p = new StackPanel();
        var monitors = ScreenCapture.Monitors();
        foreach (var m in monitors)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var size = Ui.Label($"{(int)m.Bounds.Width}×{(int)m.Bounds.Height} px at {Math.Round(m.Scale * 100)}%", 11, color: Ui.Muted, wrap: false);
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            row.Children.Add(Ui.Label(m.Name, 12, wrap: false));
            p.Children.Add(row);
        }
        p.Children.Add(Hint(monitors.Count > 1
            ? $"{monitors.Count} displays detected. Ctrl+Shift+1 shows the picker on every display; Ctrl+Shift+4 captures them all as one image."
            : "1 display detected."));
        return p;
    }

    private static UIElement Shortcuts()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        (string, string)[] rows =
        [
            ("Capture area or window", "Ctrl+Shift+1"), ("Capture window", "Ctrl+Shift+2"),
            ("Capture full screen (display under the mouse)", "Ctrl+Shift+3"), ("Capture all screens", "Ctrl+Shift+4"),
            ("Scrolling capture (press again to finish)", "Ctrl+Shift+5"),
            ("Record area or window (press again to stop)", "Ctrl+Shift+6"), ("Record full screen (press again to stop)", "Ctrl+Shift+7"),
            ("Open library", "Ctrl+Shift+L"),
        ];
        for (int i = 0; i < rows.Length; i++)
        {
            g.RowDefinitions.Add(new RowDefinition());
            var a = Ui.Label(rows[i].Item1, 12);
            var b = Ui.Label(rows[i].Item2, 12, FontWeights.SemiBold, wrap: false);
            Grid.SetRow(a, i); Grid.SetRow(b, i); Grid.SetColumn(b, 1);
            g.Children.Add(a); g.Children.Add(b);
        }
        return g;
    }

    private UIElement WindowsSection()
    {
        var p = new StackPanel();
        bool installed = WindowsIntegration.ExePath is not null;
        var startup = Check("Open Pinpoint when you sign in to Windows", WindowsIntegration.StartWithWindows, _ => { });
        startup.IsEnabled = installed;
        startup.Click += (_, _) =>
        {
            if (!WindowsIntegration.SetStartWithWindows(startup.IsChecked == true))
                startup.IsChecked = WindowsIntegration.StartWithWindows;
        };
        p.Children.Add(startup);
        p.Children.Add(Check("Add Pinpoint to the Start menu", _s.StartMenuShortcut, v => _s.StartMenuShortcut = v));
        p.Children.Add(Check("Check for updates once a day", _s.CheckForUpdates, v => _s.CheckForUpdates = v));
        p.Children.Add(Hint("The update check only asks GitHub for the latest version number. Pinpoint never downloads or installs anything; it shows a notice with a link to the download page."));
        if (!installed) p.Children.Add(Hint("Startup and Start menu options work when Pinpoint runs from Pinpoint.exe."));
        return p;
    }

    private static UIElement LibrarySection()
    {
        var root = AppController.Shared?.Library.Root ?? LibraryStore.DefaultRoot;
        var open = Ui.Button("Open", () => AppController.Shared?.OpenLibraryFolder());
        var row = new DockPanel();
        DockPanel.SetDock(open, Dock.Right);
        row.Children.Add(open);
        row.Children.Add(new TextBox { Text = root, IsReadOnly = true, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center });
        return Field("Folder", row);
    }
}
