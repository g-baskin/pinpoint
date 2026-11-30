using System.Security.Cryptography;

namespace Pinpoint.Core;

/// <summary>
/// The on-device speech model for recording transcripts (Whisper "base", multilingual). It's only downloaded after the user
/// agrees, from a pinned revision, and only kept if its size and SHA-256 match.
/// </summary>
public sealed record TranscriptModelInfo(string FileName, Uri Url, long Size, string Sha256)
{
    public static readonly TranscriptModelInfo Base = new(
        "ggml-base.bin",
        new Uri("https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-base.bin"),
        147_951_465,
        "60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe");

    public string SizeLabel => $"{Math.Round(Size / 1_000_000.0)} MB";
}

public sealed class ModelDownloadException(string message, Exception? inner = null) : Exception(message, inner);

public static class ModelDownload
{
    /// <summary>A client that follows the host's redirect to its download server (HTTPS only; .NET never downgrades on redirect).</summary>
    public static HttpClient Client { get; } = new(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// <summary>True when a file is at <paramref name="path"/> with the expected size (the hash was checked when it was saved).</summary>
    public static bool IsInstalled(string path, TranscriptModelInfo model)
    {
        try { return new FileInfo(path).Length == model.Size; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>True when the file's SHA-256 matches; checked before native code first loads it.</summary>
    public static bool Verify(string path, TranscriptModelInfo model)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length != model.Size) return false;
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant() == model.Sha256;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Downloads to "<paramref name="path"/>.part", checks size and SHA-256, then renames into place. Anything that doesn't match is
    /// deleted. Progress reports 0 to 1.
    /// </summary>
    public static async Task DownloadAsync(HttpClient http, TranscriptModelInfo model, string path, IProgress<double>? progress, CancellationToken ct)
    {
        if (model.Url.Scheme != Uri.UriSchemeHttps) throw new ModelDownloadException("The model address must use HTTPS.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var part = path + ".part";
        try
        {
            using var response = await http.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new ModelDownloadException($"The download server answered {(int)response.StatusCode}.");
            if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
                throw new ModelDownloadException("The download was redirected away from HTTPS.");
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                int n;
                while ((n = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    received += n;
                    if (received > model.Size) throw new ModelDownloadException("The download is larger than expected.");
                    sha.AppendData(buffer, 0, n);
                    await file.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    progress?.Report((double)received / model.Size);
                }
            }
            if (received != model.Size) throw new ModelDownloadException("The download stopped before it finished.");
            var hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (hash != model.Sha256) throw new ModelDownloadException("The downloaded model didn't match its checksum, so it was deleted.");
            File.Move(part, path, overwrite: true);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new ModelDownloadException($"The download failed: {e.Message}", e);
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { }
        }
    }
}
