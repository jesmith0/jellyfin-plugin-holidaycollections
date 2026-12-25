using System;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// Someone who linked an account to vote with, as the settings page shows them.
/// </summary>
public sealed class Voter
{
    /// <summary>Gets their Jellyfin user id.</summary>
    [JsonPropertyName("userId")]
    public Guid UserId { get; init; }

    /// <summary>Gets their Jellyfin name.</summary>
    [JsonPropertyName("userName")]
    public string UserName { get; init; } = string.Empty;

    /// <summary>Gets when they linked.</summary>
    [JsonPropertyName("linkedAt")]
    public DateTime LinkedAt { get; init; }

    /// <summary>Gets a value indicating whether the link stopped working, as after it's revoked on the site.</summary>
    [JsonPropertyName("broken")]
    public bool Broken { get; init; }
}
