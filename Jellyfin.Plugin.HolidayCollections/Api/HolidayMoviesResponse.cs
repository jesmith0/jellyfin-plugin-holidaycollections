using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// The body of <c>GET /api/v1/holidays/{slug}/movies</c>.
/// </summary>
public sealed class HolidayMoviesResponse
{
    /// <summary>Gets the movies on this page of the list.</summary>
    [JsonPropertyName("movies")]
    [JsonRequired]
    public IReadOnlyList<HolidayMovie> Movies { get; init; } = [];

    /// <summary>Gets the next page's URL, or null on the last page.</summary>
    [JsonPropertyName("next")]
    public string? Next { get; init; }
}
