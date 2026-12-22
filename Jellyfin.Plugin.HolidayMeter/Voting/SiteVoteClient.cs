using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.HolidayMeter.Voting;

/// <summary>
/// Links accounts and sends votes through the site's API.
/// </summary>
public sealed class SiteVoteClient
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="SiteVoteClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Jellyfin's HTTP client factory.</param>
    public SiteVoteClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    // Asks the site for a code to link an account with.
    internal async Task<StartedLink> StartLinkAsync(string siteUrl, string label, CancellationToken cancellationToken)
    {
        using var client = CreateClient();
        using var response = await client.PostAsJsonAsync(Url(siteUrl, "link"), new { label }, _jsonOptions, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var link = await response.Content.ReadFromJsonAsync<StartedLink>(_jsonOptions, cancellationToken).ConfigureAwait(false);
        // The address becomes a link on a page, so it must be a web address
        if (link is null
            || string.IsNullOrEmpty(link.Code)
            || string.IsNullOrEmpty(link.PollToken)
            || !Uri.TryCreate(link.VerifyUrl, UriKind.Absolute, out var verify)
            || (verify.Scheme != Uri.UriSchemeHttps && verify.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidDataException("The site's reply had no usable link code");
        }

        return link;
    }

    // Asks whether a code was approved.
    internal async Task<(LinkPoll Result, string? Key)> PollLinkAsync(string siteUrl, string pollToken, CancellationToken cancellationToken)
    {
        using var client = CreateClient();
        using var response = await client.PostAsJsonAsync(Url(siteUrl, "link/poll"), new { poll_token = pollToken }, _jsonOptions, cancellationToken).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case HttpStatusCode.OK:
                var reply = await response.Content.ReadFromJsonAsync<PollReply>(_jsonOptions, cancellationToken).ConfigureAwait(false);
                return string.IsNullOrEmpty(reply?.Key) ? (LinkPoll.Waiting, null) : (LinkPoll.Approved, reply.Key);
            case HttpStatusCode.Gone or HttpStatusCode.NotFound or HttpStatusCode.BadRequest:
                return (LinkPoll.Expired, null);
            case HttpStatusCode.Conflict:
                return (LinkPoll.TooManyKeys, null);
            default:
                // Still waiting, or a hiccup worth asking again after
                return (LinkPoll.Waiting, null);
        }
    }

    // Casts or changes a vote.
    internal Task<VoteResult> CastAsync(string siteUrl, string key, string tmdbId, string slug, bool agree, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, Url(siteUrl, VotePath(tmdbId)), key, JsonContent.Create(new { holiday = slug, agree }, options: _jsonOptions), cancellationToken);

    // Takes a vote back.
    internal Task<VoteResult> TakeBackAsync(string siteUrl, string key, string tmdbId, string slug, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, Url(siteUrl, VotePath(tmdbId) + "?holiday=" + Uri.EscapeDataString(slug)), key, null, cancellationToken);

    private static string VotePath(string tmdbId) => $"movies/{Uri.EscapeDataString(tmdbId)}/vote";

    private static Uri Url(string siteUrl, string path) => new(siteUrl.TrimEnd('/') + "/api/v1/" + path);

    private async Task<VoteResult> SendAsync(HttpMethod method, Uri url, string key, HttpContent? content, CancellationToken cancellationToken)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return response.StatusCode switch
        {
            >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices => VoteResult.Saved,
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => VoteResult.KeyRefused,
            HttpStatusCode.TooManyRequests => VoteResult.TooMany,
            HttpStatusCode.BadRequest or HttpStatusCode.NotFound => VoteResult.MovieRefused,
            _ => VoteResult.Failed,
        };
    }

    private HttpClient CreateClient()
    {
        var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HolidayMeter/" + typeof(SiteVoteClient).Assembly.GetName().Version);
        return client;
    }

    private sealed record PollReply([property: JsonPropertyName("key")] string? Key);
}
