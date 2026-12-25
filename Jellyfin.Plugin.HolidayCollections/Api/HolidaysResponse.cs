using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// The body of <c>GET /api/v1/holidays</c>.
/// </summary>
public sealed class HolidaysResponse
{
    /// <summary>Gets the site's holidays.</summary>
    [JsonPropertyName("holidays")]
    [JsonRequired]
    public IReadOnlyList<HolidayInfo> Holidays { get; init; } = [];
}
