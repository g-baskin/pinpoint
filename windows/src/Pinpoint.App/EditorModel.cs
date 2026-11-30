using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Pinpoint.Core;

namespace Pinpoint.App;

internal enum Tool { Select, Arrow, Line, Rectangle, Ellipse, Text, Callout, Highlight, Step, Note, Blur, Redact, Crop }

internal static class ToolInfo
{
    public static char Key(this Tool t) => t switch
    {
        Tool.Select => 'V', Tool.Arrow => 'A', Tool.Line => 'L', Tool.Rectangle => 'R', Tool.Ellipse => 'E', Tool.Text => 'T',
        Tool.Callout => 'O', Tool.Highlight => 'H', Tool.Step => 'N', Tool.Blur => 'B', Tool.Redact => 'X', Tool.Crop => 'C', _ => 'M',
    };

    public static string Symbol(this Tool t) => t switch
    {
        Tool.Select => "↖", Tool.Arrow => "↗", Tool.Line => "╱", Tool.Rectangle => "▭", Tool.Ellipse => "◯", Tool.Text => "T",
        Tool.Callout => "🗨", Tool.Highlight => "▬", Tool.Step => "①", Tool.Note => "📝", Tool.Blur => "▒", Tool.Redact => "■", _ => "⛶",
    };

    public static string Title(this Tool t) => (t == Tool.Note ? "Note pin" : t.ToString()) + $" ({t.Key()})";

    public static AnnotationKind? Kind(this Tool t) => RawEnum<AnnotationKind>.Parse(t.ToString().ToLowerInvariant());
}

internal enum LogRole { User, Assistant, Tool, Error }

internal sealed record LogEntry(LogRole Role, string Text);

internal abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>One open capture: markup, undo history, style and the AI assistant. UI thread only.</summary>
internal sealed class EditorModel : Observable
{
    public PixelImage Base { get; }
    public BitmapSource BaseBitmap { get; }
    public BitmapSource? Pixelated { get; }
    public LibraryStore Library { get; }
    public SizeD ImageSize => Base.Size;

    public CaptureMeta Meta { get; private set; }
    public List<Annotation> Annotations { get; private set; }
    public RectD? Crop { get; private set; }
    public ObservableCollection<LogEntry> Log { get; } = [];

    /// <summary>Raised whenever anything drawn changes, so the canvas repaints.</summary>
    public event Action? Changed;

    private Tool _tool = Tool.Arrow;
    private Rgba _color = Rgba.Red;
    private double _lineWidth, _fontSize;
    private Rgba? _fillColor;
    private bool _shadow = true;
    private Guid? _selectedId;
    private Analysis? _analysis;
    private bool _busy, _dirty;
    private readonly Stack<(List<Annotation>, RectD?)> _undo = new(), _redo = new();
    private CancellationTokenSource? _aiCts;

    public EditorModel(CaptureMeta meta, PixelImage image, LibraryStore library)
    {
        Meta = meta.DeepCopy();
        Base = image;
        BaseBitmap = Bitmaps.ToBitmapSource(image);
        Pixelated = Bitmaps.ToBitmapSource(image.Pixelated());
        Library = library;
        Annotations = [.. meta.Annotations];
        Crop = meta.Crop;
        _lineWidth = Annotation.DefaultLineWidth(ImageSize);
        _fontSize = Annotation.DefaultFontSize(ImageSize);
        StartAnalysis();
    }

    public Tool Tool { get => _tool; set { if (Set(ref _tool, value)) Changed?.Invoke(); } }
    public Rgba Color { get => _color; set => Set(ref _color, value); }
    public double LineWidth { get => _lineWidth; set => Set(ref _lineWidth, value); }
    public double FontSize { get => _fontSize; set => Set(ref _fontSize, value); }
    public Rgba? FillColor { get => _fillColor; set => Set(ref _fillColor, value); }
    public bool Shadow { get => _shadow; set => Set(ref _shadow, value); }
    public Analysis? Analysis { get => _analysis; private set => Set(ref _analysis, value); }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public bool Dirty { get => _dirty; private set => Set(ref _dirty, value); }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Selecting an item loads its style into the Properties panel.</summary>
    public Guid? SelectedId
    {
        get => _selectedId;
        set
        {
            if (_selectedId == value) return;
            _selectedId = value;
            if (Selected is { } a)
            {
                Color = a.Color; FillColor = a.FillColor; Shadow = a.HasShadow; FontSize = a.FontSize;
                if (a.LineWidth > 0) LineWidth = a.LineWidth;
            }
            Raise();
            Raise(nameof(Selected));
            Changed?.Invoke();
        }
    }

