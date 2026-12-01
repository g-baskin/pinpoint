namespace Pinpoint.Core;

/// <summary>The newest published release: its version ("0.4.5") and its GitHub page.</summary>
public sealed record ReleaseInfo(string Version, Uri Page);

/// <summary>
/// Asks GitHub for the latest release's version number. Never downloads or installs anything; the app only tells the user
/// and links to the release page.
/// </summary>
public static class UpdateCheck
{
    public static readonly Uri LatestReleaseApi = new("https://api.github.com/repos/g-baskin/pinpoint/releases/latest");
    public static readonly Uri ReleasesPage = new("https://github.com/g-baskin/pinpoint/releases/latest");
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>The running app's version, "0.0.0" for local builds (releases pass -p:Version).</summary>
    public static string CurrentVersion => typeof(UpdateCheck).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>"v1.2.3", "1.2" or "1.2.3-beta" → (1, 2, 3); null if it isn't a version.</summary>
    public static (int Major, int Minor, int Patch)? ParseVersion(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        int cut = t.IndexOfAny(['-', '+']);
        if (cut >= 0) t = t[..cut];
        var parts = t.Split('.');
        if (parts.Length is < 2 or > 3) return null;
        var n = new int[3];
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0 || !parts[i].All(char.IsAsciiDigit) || !int.TryParse(parts[i], out n[i])) return null;
        }
        return (n[0], n[1], n[2]);
    }

    /// <summary>True when <paramref name="candidate"/> is a later version. Local builds (0.0.0) never get a notice.</summary>
    public static bool IsNewer(string? candidate, string? current)
    {
        if (ParseVersion(candidate) is not { } c || ParseVersion(current) is not { } cur) return false;
        if (cur == (0, 0, 0)) return false;
        return c.CompareTo(cur) > 0;
    }

    /// <summary>A check is due a day after the last one, or straight away if the clock went backwards.</summary>
    public static bool IsDue(DateTimeOffset? last, DateTimeOffset now) => last is not { } l || l > now || now - l >= Interval;

    /// <summary>Only this project's release pages may be opened from a notice.</summary>
    public static bool IsAllowedPage(Uri? url) =>
        url is { IsAbsoluteUri: true } u && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0
        && string.Equals(u.Host, "github.com", StringComparison.OrdinalIgnoreCase)
        && u.AbsolutePath.StartsWith("/g-baskin/pinpoint/releases/", StringComparison.OrdinalIgnoreCase)
        && !u.AbsolutePath.Contains("..", StringComparison.Ordinal);

    /// <summary>Reads GitHub's latest-release JSON. Drafts, pre-releases and tags that aren't versions give null.</summary>
    public static ReleaseInfo? ParseLatest(ReadOnlySpan<byte> json)
    {
        if (JsonValue.TryParse(json) is not { ObjectValue: not null } j) return null;
        if (j["draft"]?.BoolValue == true || j["prerelease"]?.BoolValue == true) return null;
        if (ParseVersion(j["tag_name"]?.StringValue) is not { } v) return null;
        var page = Uri.TryCreate(j["html_url"]?.StringValue, UriKind.Absolute, out var u) && IsAllowedPage(u) ? u : ReleasesPage;
        return new ReleaseInfo($"{v.Major}.{v.Minor}.{v.Patch}", page);
    }

    /// <summary>One GET to GitHub. Throws <see cref="LLMException"/> (the shared HTTP error) when it can't be reached.</summary>
    public static async Task<ReleaseInfo?> FetchLatestAsync(HttpClient? http = null, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
        req.Headers.TryAddWithoutValidation("User-Agent", $"Pinpoint/{CurrentVersion} (Windows)");
        req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        var body = await SharedHttp.PerformAsync(http ?? SharedHttp.Client, req, Timeout, ct).ConfigureAwait(false);
        return ParseLatest(body);
    }
}
