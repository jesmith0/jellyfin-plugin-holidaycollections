using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// One movie's verdict votes and score for a holiday.
/// </summary>
public sealed class HolidayMovie
{
    /// <summary>Gets the movie's TMDb id.</summary>
    [JsonPropertyName("tmdb_id")]
    [JsonRequired]
    public long TmdbId { get; init; }

    /// <summary>Gets how many voters say it is a movie for the holiday.</summary>
    [JsonPropertyName("agree")]
    public int Agree { get; init; }

    /// <summary>Gets how many voters say it isn't.</summary>
    [JsonPropertyName("disagree")]
    public int Disagree { get; init; }

    /// <summary>Gets the holiday score, 0 to 100, or null.</summary>
    [JsonPropertyName("score")]
    public int? Score { get; init; }

    /// <summary>Gets where the score comes from: "votes", "mixed" or "guess".</summary>
    [JsonPropertyName("score_source")]
    public string? ScoreSource { get; init; }

    /// <summary>
    /// Gets the movie's axis scores by name: "visuals", "themes", "vibe", "tradition" and "personal". Axes nobody
    /// answered or guessed are left out, and so is the whole field for a movie known only by its verdict votes.
    /// </summary>
    [JsonPropertyName("axes")]
    public IReadOnlyDictionary<string, HolidayAxis>? Axes { get; init; }
}
