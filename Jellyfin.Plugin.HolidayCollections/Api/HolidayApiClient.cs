using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// Reads the public holiday lists from isitaholidaymovie.com. No key is needed.
/// </summary>
/// <remarks>
/// A reply that isn't a complete list throws <see cref="InvalidDataException"/> or <see cref="JsonException"/>, never
/// an empty result: the sync treats an empty list as "nothing counts" and would remove every tag it added.
/// </remarks>
public sealed class HolidayApiClient
{
    // A broken page link must not loop forever
    private const int MaxPages = 100;

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="HolidayApiClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Jellyfin's HTTP client factory.</param>
    public HolidayApiClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>
    /// Gets the holidays the site has lists for.
    /// </summary>
    /// <param name="siteUrl">The site's base URL.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The site's holidays.</returns>
    public async Task<IReadOnlyList<HolidayInfo>> GetHolidaysAsync(string siteUrl, CancellationToken cancellationToken)
    {
        var response = await GetAsync<HolidaysResponse>(new Uri(BaseUri(siteUrl), "api/v1/holidays"), cancellationToken).ConfigureAwait(false);
        if (!response.Holidays.Any(h => !h.Generic))
        {
            throw new InvalidDataException("The site listed no holidays");
        }

        if (response.Holidays.Any(h => string.IsNullOrWhiteSpace(h.Value) || string.IsNullOrWhiteSpace(h.Slug) || string.IsNullOrWhiteSpace(h.Label)))
        {
            throw new InvalidDataException("The site listed a holiday without a name");
        }

        return response.Holidays;
    }

    /// <summary>
    /// Gets every movie on one holiday's list, following pages if the site splits it.
    /// </summary>
    /// <param name="siteUrl">The site's base URL.</param>
    /// <param name="slug">The holiday's slug.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The holiday's movies.</returns>
    public async Task<IReadOnlyList<HolidayMovie>> GetHolidayMoviesAsync(string siteUrl, string slug, CancellationToken cancellationToken)
    {
        var movies = new List<HolidayMovie>();
        Uri? url = new Uri(BaseUri(siteUrl), $"api/v1/holidays/{Uri.EscapeDataString(slug)}/movies");
        for (var page = 0; url is not null && page < MaxPages; page++)
        {
            var response = await GetAsync<HolidayMoviesResponse>(url, cancellationToken).ConfigureAwait(false);
            movies.AddRange(response.Movies);
            url = string.IsNullOrEmpty(response.Next) ? null : new Uri(url, response.Next);
        }

        // A list cut short would read as the movies past the cutoff no longer counting
        if (url is not null)
        {
            throw new InvalidDataException($"The {slug} list ran past {MaxPages} pages");
        }

        return movies;
    }

    private static Uri BaseUri(string siteUrl) => new(siteUrl.TrimEnd('/') + "/");

    private async Task<T> GetAsync<T>(Uri url, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HolidayCollections/" + typeof(HolidayApiClient).Assembly.GetName().Version);
        using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(_jsonOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException($"The site sent an empty reply for {url}");
    }
}
