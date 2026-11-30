using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>The capture library as the UI sees it: search, ordered selection (the step order for guides), bulk actions.</summary>
internal sealed class LibraryModel : Observable
{
    public LibraryStore Store { get; }
    private List<CaptureMeta> _all = [];
    private string _query = "", _status = "";
    private bool _busy;
    private int _preparing;
    private readonly Dictionary<Guid, BitmapImage?> _thumbs = [];

    public LibraryModel(LibraryStore store)
    {
        Store = store;
        AppController.LibraryChanged += () => { _thumbs.Clear(); Reload(); };
        Reload();
    }

    public List<CaptureMeta> All { get => _all; private set { _all = value; Raise(); Raise(nameof(Filtered)); } }
    public List<Guid> Selection { get; } = [];
    public string Query { get => _query; set { if (Set(ref _query, value)) Raise(nameof(Filtered)); } }
    public string Status { get => _status; set => Set(ref _status, value); }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    // Handoffs being prepared; separate from Busy so Auto-name and Make Guide stay usable meanwhile.
    public int Preparing { get => _preparing; private set => Set(ref _preparing, value); }
    public List<CaptureMeta> Filtered => LibraryStore.Search(_all, _query);

    private int _generation;

    public async void Reload()
    {
        int gen = ++_generation;
        List<CaptureMeta> metas;
        try { metas = await Task.Run(Store.LoadAll); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Couldn't read the library: {e.Message}";
            return;
        }
        // A newer reload started meanwhile; its result wins.
        if (gen != _generation) return;
        Selection.RemoveAll(id => !metas.Any(m => m.Id == id));
        All = metas;
    }