    public Annotation? Selected => _selectedId is { } id ? Annotations.FirstOrDefault(a => a.Id == id) : null;

    private void Notify()
    {
        Raise(nameof(CanUndo)); Raise(nameof(CanRedo)); Raise(nameof(Crop)); Raise(nameof(Annotations)); Raise(nameof(Selected));
        Changed?.Invoke();
    }

    public void Checkpoint()
    {
        _undo.Push(([.. Annotations], Crop));
        if (_undo.Count > 200)
        {
            var keep = _undo.Take(200).Reverse().ToList();
            _undo.Clear();
            foreach (var s in keep) _undo.Push(s);
        }
        _redo.Clear();
        Dirty = true;
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Push(([.. Annotations], Crop));
        (Annotations, Crop) = _undo.Pop();
        _selectedId = null; Dirty = true; Notify();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Push(([.. Annotations], Crop));
        (Annotations, Crop) = _redo.Pop();
        _selectedId = null; Dirty = true; Notify();
    }

    /// <summary>Replaces one item (after a move or resize) as an undoable step.</summary>
    public void Replace(Annotation updated)
    {
        int i = Annotations.FindIndex(a => a.Id == updated.Id);
        if (i < 0 || Annotations[i] == updated) return;
        Checkpoint();
        Annotations[i] = updated;
        Notify();
    }

    public void SetCrop(RectD? crop)
    {
        if (Crop == crop) return;
        Checkpoint();
        Crop = crop;
        Notify();
    }

    public void Add(Annotation a)
    {
        Checkpoint();
        Annotations.Add(a);
        _selectedId = a.Id;
        Raise(nameof(SelectedId));
        Notify();
    }

    public void Remove(Guid id)
    {
        if (!Annotations.Any(a => a.Id == id)) return;
        Checkpoint();
        Annotations.RemoveAll(a => a.Id == id);
        if (_selectedId == id) { _selectedId = null; Raise(nameof(SelectedId)); }
        Notify();
    }

    public void DeleteSelected() { if (_selectedId is { } id) Remove(id); }

    public void SetNote(Guid id, string text)
    {
        int i = Annotations.FindIndex(a => a.Id == id);
        if (i < 0) return;
        var t = text.Trim();
        string? n = t.Length == 0 ? null : t;
        if (Annotations[i].Note == n) return;
        Checkpoint();
        Annotations[i] = Annotations[i] with { Note = n };
        Notify();
    }

    public void SetText(Guid id, string text)
    {
        int i = Annotations.FindIndex(a => a.Id == id);
        if (i < 0) return;
        var a = Annotations[i];
        if (text.Length == 0 && a.Kind is AnnotationKind.Text or AnnotationKind.Callout) { Remove(id); return; }
        if (a.Text == text) return;
        Checkpoint();
        Annotations[i] = a with { Text = text };
        Notify();
    }

    /// <summary>Applies the current style to the selected item too.</summary>
    public void StyleChanged()
    {
        if (Selected is not { } old) return;
        var a = old with { };
        if (a.Kind != AnnotationKind.Blur) a.Color = Color;
        if (a.Kind is not (AnnotationKind.Redact or AnnotationKind.Blur or AnnotationKind.Highlight)) a.LineWidth = LineWidth;
        if (a.Kind.SupportsFill()) a.FillColor = FillColor;
        a.Shadow = Shadow;
        if (a.Kind is AnnotationKind.Text or AnnotationKind.Callout or AnnotationKind.Step) a.FontSize = FontSize;
        Replace(a);
    }

