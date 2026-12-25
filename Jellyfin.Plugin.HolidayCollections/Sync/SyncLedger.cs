using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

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

    /// <summary>
    /// Gets or sets the version of the plugin that last finished a sync, or null when none has since it was installed. The
    /// ledger is also saved by syncs that didn't finish.
    /// </summary>
    public string? CompletedBy { get; set; }

    /// <summary>Gets a value indicating whether there was no record, or a damaged one, so this one starts over.</summary>
    [JsonIgnore]
    public bool IsNew { get; private init; }

    public static async Task<SyncLedger> LoadAsync(string path, ILogger logger, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return new SyncLedger { IsNew = true };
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
            // Failing every run until someone deletes the file is worse than starting over. A fresh ledger
            // only owns the tags that can be recognized: others the plugin added stay, as if someone had typed them.
            var aside = $"{path}.damaged-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Move(path, aside, overwrite: true);
            logger.LogWarning(
                ex,
                "Holiday Collections' record of the tags it added was damaged, so it was moved to {Aside} and a new one started. Tags with its current prefix are still its own, but others it added before won't be removed automatically.",
                aside);
            return new SyncLedger { IsNew = true };
        }
    }

    // Takes a movie's tags that are exactly like the plugin's for its own, when there's no record to tell. Only then: with a
    // record, one that isn't on it is someone else's.
    public void Recognize(Guid movieId, IEnumerable<string> tags, IReadOnlySet<string> recognized)
    {
        if (IsNew && tags.Where(recognized.Contains).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } found)
        {
            Tags[movieId] = found;
        }
    }

    // For uninstalling, which can't wait for a running sync, so it has its own temporary file.
    public static void ForgetCompleted(string path)
    {
        if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject ledger)
        {
            ledger[nameof(CompletedBy)] = null;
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
