using System.Text;
using Pinpoint.Core;

namespace Pinpoint.Core.Tests;

public class UpdateCheckTests
{
    private static ReleaseInfo? Parse(string json) => UpdateCheck.ParseLatest(Encoding.UTF8.GetBytes(json));

    [Theory]
    [InlineData("0.4.2", 0, 4, 2)]
    [InlineData("v0.4.5", 0, 4, 5)]
    [InlineData("V1.2", 1, 2, 0)]
    [InlineData(" 2.10.3-beta.1 ", 2, 10, 3)]
    [InlineData("1.0.0+build7", 1, 0, 0)]
    public void ParsesVersions(string s, int major, int minor, int patch) =>
        Assert.Equal((major, minor, patch), UpdateCheck.ParseVersion(s));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("1")]
    [InlineData("1.2.3.4")]
    [InlineData("1..2")]
    [InlineData("1.x.2")]
    [InlineData("1.-2.3")]
    [InlineData("99999999999.0.0")]
    public void RejectsNonVersions(string? s) => Assert.Null(UpdateCheck.ParseVersion(s));

    [Theory]
    [InlineData("0.4.5", "0.4.2", true)]
    [InlineData("v0.5.0", "0.4.5", true)]
    [InlineData("0.4.10", "0.4.9", true)]
    [InlineData("1.0.0", "0.9.9", true)]
    [InlineData("0.4.2", "0.4.2", false)]
    [InlineData("0.4.1", "0.4.2", false)]
    [InlineData("0.4.5", "0.0.0", false)]
    [InlineData("junk", "0.4.2", false)]
    [InlineData("0.4.5", "junk", false)]
    public void ComparesVersions(string candidate, string current, bool newer) =>
        Assert.Equal(newer, UpdateCheck.IsNewer(candidate, current));

    [Fact]
    public void ChecksAtMostOnceADay()
    {
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.True(UpdateCheck.IsDue(null, now));
        Assert.False(UpdateCheck.IsDue(now.AddHours(-23), now));
        Assert.True(UpdateCheck.IsDue(now.AddHours(-24), now));
        Assert.True(UpdateCheck.IsDue(now.AddDays(-3), now));
        // The clock moved backwards: check again rather than wait until the old time comes round.
        Assert.True(UpdateCheck.IsDue(now.AddHours(5), now));
    }

    [Theory]
    [InlineData("https://github.com/g-baskin/pinpoint/releases/tag/v0.4.5", true)]
    [InlineData("https://GitHub.com/g-baskin/pinpoint/releases/latest", true)]
    [InlineData("http://github.com/g-baskin/pinpoint/releases/tag/v0.4.5", false)]
    [InlineData("https://github.com.evil.example/g-baskin/pinpoint/releases/tag/v1", false)]
    [InlineData("https://github.com/someone-else/pinpoint/releases/tag/v1", false)]
    [InlineData("https://github.com/g-baskin/pinpoint/issues/1", false)]
    [InlineData("https://user@github.com/g-baskin/pinpoint/releases/tag/v1", false)]
    [InlineData("https://github.com:8443/g-baskin/pinpoint/releases/tag/v1", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    public void OnlyOpensThisProjectsReleasePages(string url, bool allowed) =>
        Assert.Equal(allowed, UpdateCheck.IsAllowedPage(new Uri(url)));

    [Fact]
    public void ParsesTheLatestRelease()
    {
        var r = Parse("""{"tag_name":"v0.4.5","html_url":"https://github.com/g-baskin/pinpoint/releases/tag/v0.4.5","draft":false,"prerelease":false}""");
        Assert.NotNull(r);
        Assert.Equal("0.4.5", r.Version);
        Assert.Equal("https://github.com/g-baskin/pinpoint/releases/tag/v0.4.5", r.Page.AbsoluteUri);
    }

    [Fact]
    public void FallsBackToTheReleasesPageForAnUnexpectedLink()
    {
        var r = Parse("""{"tag_name":"v0.4.5","html_url":"https://example.com/download.exe"}""");
        Assert.Equal(UpdateCheck.ReleasesPage, r?.Page);
    }

    [Theory]
    [InlineData("""{"tag_name":"v0.5.0","draft":true}""")]
    [InlineData("""{"tag_name":"v0.5.0","prerelease":true}""")]
    [InlineData("""{"tag_name":"nightly"}""")]
    [InlineData("""{"message":"Not Found"}""")]
    [InlineData("""["v0.5.0"]""")]
    [InlineData("not json")]
    public void IgnoresAnythingThatIsNotAPublishedRelease(string json) => Assert.Null(Parse(json));

    [Fact]
    public async Task FetchesFromGitHubWithoutCredentials()
    {
        var stub = new StubHandler(_ => (200, """{"tag_name":"v9.9.9","html_url":"https://github.com/g-baskin/pinpoint/releases/tag/v9.9.9"}"""));
        var r = await UpdateCheck.FetchLatestAsync(new HttpClient(stub));
        Assert.Equal("9.9.9", r?.Version);
        var req = Assert.Single(stub.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal(UpdateCheck.LatestReleaseApi, req.RequestUri);
        Assert.StartsWith("Pinpoint/", req.Headers.UserAgent.ToString());
        Assert.Null(req.Headers.Authorization);
    }

    [Fact]
    public async Task ReportsServerErrors()
    {
        var stub = new StubHandler(_ => (403, """{"message":"API rate limit exceeded"}"""));
        var e = await Assert.ThrowsAsync<LLMException>(() => UpdateCheck.FetchLatestAsync(new HttpClient(stub)));
        Assert.Contains("rate limit", e.Message);
    }
}
