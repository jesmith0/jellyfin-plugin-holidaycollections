using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// One of the five things a movie's holiday score is made of, such as how much the holiday shows on screen.
/// </summary>
public sealed class HolidayAxis
{
    /// <summary>
    /// Gets the axis score, 0 to 100, or null. Not required: axes only feed the optional shape tags, so a missing
    /// score means no shape tag for the movie rather than a failed sync.
    /// </summary>
    [JsonPropertyName("score")]
    public int? Score { get; init; }

    /// <summary>Gets where the score comes from: "votes", "mixed" or "guess".</summary>
    [JsonPropertyName("source")]
    public string? Source { get; init; }
}
