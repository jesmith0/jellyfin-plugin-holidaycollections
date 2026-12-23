using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayMeter.Sync;

/// <summary>
/// What the plugin itself added, so it only ever removes its own changes: a tag someone typed by hand, or a collection
/// they made, is never touched.
/// </summary>
internal sealed class SyncLedger
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    /// <summary>Gets or sets the tags the plugin added, by movie id.</summary>
    public Dictionary<Guid, List<string>> Tags { get; set; } = [];

    /// <summary>Gets or sets the id of the "Seasonal" collection the plugin made, if any.</summary>
    public Guid? CollectionId { get; set; }

    /// <summary>Gets or sets the images the plugin gave that collection, by kind.</summary>
    public Dictionary<ImageType, GivenImage> Images { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether a sync has finished since the plugin was installed. The ledger is also saved
    /// by ones that didn't.
    /// </summary>
    public bool Completed { get; set; }

    public static async Task<SyncLedger> LoadAsync(string path, ILogger logger, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return new SyncLedger();
        }

        try
        {
            var stream = File.OpenRead(path);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonSerializer.DeserializeAsync<SyncLedger>(stream, _jsonOptions, cancellationToken).ConfigureAwait(false)
                    ?? throw new JsonException("The ledger is empty");
            }
        }
        catch (JsonException ex)
        {
            // Failing every run until someone deletes the file is worse than starting over. A fresh ledger owns
            // nothing, so the plugin removes nothing: tags it added before stay, as if someone had typed them.
            var aside = $"{path}.damaged-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Move(path, aside, overwrite: true);
            logger.LogWarning(
                ex,
                "Holiday Meter's record of the tags it added was damaged, so it was moved to {Aside} and a new one started. Tags it added before won't be removed automatically.",
                aside);
            return new SyncLedger();
        }
    }

    // For uninstalling, which can't wait for a running sync, so it has its own temporary file.
    public static void ForgetCompleted(string path)
    {
        if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject ledger)
        {
            ledger[nameof(Completed)] = false;
            var temp = path + ".uninstall.tmp";
            File.WriteAllText(temp, ledger.ToJsonString(_jsonOptions));
            File.Move(temp, path, overwrite: true);
        }
    }

    public async Task SaveAsync(string path, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Written beside the old file first, so a crash mid-write can't lose the record of what to clean up
        var temp = path + ".tmp";
        var stream = File.Create(temp);
        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, this, _jsonOptions, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, path, overwrite: true);
    }
}
