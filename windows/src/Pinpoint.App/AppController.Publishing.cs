using System.IO;
using System.Windows;
using Pinpoint.Core;

namespace Pinpoint.App;

internal sealed partial class AppController
{
    private bool _importingImages;

    private async Task<(CaptureMeta Meta, bool Review, bool Copied)> PublishStill(PixelImage image, string name, string? app,
        bool protect, bool copy, IReadOnlyList<string> terms)
    {
        var (meta, publication, saveFailed) = await Task.Run(() =>
        {
            var publication = StillCapturePublication.Prepare(image, protect, copy, terms,
                (pixels, words) => Analyzer.AnalyzeForPublication(Vision, pixels, words), StillCapturePublication.Flatten);
            var original = Library.Create(image, name, app);
            if (protect && publication.Image is { } rendered)
            {
                var marked = original with { Annotations = [.. publication.Annotations] };
                try { Library.Save(marked, rendered); return (marked, publication, false); }
                catch (Exception) { PinpointLog.Storage.Error("Couldn't save automatic redactions"); }
                return (original, publication, true);
            }
            return (original, publication, false);
        });
        bool copied = false;
        if (!saveFailed)
        {
            try { copied = publication.Copy(Bitmaps.CopyToClipboard); }
            catch (Exception) { PinpointLog.Capture.Error("Couldn't write capture to clipboard"); }
        }
        LibraryChanged?.Invoke();
        PostProcess(meta, image, publication);
        return (meta, saveFailed || publication.NeedsReview(copied), copied);
    }

    private void NotifyRedactionReview(Guid id, bool copyRequested) =>
        Notify(copyRequested ? "Capture not copied" : "Image needs redaction review",
            "The original was kept in your library. Review the image in the editor before sharing.",
            () => { Workspace.Open(id); ShowMain(); });

    /// <summary>Background: OCR for search and an offline name, then the optional AI name and tags.</summary>
    private void PostProcess(CaptureMeta meta, PixelImage image, StillCapturePublication publication)
    {
        var settings = AppSettings.Shared;
        ILLMClient? client = null;
        if (!publication.IsProtected && settings.AutoNameWithAI && settings.IsAIConfigured)
        {
            try { client = settings.MakeClient(fast: true); }
            catch (LLMException e) { PinpointLog.Ai.Error($"AI naming unavailable: {e.Message}"); }
        }
        var originalName = meta.Name;
        _ = Task.Run(async () =>
        {
            var m = meta.DeepCopy();
            Analysis analysis;
            try { analysis = Analyzer.Analyze(Vision, image, faces: false); }
            catch (Exception e) { PinpointLog.Capture.Error($"OCR failed: {e.Message}"); analysis = Analysis.Empty; }
            m.OcrText = analysis.FullText;
            m.Name = Analyzer.SuggestedName(analysis.Lines, meta.SourceApp);
            if (meta.IsRecording)
            {
                var fallback = Analyzer.SuggestedName([], meta.SourceApp);
                m.Name = m.Name == fallback ? meta.Name : $"Recording: {m.Name}";
            }
            if (client is not null)
            {
                try
                {
                    await publication.NameWithAIAsync(async allowedImage =>
                    {
                        var (n, tags) = await new Assistants(client).NameAndTagsAsync(allowedImage, m.OcrText, m.SourceApp);
                        m.Name = n; m.Tags = tags; m.AiNamed = true;
                    });
                }
                catch (Exception e) when (e is LLMException or System.Net.Http.HttpRequestException or TaskCanceledException)
                {
                    PinpointLog.Ai.Error($"AI naming failed: {e.Message}");
                }
            }
            _ = Application.Current.Dispatcher.BeginInvoke(() =>
            {
                // Re-read what's on disk now: the user may have saved markup, renamed or deleted the capture meanwhile.
                if (Library.Meta(m.Id) is not { } fresh) return;
                if (fresh.Name == originalName) fresh.Name = m.Name;
                if (fresh.Tags.Count == 0) fresh.Tags = m.Tags;
                fresh.OcrText = m.OcrText;
                fresh.AiNamed |= m.AiNamed;
                var toWrite = fresh;
                if (Workspace.Editor is { } ed && ed.Meta.Id == m.Id)
                {
                    if (ed.Meta.Name == originalName) ed.SetName(m.Name);
                    if (ed.Meta.Tags.Count == 0) ed.SetTags(string.Join(", ", m.Tags));
                    ed.Meta.OcrText = m.OcrText;
                    ed.Meta.AiNamed |= m.AiNamed;
                    toWrite = fresh with { Name = ed.Meta.Name, Tags = [.. ed.Meta.Tags] };
                }
                try { Library.WriteMeta(toWrite); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { PinpointLog.Storage.Error($"couldn't save capture info: {e.Message}"); }
                LibraryChanged?.Invoke();
            });
        });
    }

    public async void OpenImage()
    {
        if (_importingImages) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|All files|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog(_main) != true) return;
        _importingImages = true;
        try
        {
            bool protect = AppSettings.Shared.AutoRedactOnCapture;
            var terms = AppSettings.Shared.RedactTerms;
            var failed = new List<string>();
            Guid? reviewTarget = null;
            foreach (var path in dlg.FileNames)
            {
                if (ImageFiles.Load(path) is not { } img) { failed.Add($"{Path.GetFileName(path)}: not a readable image"); continue; }
                try
                {
                    var (meta, review, _) = await PublishStill(img, Path.GetFileNameWithoutExtension(path), null, protect, false, terms);
                    Workspace.Open(meta, img);
                    if (review) reviewTarget = meta.Id;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add($"{Path.GetFileName(path)}: {e.Message}"); }
            }
            if (reviewTarget is { } id && Workspace.Editor?.Meta.Id != id) Workspace.Open(id);
            ShowMain();
            if (reviewTarget is { } reviewId) NotifyRedactionReview(reviewId, copyRequested: false);
            if (failed.Count > 0) ShowError($"Couldn't open {(failed.Count == 1 ? "1 file" : $"{failed.Count} files")}", string.Join("\n", failed));
        }
        finally { _importingImages = false; }
    }
}
