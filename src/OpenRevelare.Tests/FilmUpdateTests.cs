using System.Net;
using OpenRevelare.Gui.Services;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class FilmUpdateTests
{
    private sealed class FakeGitHub(string response, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(response) });
        }
    }

    [Fact]
    public async Task Checks_only_the_fork_and_selects_the_highest_stable_film_release()
    {
        var github = new FakeGitHub("""
        [
          {"tag_name":"v1.12.0","draft":false,"prerelease":false},
          {"tag_name":"film-v3.0.0","draft":true,"prerelease":false},
          {"tag_name":"film-v4.0.0","draft":false,"prerelease":true},
          {"tag_name":"film-v2.0.0-rc1","draft":false,"prerelease":false},
          {"tag_name":"film-v1.1.10","draft":false,"prerelease":false,"body":"**Fix**",
           "published_at":"2026-12-16T00:00:00Z","html_url":"https://example.org",
           "assets":[{"name":"Open-Revelare-Film-1.1.10-arm64.dmg","browser_download_url":"https://example.org"},
                     {"name":"Open-Revelare-Film-1.1.10-x86_64.dmg"},
                     {"name":"Open-Revelare-Film-1.1.10-x86_64.AppImage"},
                     {"name":"Open-Revelare-Film-1.1.10-setup.exe"}]},
          {"tag_name":"film-v1.1.2","draft":false,"prerelease":false}
        ]
        """);
        using var client = new HttpClient(github);
        var result = await Updater.CheckAsync(client, "1.1.0");
        Assert.True(result.Succeeded);
        Assert.Equal("https://api.github.com/repos/searobbers/Open-Revelare-Film/releases?per_page=100", Assert.Single(github.Requests));
        var update = Assert.IsType<Updater.UpdateInfo>(result.Update);
        Assert.Equal("1.1.10", update.Version);
        Assert.Equal("Fix", update.Changelog);
        Assert.Equal("2026-12-16", update.ReleaseDate);
        Assert.StartsWith("https://github.com/searobbers/Open-Revelare-Film/releases/download/film-v1.1.10/", update.DownloadUrl);
    }

    [Theory]
    [InlineData("[]", 200, true)]
    [InlineData("""[{"tag_name":"film-v1.1.0","draft":false,"prerelease":false}]""", 200, true)]
    [InlineData("""[{"tag_name":"v1.12.0","draft":false,"prerelease":false}]""", 200, true)]
    [InlineData("{}", 403, false)]
    [InlineData("[]", 301, false)]
    [InlineData("invalid", 200, false)]
    public async Task No_update_or_failure_never_falls_back_to_another_service(string json, int code, bool success)
    {
        var github = new FakeGitHub(json, (HttpStatusCode)code);
        using var client = new HttpClient(github);
        var result = await Updater.CheckAsync(client, "1.1.0");
        Assert.Equal(success, result.Succeeded);
        Assert.Null(result.Update);
        Assert.Single(github.Requests);
    }

    [Fact]
    public async Task No_matching_asset_uses_the_exact_fork_release_page()
    {
        var github = new FakeGitHub("""[{"tag_name":"film-v1.2.0","draft":false,"prerelease":false,"html_url":"https://example.org"}]""");
        using var client = new HttpClient(github);
        var result = await Updater.CheckAsync(client, "1.1.0");
        Assert.Equal("https://github.com/searobbers/Open-Revelare-Film/releases/tag/film-v1.2.0", result.Update?.DownloadUrl);
    }
}
