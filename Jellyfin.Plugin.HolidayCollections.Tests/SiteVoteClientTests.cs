using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.HolidayCollections.Voting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public class SiteVoteClientTests
{
    private const string Site = "https://example.test/";

    [Fact]
    public async Task SendsVotes()
    {
        var handler = new Handler(HttpStatusCode.OK, "{}");
        var client = new SiteVoteClient(handler);
        Assert.Equal(VoteResult.Saved, await client.CastAsync(Site, "key", "562", "christmas", false, CancellationToken.None));
        Assert.Equal("PUT https://example.test/api/v1/movies/562/vote Bearer key {\"holiday\":\"christmas\",\"agree\":false}", handler.Last);
        Assert.Equal(VoteResult.Saved, await client.TakeBackAsync(Site, "key", "562", "new-year", CancellationToken.None));
        Assert.Equal("DELETE https://example.test/api/v1/movies/562/vote?holiday=new-year Bearer key ", handler.Last);
    }

    [Theory]
    [InlineData("https://www.example.test", "https://example.test/x", "https://example.test/x")]
    [InlineData("http://example.test", "https://example.test/x", "https://example.test/x")]
    [InlineData("https://example.test", "/x", "https://example.test/x")]
    [InlineData("https://example.test", "https://elsewhere.test/x", null)]
    [InlineData("https://example.test", "http://example.test/x", null)]
    public async Task KeepsTheKeyWhenTheSameSiteRedirects(string site, string location, string? sentTo)
    {
        var handler = new Handler(HttpStatusCode.OK, "{}") { Redirect = location };
        var result = await new SiteVoteClient(handler).CastAsync(site, "key", "562", "christmas", true, CancellationToken.None);
        Assert.Equal(sentTo is null ? VoteResult.Failed : VoteResult.Saved, result);
        Assert.Equal(sentTo is null ? 1 : 2, handler.Count);
        if (sentTo is not null)
        {
            Assert.Equal($"PUT {sentTo} Bearer key {{\"holiday\":\"christmas\",\"agree\":true}}", handler.Last);
        }
    }

    [Theory]
    [InlineData(400, "MovieRefused")]
    [InlineData(401, "KeyRefused")]
    [InlineData(403, "KeyRefused")]
    [InlineData(404, "MovieRefused")]
    [InlineData(429, "TooMany")]
    [InlineData(500, "Failed")]
    [InlineData(503, "Failed")]
    public async Task ReadsVoteReplies(int status, string expected) =>
        Assert.Equal(expected, (await new SiteVoteClient(new Handler((HttpStatusCode)status, """{"error":"No"}""")).CastAsync(Site, "k", "1", "c", true, CancellationToken.None)).ToString());

    [Theory]
    [InlineData(400, "{}")]
    [InlineData(401, "Sign in to the proxy")]
    [InlineData(403, "<html>Blocked</html>")]
    [InlineData(403, "")]
    [InlineData(404, "<html>Not found</html>")]
    [InlineData(404, "[]")]
    public async Task RefusalsThatArentTheApisAreTriedAgain(int status, string body) =>
        Assert.Equal(VoteResult.Failed, await new SiteVoteClient(new Handler((HttpStatusCode)status, body)).CastAsync(Site, "k", "1", "c", true, CancellationToken.None));

    [Theory]
    [InlineData("https://example.test", "https://example.test/", true)]
    [InlineData("https://example.test", "https://www.example.test", true)]
    [InlineData("http://example.test", "https://example.test", true)]
    [InlineData("https://example.test", "http://example.test", false)]
    [InlineData("https://example.test", "https://elsewhere.test", false)]
    [InlineData("http://127.0.0.1:3000", "http://127.0.0.1:3001", false)]
    [InlineData("", "https://example.test", false)]
    [InlineData("https://example.test", "nonsense", false)]
    public void KeysOnlyGoToTheSiteTheyreFrom(string keySite, string siteUrl, bool expected) =>
        Assert.Equal(expected, SiteVoteClient.IsKeyFor(keySite, siteUrl));

    [Theory]
    [InlineData(200, """{"status":"approved","key":"iiahm_usr_x"}""", "Approved", "iiahm_usr_x")]
    [InlineData(202, """{"status":"pending"}""", "Waiting", null)]
    [InlineData(404, "{}", "Expired", null)]
    [InlineData(409, "{}", "TooManyKeys", null)]
    [InlineData(410, "{}", "Expired", null)]
    [InlineData(429, "{}", "Waiting", null)]
    [InlineData(500, "oops", "Waiting", null)]
    public async Task ReadsPollReplies(int status, string body, string expected, string? key)
    {
        var (result, got) = await new SiteVoteClient(new Handler((HttpStatusCode)status, body)).PollLinkAsync(Site, "token", CancellationToken.None);
        Assert.Equal((expected, key), (result.ToString(), got));
    }

    [Theory]
    [InlineData("""{"code":"H7K2QF","poll_token":"t","verify_url":"javascript:alert(1)"}""")]
    [InlineData("""{"code":"H7K2QF","poll_token":"t"}""")]
    [InlineData("""{"code":"","poll_token":"t","verify_url":"https://example.test/link"}""")]
    [InlineData("null")]
    public async Task RefusesUnusableCodes(string body) =>
        await Assert.ThrowsAsync<InvalidDataException>(() => new SiteVoteClient(new Handler(HttpStatusCode.OK, body)).StartLinkAsync(Site, "x", CancellationToken.None));

    [Fact]
    public async Task KeepsLinksPrivateAndAcrossRestarts()
    {
        var path = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "votes.json");
        var user = Guid.NewGuid();
        using (var store = new VoteStore(NullLogger<VoteStore>.Instance, path))
        {
            var state = await store.GetAsync(CancellationToken.None);
            var linked = new LinkedUser { Key = "secret", LinkedAt = DateTime.UtcNow };
            linked.Ballots["christmas"] = new Ballot { YesPlaylistId = user, Sent = { ["562"] = new SentVote { Agree = true, ItemId = user } } };
            state.Users[user] = linked;
            state.Seasons = new System.Collections.Generic.Dictionary<string, HolidaySeason> { ["christmas"] = new("christmas", "christmas", "Christmas", "🎄", new DateOnly(2026, 12, 25)) };
            await store.SaveAsync();
            await store.SaveAsync();
        }

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }

        using var again = new VoteStore(NullLogger<VoteStore>.Instance, path);
        var loaded = await again.GetAsync(CancellationToken.None);
        Assert.Equal("secret", loaded.Users[user].Key);
        Assert.True(loaded.Users[user].Ballots["christmas"].Sent["562"].Agree);
        Assert.Equal(new DateOnly(2026, 12, 25), loaded.Seasons["christmas"].Date);

        await File.WriteAllTextAsync(path, "{ damaged");
        using var damaged = new VoteStore(NullLogger<VoteStore>.Instance, path);
        Assert.Empty((await damaged.GetAsync(CancellationToken.None)).Users);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.damaged-*"));
    }

    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler, IHttpClientFactory
    {
        public string? Last { get; private set; }

        public int Count { get; private set; }

        public string? Redirect { get; init; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var sent = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Last = $"{request.Method} {request.RequestUri} {request.Headers.Authorization} {sent}";
            if (++Count == 1 && Redirect is not null)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.PermanentRedirect);
                redirect.Headers.Location = new Uri(Redirect, UriKind.RelativeOrAbsolute);
                return redirect;
            }

            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
