using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinpoint.Core;

/// <summary>Everything Pinpoint knows about one capture. Stored as meta.json next to the images.</summary>
public sealed record CaptureMeta
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime Modified { get; set; } = DateTime.UtcNow;
    public string Name { get; set; } = "Capture";
    public List<string> Tags { get; set; } = [];
    public string OcrText { get; set; } = "";
    public string? Summary { get; set; }
    public string? SourceApp { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public List<Annotation> Annotations { get; set; } = [];
    public RectD? Crop { get; set; }
    public bool AiNamed { get; set; }
    /// <summary>File name of a screen recording in the capture folder; null for screenshots (and older meta.json files).</summary>
    public string? Video { get; set; }

    [JsonIgnore]
    public bool IsRecording => Video is not null;

    [JsonConstructor]
    public CaptureMeta() { }

    public CaptureMeta(string name, int width, int height, string? sourceApp = null)
    {
        Name = name; Width = width; Height = height; SourceApp = sourceApp;
        Modified = Created;
    }

    /// <summary>A copy whose lists can be changed without touching this one.</summary>
    public CaptureMeta DeepCopy() => this with { Tags = [.. Tags], Annotations = [.. Annotations] };
}

public sealed class LibraryException(string message) : Exception(message);

/// <summary>Folder-per-capture library: &lt;root&gt;/&lt;UUID&gt;/{original.png, rendered.png, thumb.png, meta.json[, recording.mp4, handoff/]}</summary>
public sealed class LibraryStore
{
    public string Root { get; }
    private readonly object _lock = new();

    /// <summary>Moves a capture folder somewhere recoverable; returns where, if known.</summary>
    public Func<string, string?> Trash { get; set; }

