namespace Jellyfin.Plugin.HolidayMeter.Sync;

/// <summary>
/// An image the plugin gave its collection.
/// </summary>
internal sealed class GivenImage
{
    /// <summary>Gets or sets what it was made from, so it's only made again when that changes.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Gets or sets its files' SHA-256, which differ once someone has put their own image there.</summary>
    public string Hash { get; set; } = string.Empty;
}
