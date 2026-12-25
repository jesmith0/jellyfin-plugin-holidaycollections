using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// Where someone is with linking their account.
/// </summary>
public sealed class LinkStatus
{
    /// <summary>Gets the Jellyfin user's name.</summary>
    [JsonPropertyName("userName")]
    public string UserName { get; init; } = string.Empty;

    /// <summary>Gets the state: none, waiting, expired, full, linked or broken.</summary>
    [JsonPropertyName("state")]
    public string State { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether an earlier link stopped working.</summary>
    [JsonPropertyName("relinking")]
    public bool Relinking { get; init; }

    /// <summary>Gets the code to check on the site.</summary>
    [JsonPropertyName("code")]
    public string? Code { get; init; }

    /// <summary>Gets the page to approve it on.</summary>
    [JsonPropertyName("verifyUrl")]
    public string? VerifyUrl { get; init; }

    /// <summary>Gets the names of the voting playlists they have now.</summary>
    [JsonPropertyName("playlists")]
    public IReadOnlyList<string> Playlists { get; init; } = [];
}