    public static string DefaultRoot
    {
        get
        {
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrEmpty(pictures))
                pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
            return Path.Combine(pictures, "Pinpoint");
        }
    }

    public LibraryStore(string? root = null)
    {
        Root = root ?? DefaultRoot;
        Directory.CreateDirectory(Root);
        Trash = path => RecycleBin.Send(path, Path.Combine(Root, ".trash"));
    }

    public static string FolderName(Guid id) => id.ToString("D").ToUpperInvariant();
    public string Folder(Guid id) => Path.Combine(Root, FolderName(id));
    public string OriginalPath(Guid id) => Path.Combine(Folder(id), "original.png");
    public string RenderedPath(Guid id) => Path.Combine(Folder(id), "rendered.png");
    public string ThumbPath(Guid id) => Path.Combine(Folder(id), "thumb.png");
    public string MetaPath(Guid id) => Path.Combine(Folder(id), "meta.json");
    public const string RecordingFile = "recording.mp4";
    /// <summary>A recording's handoff for coding agents: frames/, transcript.json, handoff.json and handoff.md.</summary>
    public string HandoffFolder(Guid id) => Path.Combine(Folder(id), "handoff");
    public string HandoffMarkdownPath(Guid id) => Path.Combine(HandoffFolder(id), "handoff.md");
    public string HandoffRecordPath(Guid id) => Path.Combine(HandoffFolder(id), "handoff.json");

    public CaptureMeta Create(PixelImage image, string name = "Capture", string? sourceApp = null)
    {
        var meta = new CaptureMeta(name, image.Width, image.Height, sourceApp);
        Directory.CreateDirectory(Folder(meta.Id));
        ImageFiles.Write(image, OriginalPath(meta.Id));
        WriteThumb(image, meta.Id);
        WriteMeta(meta);
        return meta;
    }

    /// <summary>Saves metadata and, if given, the flattened (annotated) image.</summary>
    public void Save(CaptureMeta meta, PixelImage? rendered = null)
    {
        var m = meta with { Modified = DateTime.UtcNow };
        Directory.CreateDirectory(Folder(m.Id));
        if (rendered is not null)
        {
            ImageFiles.Write(rendered, RenderedPath(m.Id));
            WriteThumb(rendered, m.Id);
        }
        WriteMeta(m);
    }

    public void WriteMeta(CaptureMeta meta)
    {
        lock (_lock) AtomicFile.WriteAllBytes(MetaPath(meta.Id), JsonSerializer.SerializeToUtf8Bytes(meta, StoreJson.Options));
    }

    private void WriteThumb(PixelImage image, Guid id) => ImageFiles.Write(image.Downscaled(480).Image, ThumbPath(id));

    /// <summary>
    /// Adds a screen recording. The capture is built in a hidden staging folder and only renamed into place once every
    /// file is written, so a failure never leaves a half-made capture. The poster frame (or a placeholder) becomes
    /// original.png so search, naming and guides keep working.
    /// </summary>
    public CaptureMeta CreateRecording(string movingVideoAt, PixelImage? poster, int width, int height,
        string name = "Recording", string? sourceApp = null)
    {
        var info = new FileInfo(movingVideoAt);
        if (!info.Exists) throw new LibraryException("The recording file is missing.");
        if (info.Length == 0) throw new LibraryException("The recording file is empty.");
        var image = poster ?? RecordingGeometry.PlaceholderPoster(width, height);
        var meta = new CaptureMeta(name, image.Width, image.Height, sourceApp) { Video = RecordingFile };
        var staging = Path.Combine(Root, $".staging-{Guid.NewGuid():N}");
        var stagedVideo = Path.Combine(staging, RecordingFile);
        bool moved = false;
        try
        {
            Directory.CreateDirectory(staging);
            File.Move(movingVideoAt, stagedVideo);
            moved = true;
            ImageFiles.Write(image, Path.Combine(staging, "original.png"));
            ImageFiles.Write(image.Downscaled(480).Image, Path.Combine(staging, "thumb.png"));
            AtomicFile.WriteAllBytes(Path.Combine(staging, "meta.json"), JsonSerializer.SerializeToUtf8Bytes(meta, StoreJson.Options));
            Directory.Move(staging, Folder(meta.Id));
        }
        catch
        {
            // Give the video back so the caller can still report or retry, then drop the partial folder.
            if (moved) try { File.Move(stagedVideo, movingVideoAt); } catch (IOException) { }
            try { Directory.Delete(staging, true); } catch (IOException) { }
            throw;
        }
        return meta;
    }

    public CaptureMeta? Meta(Guid id)
    {
        try { return JsonSerializer.Deserialize<CaptureMeta>(File.ReadAllBytes(MetaPath(id)), StoreJson.Options); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public List<CaptureMeta> LoadAll()
    {
        if (!Directory.Exists(Root)) return [];
        return Directory.EnumerateDirectories(Root)
            .Select(d => Guid.TryParse(Path.GetFileName(d), out var id) ? Meta(id) : null)
            .OfType<CaptureMeta>()
            .OrderByDescending(m => m.Created)
            .ToList();
    }

    public PixelImage? Original(Guid id) => ImageFiles.Load(OriginalPath(id));

    /// <summary>The best file to share: the annotated render if there is one, else the original.</summary>
    public string BestPath(Guid id) => File.Exists(RenderedPath(id)) ? RenderedPath(id) : OriginalPath(id);

    public PixelImage? BestImage(Guid id) => ImageFiles.Load(BestPath(id));

    /// <summary>The recording's video file, if this capture is a recording and the file is there.</summary>
    public string? VideoPath(Guid id)
    {
        // meta.json may come from a synced folder; only the name Pinpoint writes is trusted (no other paths, streams or extensions).
        if (Meta(id)?.Video != RecordingFile) return null;
        var path = Path.Combine(Folder(id), RecordingFile);
        return File.Exists(path) ? path : null;
    }

    /// <summary>The file to hand to other apps (drag-out, copied path): the video for recordings, else BestPath.</summary>
    public string SharePath(Guid id) => VideoPath(id) ?? BestPath(id);

    public string? Delete(Guid id) => Trash(Folder(id));

    /// <summary>Every word in the query must appear in the name, tags, app, summary or recognised text.</summary>
    public static List<CaptureMeta> Search(IEnumerable<CaptureMeta> metas, string query)
    {
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return metas.ToList();
        return metas.Where(m =>
        {
            var hay = string.Join(" ", new[] { m.Name, m.SourceApp ?? "", m.Summary ?? "", m.OcrText }
                .Concat(m.Tags.Select(t => "#" + t + " " + t))).ToLowerInvariant();
            return words.All(w => hay.Contains(w, StringComparison.Ordinal));
        }).ToList();
    }
}
