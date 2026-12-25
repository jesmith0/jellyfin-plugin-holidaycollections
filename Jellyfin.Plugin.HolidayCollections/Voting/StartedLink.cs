using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>A code the site made for linking.</summary>
internal sealed record StartedLink(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("poll_token")] string PollToken,
    [property: JsonPropertyName("verify_url")] string VerifyUrl,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("interval")] int Interval);
