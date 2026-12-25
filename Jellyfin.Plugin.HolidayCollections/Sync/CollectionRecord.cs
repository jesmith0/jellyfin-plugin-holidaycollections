using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// What the plugin did to its collection, so changes people make themselves are left alone. Kept in the collection's own
/// folder, so it goes when the collection does and is still there if the ledger is lost.
/// </summary>
internal sealed class CollectionRecord
{
    // From when it only held the images
    public const string FileName = "holidaycollections-images.json";

    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    /// <summary>Gets or sets the images, by kind.</summary>
    public Dictionary<ImageType, GivenImage> Images { get; set; } = [];

    /// <summary>Gets or sets which movies the plugin put there, or null when that isn't known yet.</summary>
    public CollectionMovies? Movies { get; set; }

    /// <summary>
    /// Gets or sets the description the plugin wrote. While it's being changed, that's both the old and the new one.
    /// </summary>
    public List<string> Overviews { get; set; } = [];

    /// <summary>Gets or sets the description someone wrote instead.</summary>
    public string? OwnOverview { get; set; }

    /// <summary>Gets or sets the holidays that were in season when they did.</summary>
    public List<string> OwnOverviewSeason { get; set; } = [];

    public static CollectionRecord Load(string folder)
    {
        var path = Path.Join(folder, FileName);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<CollectionRecord>(File.ReadAllText(path), _jsonOptions) ?? new CollectionRecord() : new CollectionRecord();
        }
        catch (JsonException)
        {
            // Then the images there count as someone's own, and the movies as the plugin's
            return new CollectionRecord();
        }
    }

    // The description to have. Someone's own stays, and so does a blank one if they cleared it, until its season is over.
    public string OverviewFor(string? current, string overview, List<string> lastSeason, List<string> season)
    {
        current ??= string.Empty;
        var isOurs = Overviews.Count == 0 ? current.Length == 0 : Overviews.Contains(current);
        if (!isOurs && !string.Equals(current, overview, StringComparison.Ordinal))
        {
            if (!string.Equals(current, OwnOverview, StringComparison.Ordinal))
            {
                (OwnOverview, OwnOverviewSeason) = (current, lastSeason);
            }

            if (OwnOverviewSeason.Intersect(season, StringComparer.Ordinal).Any())
            {
                return current;
            }
        }

        (OwnOverview, OwnOverviewSeason) = (null, []);
        return overview;
    }

    public void Save(string folder)
    {
        var path = Path.Join(folder, FileName);
        var text = JsonSerializer.Serialize(this, _jsonOptions);
        if (File.Exists(path) && string.Equals(File.ReadAllText(path), text, StringComparison.Ordinal))
        {
            return;
        }

        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }
}
