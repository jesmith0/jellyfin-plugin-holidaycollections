using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.HolidayMeter.Sync;

/// <summary>
/// Which images the plugin gave its collection. Kept in the collection's own folder, so it goes when the collection does and
/// is still there if the ledger is lost.
/// </summary>
internal sealed class ArtworkRecord
{
    public const string FileName = "holidaymeter-images.json";

    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    /// <summary>Gets or sets the images, by kind.</summary>
    public Dictionary<ImageType, GivenImage> Images { get; set; } = [];

    public static ArtworkRecord Load(string folder)
    {
        var path = Path.Join(folder, FileName);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<ArtworkRecord>(File.ReadAllText(path), _jsonOptions) ?? new ArtworkRecord() : new ArtworkRecord();
        }
        catch (JsonException)
        {
            // Then the images there count as someone's own
            return new ArtworkRecord();
        }
    }

    public void Save(string folder)
    {
        var path = Path.Join(folder, FileName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, _jsonOptions));
        File.Move(temp, path, overwrite: true);
    }
}
