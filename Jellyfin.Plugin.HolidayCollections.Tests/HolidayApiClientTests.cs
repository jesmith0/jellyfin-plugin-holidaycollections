using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.HolidayCollections.Api;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

/// <summary>
/// A reply that isn't a complete list must throw, never read as empty: the sync would take an empty list to mean
/// nothing counts any more and remove every tag it added.
/// </summary>
public class HolidayApiClientTests
{
    private const string Site = "https://example.test";

    private const string Holidays =
        """{"holidays":[{"value":"holiday","slug":"holiday","label":"Holiday","generic":true,"next_date":null},{"value":"christmas","slug":"christmas","label":"Christmas","generic":false,"next_date":"2026-12-25"}]}""";

    private static HolidayApiClient Client(Func<Uri, string> reply) => new(new FakeFactory(reply));

    [Fact]
    public async Task ReadsHolidays()
    {
        var holidays = await Client(_ => Holidays).GetHolidaysAsync(Site, CancellationToken.None);
        Assert.Equal(["holiday", "christmas"], [.. holidays.Select(h => h.Value)]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"holidays":[]}""")]
    [InlineData("""{"holidays":[{"value":"holiday","slug":"holiday","label":"Holiday","generic":true}]}""")]
    [InlineData("""{"holidays":[{"value":"christmas","slug":"","label":"Christmas"}]}""")]
    public async Task EmptyHolidayRepliesThrow(string body)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Client(_ => body).GetHolidaysAsync(Site, CancellationToken.None));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"holiday_list":[]}""")] // renamed field
    [InlineData("""{"holidays":[{"slug":"christmas","label":"Christmas"}]}""")]
    [InlineData("<html><body>Something went wrong</body></html>")]
    public async Task MalformedHolidayRepliesThrow(string body)
    {
        await Assert.ThrowsAsync<JsonException>(() => Client(_ => body).GetHolidaysAsync(Site, CancellationToken.None));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"movies":[{"agree":5,"disagree":0}]}""")]
    [InlineData("<html></html>")]
    public async Task MalformedMovieRepliesThrow(string body)
    {
        await Assert.ThrowsAsync<JsonException>(() => Client(_ => body).GetHolidayMoviesAsync(Site, "christmas", CancellationToken.None));
    }

    [Fact]
    public async Task NullMovieReplyThrows()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Client(_ => "null").GetHolidayMoviesAsync(Site, "christmas", CancellationToken.None));
    }

    [Fact]
    public async Task AnEmptyMovieListIsAllowed()
    {
        // A new holiday can have no movies yet; the reply is still complete
        var movies = await Client(_ => """{"movies":[],"next":null}""").GetHolidayMoviesAsync(Site, "christmas", CancellationToken.None);
        Assert.Empty(movies);
    }

    [Fact]
    public async Task FollowsPages()
    {
        var movies = await Client(url => url.Query.Contains("page=2", StringComparison.Ordinal)
                ? """{"movies":[{"tmdb_id":2,"agree":1,"disagree":0}],"next":null}"""
                : """{"movies":[{"tmdb_id":1,"agree":1,"disagree":0}],"next":"?page=2"}""")
            .GetHolidayMoviesAsync(Site, "christmas", CancellationToken.None);
        Assert.Equal([1L, 2L], [.. movies.Select(m => m.TmdbId)]);
    }

    [Fact]
    public async Task ReadsAxes()
    {
        var movies = await Client(_ => """{"movies":[{"tmdb_id":562,"agree":8,"disagree":0,"score":51,"score_source":"mixed","axes":{"visuals":{"score":70,"source":"votes"},"vibe":{"score":37,"source":"mixed"}}},{"tmdb_id":2,"agree":1,"disagree":0}],"next":null}""")
            .GetHolidayMoviesAsync(Site, "christmas", CancellationToken.None);
        var axes = movies[0].Axes!;
        Assert.Equal(70, axes["visuals"].Score);
        Assert.Equal("mixed", axes["vibe"].Source);
        Assert.False(axes.ContainsKey("themes"));
        Assert.Null(movies[1].Axes);
    }

    [Fact]
    public async Task ABadAxisDoesNotSpoilTheList()
    {
        // Axes only feed the optional shape tags, so gaps in them mustn't stop the sync
        var movies = await Client(_ => """{"movies":[{"tmdb_id":1,"agree":5,"disagree":0,"axes":{"vibe":{"score":null,"source":"guess"},"visuals":{"source":"guess"},"themes":null}}],"next":null}""")
            .GetHolidayMoviesAsync(Site, "christmas", CancellationToken.None);
        Assert.Null(movies[0].Axes!["vibe"].Score);
        Assert.Null(movies[0].Axes!["visuals"].Score);
        Assert.Null(movies[0].Axes!["themes"]);
    }

    [Fact]
    public async Task AListThatNeverEndsThrows()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Client(_ => """{"movies":[],"next":"?page=again"}""")
            .GetHolidayMoviesAsync(Site, "christmas", CancellationToken.None));
    }

    private sealed class FakeFactory(Func<Uri, string> reply) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new FakeHandler(reply));
    }

    private sealed class FakeHandler(Func<Uri, string> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(reply(request.RequestUri!), Encoding.UTF8, "application/json"),
            });
    }
}