    public BitmapImage? Thumb(Guid id)
    {
        if (_thumbs.TryGetValue(id, out var t)) return t;
        BitmapImage? img = null;
        var path = Store.ThumbPath(id);
        if (File.Exists(path))
        {
            try
            {
                img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                img.UriSource = new Uri(path);
                img.EndInit();
                img.Freeze();
            }
            catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException) { img = null; }
        }
        _thumbs[id] = img;
        return img;
    }

    public void Toggle(Guid id, bool extend)
    {
        if (extend) { if (!Selection.Remove(id)) Selection.Add(id); }
        else
        {
            bool only = Selection.Count == 1 && Selection[0] == id;
            Selection.Clear();
            if (!only) Selection.Add(id);
        }
        Raise(nameof(Selection));
    }

    public void Copy(Guid id)
    {
        if (Store.BestImage(id) is not { } img) { Status = "Couldn't read that capture."; return; }
        try { Bitmaps.CopyToClipboard(img); Status = "Copied."; }
        catch (System.Runtime.InteropServices.COMException) { Status = "Another app is using the clipboard. Try again."; }
    }

    /// <summary>Copies the file path (the video for recordings) as text, for pasting into a coding CLI in the terminal.</summary>
    public void CopyPath(Guid id)
    {
        Bitmaps.CopyText(Store.SharePath(id));
        Status = "Copied the file path.";
    }

    /// <summary>Copies the recording's handoff.md (frames by absolute path, plus the transcript) for pasting into a coding agent.</summary>
    public async void CopyForAgent(Guid id)
    {
        var builder = RecordingHandoffBuilder.Shared;
        if (builder.IsBuilding(id) || !File.Exists(Store.HandoffMarkdownPath(id))) Status = "Preparing handoff…";
        Preparing++;
        try
        {
            var path = await builder.MarkdownPath(id, Store);
            Bitmaps.CopyText(await File.ReadAllTextAsync(path));
            Status = "Copied the handoff. Paste it into your coding agent.";
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Status = $"Couldn't prepare the handoff: {e.Message}";
        }
        finally { Preparing--; }
    }

    /// <summary>Writes a self-contained copy next to where the user picks: frames/, transcript.json, the video and a handoff.md with relative paths.</summary>
    public async void ExportHandoff(Guid id, System.Windows.Window? owner)
    {
        if (Store.Meta(id) is not { } meta) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose where to save the handoff folder" };
        if (dlg.ShowDialog(owner) != true) return;
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(meta.Name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        if (safe.Length > 60) safe = safe[..60].Trim();
        var dest = Path.Combine(dlg.FolderName, $"{(safe.Length == 0 ? "Recording" : safe)} handoff");
        if (Directory.Exists(dest) || File.Exists(dest))
        {
            var answer = System.Windows.MessageBox.Show($"“{Path.GetFileName(dest)}” already exists there. Move it to the Recycle Bin and export again?",
                                                        "Export Handoff Folder", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
            if (answer != System.Windows.MessageBoxResult.Yes) return;
            try { RecycleBin.Send(dest, Path.Combine(Store.Root, ".trash")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = $"Couldn't replace the old folder: {e.Message}"; return; }
        }
        Status = "Preparing handoff…";
        Preparing++;
        try
        {
            var md = await RecordingHandoffBuilder.Shared.Export(id, Store, dest);
            AppController.RevealInExplorer(md);
            Status = $"Exported the handoff: {Path.GetFileName(dest)}";
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Status = $"Couldn't export the handoff: {e.Message}";
        }
        finally { Preparing--; }
    }

    public void Delete(IReadOnlyList<Guid> ids)
    {
        var failed = new List<string>();
        foreach (var id in ids.ToList())
        {
            try { Store.Delete(id); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add(e.Message); }
        }
        Selection.RemoveAll(ids.Contains);
        int moved = ids.Count - failed.Count;
        Status = failed.Count == 0 ? $"Moved {moved} to the Recycle Bin." : $"Moved {moved} to the Recycle Bin; {failed.Count} couldn't be moved: {failed[0]}";
        AppController.RaiseLibraryChanged();
    }

    /// <summary>AI name and tags for the selected captures (or all un-named ones).</summary>
    public async void AutoTag()
    {
        var targets = Selection.Count == 0 ? _all.Where(m => !m.AiNamed).Select(m => m.Id).ToList() : [.. Selection];
        if (targets.Count == 0) { Status = "Everything is already named."; return; }
        ILLMClient client;
        try { client = AppSettings.Shared.MakeClient(fast: true); }
        catch (LLMException e) { Status = e.Message; return; }
        Busy = true;
        int done = 0;
        string? lastError = null;
        foreach (var id in targets)
        {
            if (Store.Meta(id) is not { } m || Store.Original(id) is not { } img) continue;
            Status = $"Naming {done + 1} of {targets.Count}…";
            try
            {
                var (name, tags) = await new Assistants(client).NameAndTagsAsync(img, m.OcrText, m.SourceApp);
                // Re-read so markup saved while the AI was working isn't overwritten.
                if (Store.Meta(id) is not { } fresh) continue;
                fresh.Name = name; fresh.Tags = tags; fresh.AiNamed = true;
                Store.WriteMeta(fresh);
                if (AppController.Shared?.Workspace.Editor is { } ed && ed.Meta.Id == id) { ed.SetName(name); ed.SetTags(string.Join(", ", tags)); }
                done++;
            }
            catch (Exception e) when (e is LLMException or IOException or System.Net.Http.HttpRequestException) { lastError = e.Message; }
        }
        Busy = false;
        Status = $"Named {done} of {targets.Count}." + (lastError is null ? "" : $" Last error: {lastError}");
        AppController.RaiseLibraryChanged();
    }

    public async void MakeGuide()
    {
        var ids = Selection.ToList();
        if (ids.Count == 0) { Status = "Select captures in step order first (Ctrl+click)."; return; }
        var steps = ids.Select(id => Store.Meta(id) is { } m && Store.BestImage(id) is { } img ? new GuideStep(img, m.Name, m.OcrText) : null)
                       .OfType<GuideStep>().ToList();
        var title = steps.Count > 0 ? $"How to: {steps[0].Name}" : "Guide";
        var parent = Path.Combine(Store.Root, "Guides");
        Busy = true;
        Status = "Writing guide…";
        string md;
        if (AppSettings.Shared.IsAIConfigured)
        {
            try { md = await new Assistants(AppSettings.Shared.MakeClient()).WriteGuideAsync(steps, null); }
            catch (Exception e) when (e is LLMException or System.Net.Http.HttpRequestException)
            {
                Status = $"AI failed ({e.Message}); made a basic guide.";
                md = GuideBuilder.FallbackMarkdown(steps, title);
            }
        }
        else md = GuideBuilder.FallbackMarkdown(steps, title);
        var guideTitle = md.Split('\n').FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal))?[2..].Trim() ?? title;
        try
        {
            var folder = await Task.Run(() => GuideBuilder.Write(md, steps, guideTitle, parent));
            Process.Start(new ProcessStartInfo(Path.Combine(folder, "guide.html")) { UseShellExecute = true });
            AppController.RevealInExplorer(Path.Combine(folder, "guide.md"));
            Status = $"Guide saved: {Path.GetFileName(folder)}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Status = $"Couldn't write guide: {e.Message}";
        }
        Busy = false;
    }
}

