using System.Collections.Generic;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// The images of one kind that the plugin gave its collection.
/// </summary>
internal sealed class GivenImage
{
    /// <summary>Gets or sets what they were made from, so they're only made again when that changes.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Gets or sets the files' SHA-256, which differ once someone has put their own image there.</summary>
    public IReadOnlyList<string> Hashes { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether they were still being replaced. The hashes are then those of both the old
    /// and the new images, and any of them can be there.
    /// </summary>
    public bool Unfinished { get; set; }
}