    public void Apply(QuickStyle s)
    {
        Color = s.Color;
        FillColor = s.Fill;
        Shadow = s.Shadow;
        LineWidth = Annotation.DefaultLineWidth(ImageSize) * s.WidthScale;
        if (s.FontScale is { } f) FontSize = Annotation.DefaultFontSize(ImageSize) * f;
        StyleChanged();
    }

    public void BringToFront() => Reorder(toFront: true);
    public void SendToBack() => Reorder(toFront: false);

    private void Reorder(bool toFront)
    {
        int i = Annotations.FindIndex(a => a.Id == _selectedId);
        if (i < 0) return;
        Checkpoint();
        var a = Annotations[i];
        Annotations.RemoveAt(i);
        if (toFront) Annotations.Add(a); else Annotations.Insert(0, a);
        Notify();
    }

    public void DuplicateSelected()
    {
        if (Selected is not { } a) return;
        Add(a.OffsetBy(20, 20) with { Id = Guid.NewGuid() });
    }

    public void Nudge(double dx, double dy)
    {
        if (Selected is { } a) Replace(a.OffsetBy(dx, dy));
    }

    private int NextStep => (Annotations.Where(a => a.Kind == AnnotationKind.Step)
        .Select(a => int.TryParse(a.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : (int?)null).Max() ?? 0) + 1;

    public Annotation NewAnnotation(AnnotationKind kind, PointD p) =>
        new(kind, p, p, kind == AnnotationKind.Redact ? Rgba.Black : kind == AnnotationKind.Note ? Rgba.Orange : Color, LineWidth,
            kind == AnnotationKind.Step ? NextStep.ToString(CultureInfo.InvariantCulture) : null, FontSize,
            kind.SupportsFill() ? FillColor : null, Shadow);

    // MARK: Output

    public PixelImage Flattened() => AnnotationRenderer.Flatten(BaseBitmap, Annotations, Crop, Pixelated);

    /// <summary>Copies one picture with everything on it, plus a Notes panel underneath when there are notes.</summary>
    public void CopyImage(bool includeNotesPanel = true)
    {
        var flat = Flattened();
        var img = includeNotesPanel ? AnnotationRenderer.WithNotesPanel(flat, Annotations) : flat;
        try { Bitmaps.CopyToClipboard(img); }
        catch (System.Runtime.InteropServices.COMException e) { Fail($"Couldn't copy: another app is using the clipboard ({e.Message})."); return; }
        bool hasNotes = Notes.Numbers(Annotations).Count > 0;
        Info(includeNotesPanel && hasNotes ? "Copied the image with your markup and notes panel. Paste it anywhere." : "Copied the image with your markup.");
    }

    public void SetName(string name)
    {
        if (Meta.Name == name) return;
        Meta.Name = name;
        Dirty = true;
        Raise(nameof(Meta));
    }

    public void SetTags(string commaSeparated)
    {
        var tags = commaSeparated.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(t => t.ToLowerInvariant()).ToList();
        if (tags.SequenceEqual(Meta.Tags)) return;
        Meta.Tags = tags;
        Dirty = true;
        Raise(nameof(Meta));
    }

    public bool Save()
    {
        Meta.Annotations = [.. Annotations];
        Meta.Crop = Crop;
        try
        {
            Library.Save(Meta, Flattened());
            Dirty = false;
            AppController.RaiseLibraryChanged();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Fail($"Save failed: {e.Message}");
            return false;
        }
    }

    public void Export()
    {
        var dlg = new SaveFileDialog
        {
            FileName = SafeFileName(Meta.Name) + ".png",
            Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg)|*.jpg",
            AddExtension = true,
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var img = Flattened();
            if (Path.GetExtension(dlg.FileName).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(dlg.FileName).Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            {
                var enc = new JpegBitmapEncoder { QualityLevel = 90 };
                enc.Frames.Add(BitmapFrame.Create(Bitmaps.ToBitmapSource(img)));
                using var ms = new MemoryStream();
                enc.Save(ms);
                AtomicFile.WriteAllBytes(dlg.FileName, ms.ToArray());
            }
            else ImageFiles.Write(img, dlg.FileName);
            Info($"Exported to {Path.GetFileName(dlg.FileName)}.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail($"Export failed: {e.Message}"); }
    }

    internal static string SafeFileName(string s)
    {
        var bad = new HashSet<char>(Path.GetInvalidFileNameChars().Concat("/:\\?%*|\"<>"));
        var t = new string(s.Select(c => bad.Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');
        if (t.Length > 60) t = t[..60];
        return t.Length == 0 ? "Capture" : t;
    }

    // MARK: Handoff

    public string HandoffMarkdown => Handoff.Markdown(Meta, Annotations, Library.RenderedPath(Meta.Id), Analysis?.Lines ?? []);

    /// <summary>Saves, then copies text for a coding agent or teammate (with the saved image's path).</summary>
    public void CopyHandoff()
    {
        if (!Save()) return;
        Bitmaps.CopyText(HandoffMarkdown);
        Info("Copied the handoff (notes + image path). Paste it into your coding agent or a message.");
    }

    /// <summary>Saves, then copies the marked-up image's path so a coding CLI in the terminal can open it.</summary>
    public void CopyFilePath()
    {
        if (!Save()) return;
        Bitmaps.CopyText(Library.BestPath(Meta.Id));
        Info("Copied the image's file path. Paste it into your coding CLI so it can open the image.");
    }

    public void ExportHandoff()
    {
        if (!Save()) return;
        var dlg = new OpenFolderDialog { Title = "Choose where to save the handoff folder (image + notes.md)" };
        if (dlg.ShowDialog() != true) return;
        var folder = Path.Combine(dlg.FolderName, $"{SafeFileName(Meta.Name)} handoff");
        try
        {
            Directory.CreateDirectory(folder);
            var img = Flattened();
            ImageFiles.Write(img, Path.Combine(folder, "screenshot.png"));
            ImageFiles.Write(AnnotationRenderer.WithNotesPanel(img, Annotations), Path.Combine(folder, "screenshot-with-notes.png"));
            var md = Handoff.Markdown(Meta, Annotations, "screenshot.png", Analysis?.Lines ?? []) + "\n![screenshot](screenshot.png)\n";
            AtomicFile.WriteAllText(Path.Combine(folder, "notes.md"), md);
            AppController.RevealInExplorer(Path.Combine(folder, "notes.md"));
            Info($"Exported the handoff to {Path.GetFileName(folder)}.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail($"Export failed: {e.Message}"); }
    }

    // MARK: On-device analysis

    private void StartAnalysis()
    {
        var img = Base;
        var terms = AppSettings.Shared.RedactTerms;
        var vision = AppController.Shared?.Vision ?? new WindowsVision();
        Task.Run(() =>
        {
            try { return Pinpoint.Core.Analyzer.Analyze(vision, img, customTerms: terms); }
            catch (Exception e) { PinpointLog.Capture.Error($"analysis failed: {e.Message}"); return Pinpoint.Core.Analysis.Empty; }
        }).ContinueWith(t =>
        {
            Analysis = t.Result;
            if (Meta.OcrText.Length == 0 && t.Result.Lines.Count > 0)
            {
                Meta.OcrText = t.Result.FullText;
                try { Library.WriteMeta(Meta); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { PinpointLog.Storage.Error($"couldn't save recognised text: {e.Message}"); }
            }
            AnalysisReady?.Invoke();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public event Action? AnalysisReady;

    public void AutoRedact(AnnotationKind style)
    {
        if (Analysis is not { } a) { Info("Still scanning the image. Try again in a second."); return; }
        if (a.Sensitive.Count == 0) { Info("No sensitive info found on-device. Ask the assistant if you can see something it missed."); return; }
        Checkpoint();
        Annotations.AddRange(Pinpoint.Core.Analyzer.Redactions(a.Sensitive, style, ImageSize));
        Notify();
        var counts = a.Sensitive.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key.Label().ToLowerInvariant()}").Order(StringComparer.Ordinal);
        Info("Covered " + string.Join(", ", counts) + ".");
    }

    public void ExtractText()
    {
        if (Analysis is not { } a) { Info("Still scanning the image. Try again in a second."); return; }
        if (a.FullText.Length == 0) { Info("No text found."); return; }
        Bitmaps.CopyText(a.FullText);
        Log.Add(new LogEntry(LogRole.Assistant, $"Copied {a.Lines.Count} lines of text:\n\n{a.FullText}"));
    }

    // MARK: AI

    private ILLMClient? Client()
    {
        try { return AppSettings.Shared.MakeClient(); }
        catch (LLMException e) { Fail(e.Message); return null; }
    }

    public void Summarize()
    {
        if (Client() is not { } c) return;
        RunAI("Summarise this capture", async ct =>
        {
            var flat = Flattened();
            var s = await new Assistants(c).SummarizeAsync(flat, Analysis?.FullText ?? Meta.OcrText, ct);
            Meta.Summary = s;
            Save();
            Log.Add(new LogEntry(LogRole.Assistant, s));
        });
    }

    public void NameAndTag()
    {
        if (Client() is not { } c) return;
        RunAI("Name and tag this capture", async ct =>
        {
            var (name, tags) = await new Assistants(c).NameAndTagsAsync(Base, Analysis?.FullText ?? "", Meta.SourceApp, ct);
            Meta.Name = name; Meta.Tags = tags; Meta.AiNamed = true;
            Raise(nameof(Meta));
            Save();
            Log.Add(new LogEntry(LogRole.Assistant, $"Named “{name}”. Tags: {string.Join(", ", tags)}"));
        });
    }

    public void RunAgent(string instruction)
    {
        var text = instruction.Trim();
        if (text.Length == 0 || Client() is not { } c) return;
        RunAI(text, async ct =>
        {
            var analysis = Analysis;
            if (analysis is null)
            {
                var img = Base;
                var terms = AppSettings.Shared.RedactTerms;
                var vision = AppController.Shared?.Vision ?? new WindowsVision();
                analysis = await Task.Run(() => Pinpoint.Core.Analyzer.Analyze(vision, img, customTerms: terms), ct);
                Analysis = analysis;
            }
            var snapshot = Annotations.ToList();
            var state = new AgentState([.. snapshot], Crop, Meta.Name, [.. Meta.Tags], ImageSize);
            var dispatcher = Application.Current.Dispatcher;
            var result = await Task.Run(() => new EditAgent(c).RunAsync(text, Base, analysis, state, Color,
                e => dispatcher.BeginInvoke(() => Log.Add(new LogEntry(LogRole.Tool, e))), ct), ct);
            // Keep anything the user drew or changed while the agent was working.
            var userEdits = Annotations.Where(a => !snapshot.Contains(a) && !result.State.Annotations.Any(r => r.Id == a.Id)).ToList();
            var merged = result.State.Annotations.Concat(userEdits).ToList();
            if (!merged.SequenceEqual(Annotations) || result.State.Crop != Crop)
            {
                Checkpoint();
                Annotations = merged;
                Crop = result.State.Crop;
                Notify();
            }
            if (result.State.Name != Meta.Name || !result.State.Tags.SequenceEqual(Meta.Tags))
            {
                Meta.Name = result.State.Name; Meta.Tags = [.. result.State.Tags];
                Dirty = true;
                Raise(nameof(Meta));
            }
            Log.Add(new LogEntry(LogRole.Assistant, result.Reply));
        });
    }

    public void CancelAI()
    {
        _aiCts?.Cancel();
        Info("Stopped.");
    }

    private async void RunAI(string label, Func<CancellationToken, Task> body)
    {
        if (Busy) return;
        Log.Add(new LogEntry(LogRole.User, label));
        Busy = true;
        _aiCts = new CancellationTokenSource();
        try { await body(_aiCts.Token); }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (e is not (LLMException or System.Net.Http.HttpRequestException or IOException)) PinpointLog.Ai.Error($"assistant failed: {e}");
            Fail(e.Message);
        }
        finally
        {
            Busy = false;
            _aiCts.Dispose();
            _aiCts = null;
        }
    }

    public void Info(string s) => Log.Add(new LogEntry(LogRole.Assistant, s));
    public void Fail(string s) => Log.Add(new LogEntry(LogRole.Error, s));
}
