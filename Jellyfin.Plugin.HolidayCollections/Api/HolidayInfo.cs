using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// One holiday from <c>GET /api/v1/holidays</c>.
/// </summary>
public sealed class HolidayInfo
{
    /// <summary>Gets the holiday's key, such as "christmas".</summary>
    [JsonPropertyName("value")]
    [JsonRequired]
    public string Value { get; init; } = string.Empty;

    /// <summary>Gets the holiday's URL segment.</summary>
    [JsonPropertyName("slug")]
    [JsonRequired]
    public string Slug { get; init; } = string.Empty;

    /// <summary>Gets the holiday's display name, such as "Christmas".</summary>
    [JsonPropertyName("label")]
    [JsonRequired]
    public string Label { get; init; } = string.Empty;

    /// <summary>Gets the holiday's emoji, such as "🎄", if it has one.</summary>
    [JsonPropertyName("emoji")]
    public string? Emoji { get; init; }

    /// <summary>Gets a value indicating whether this is the catch-all "holiday", which has votes but no scores.</summary>
    [JsonPropertyName("generic")]
    public bool Generic { get; init; }

    /// <summary>Gets the next date the holiday falls on, as yyyy-MM-dd, or null.</summary>
    [JsonPropertyName("next_date")]
    public string? NextDate { get; init; }
}