/// <summary>The single Pinpoint window's state: one open capture at a time, plus the library.</summary>
internal sealed class Workspace : Observable
{
    public enum Mode { Editor, Library }

    public LibraryStore Store { get; }
    public LibraryModel Library { get; }
    private EditorModel? _editor;
    private Mode _mode = Mode.Editor;
    private int _sidebarTab;

    public Workspace(LibraryStore store)
    {
        Store = store;
        Library = new LibraryModel(store);
        AppController.LibraryChanged += CloseIfDeleted;
    }

    public EditorModel? Editor { get => _editor; private set => Set(ref _editor, value); }
    public Mode CurrentMode { get => _mode; set => Set(ref _mode, value); }
    /// <summary>0 = Properties, 1 = Assistant.</summary>
    public int SidebarTab { get => _sidebarTab; set => Set(ref _sidebarTab, value); }

    public EditorModel Open(CaptureMeta meta, PixelImage image)
    {
        if (Editor?.Meta.Id == meta.Id) { CurrentMode = Mode.Editor; return Editor; }
        SaveCurrent();
        Editor = new EditorModel(meta, image, Store);
        CurrentMode = Mode.Editor;
        return Editor;
    }

    public void Open(Guid id)
    {
        if (Store.Meta(id) is { IsRecording: true })
        {
            // Recordings play in the default video player; markup is for screenshots.
            if (Store.VideoPath(id) is { } video) AppController.OpenInDefaultApp(video);
            else { Library.Status = "Couldn't play that recording: its video is missing."; CurrentMode = Mode.Library; }
            return;
        }
        if (Store.Meta(id) is { } meta && Store.Original(id) is { } img) Open(meta, img);
        else { Library.Status = "Couldn't open that capture: its files are missing or unreadable."; CurrentMode = Mode.Library; }
    }

    public void SaveCurrent()
    {
        if (Editor is not { } e) return;
        // Commit a half-typed name, tag or note (they save when their box loses focus).
        System.Windows.Input.Keyboard.ClearFocus();
        if (e.Dirty || !e.Meta.Annotations.SequenceEqual(e.Annotations) || e.Meta.Crop != e.Crop) e.Save();
        else
        {
            try { Store.WriteMeta(e.Meta); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppController.ShowError("Couldn't save the capture", ex.Message); }
        }
    }

    /// <summary>Called when the open capture is deleted from the library.</summary>
    public void CloseIfDeleted()
    {
        if (Editor is { } e && Store.Meta(e.Meta.Id) is null) Editor = null;
    }
}
