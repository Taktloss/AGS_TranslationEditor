using System.Net;

namespace AGSTools.Tests;

public class UpdateCheckTests
{
    private sealed class Reply(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private static string Release(string tag, bool prerelease = false, string url = "https://github.com/Taktloss/AGS_TranslationEditor/releases/tag/v9.9.9") =>
        $$"""{"tag_name":"{{tag}}","html_url":"{{url}}","draft":false,"prerelease":{{(prerelease ? "true" : "false")}}}""";

    [Fact]
    public async Task A_newer_release_is_reported_with_its_page()
    {
        var reply = new Reply(HttpStatusCode.OK, Release("v2.18.0"));
        UpdateInfo? update = await UpdateCheck.FindNewerAsync(new Version(2, 17, 0), reply);

        Assert.Equal(new Version(2, 18, 0), update!.Version);
        Assert.Equal("https://github.com/Taktloss/AGS_TranslationEditor/releases/tag/v9.9.9", update.Url);
        Assert.Contains("api.github.com", reply.Request!.RequestUri!.Host);
        Assert.NotEmpty(reply.Request.Headers.UserAgent);
    }

    [Theory]
    [InlineData("v2.17.0", false)] // the same
    [InlineData("v2.16.3", false)] // older
    [InlineData("v2.18.0-beta", false)] // not a plain version
    [InlineData("v2.18.0", true)] // a pre-release
    public async Task Same_older_and_pre_releases_are_not_reported(string tag, bool prerelease)
    {
        Assert.Null(await UpdateCheck.FindNewerAsync(new Version(2, 17, 0), new Reply(HttpStatusCode.OK, Release(tag, prerelease))));
    }

    [Fact]
    public async Task Errors_and_foreign_links_are_handled_quietly()
    {
        Assert.Null(await UpdateCheck.FindNewerAsync(new Version(2, 17, 0), new Reply(HttpStatusCode.Forbidden, "rate limit")));
        Assert.Null(await UpdateCheck.FindNewerAsync(new Version(2, 17, 0), new Reply(HttpStatusCode.OK, "not json")));
        // A link elsewhere is replaced by the releases page
        UpdateInfo? update = await UpdateCheck.FindNewerAsync(new Version(2, 17, 0),
            new Reply(HttpStatusCode.OK, Release("v3.0.0", url: "https://example.com/download")));
        Assert.Equal(UpdateCheck.ReleasesPage, update!.Url);
    }
}
