using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.HolidayMeter.Sync;

/// <summary>
/// Which of the collection's movies the plugin put there, and which ones people added or took out themselves. Their changes
/// last as long as one of the holidays that were in season at the time.
/// </summary>
internal sealed class CollectionMovies
{
    /// <summary>Gets or sets the movies the plugin added.</summary>
    public HashSet<Guid> Given { get; set; } = [];

    /// <summary>Gets or sets the movies it was about to add. If that was cut short, nobody took out the missing ones.</summary>
    public HashSet<Guid> Adding { get; set; } = [];

    /// <summary>Gets or sets what people added, with the holidays in season then.</summary>
    public Dictionary<Guid, List<string>> AddedByHand { get; set; } = [];

    /// <summary>Gets or sets what people took out, with the holidays in season then.</summary>
    public Dictionary<Guid, List<string>> RemovedByHand { get; set; } = [];

    /// <summary>Gets or sets the holidays in season at the last run. Changes noticed now were made since then.</summary>
    public List<string> Season { get; set; } = [];

    // Works out what people changed since the last run, and what's left for the plugin to change. Library is every movie on
    // the server: one that's gone from it wasn't taken out by anyone.
    public (List<Guid> ToAdd, List<Guid> ToRemove) Plan(HashSet<Guid> current, HashSet<Guid> wanted, HashSet<Guid> library, List<string> season)
    {
        var madeIn = Season.Count > 0 ? Season : season;
        Season = season;
        Given.UnionWith(Adding.Where(current.Contains));

        foreach (var id in Given.Concat(AddedByHand.Keys).Where(g => !current.Contains(g) && wanted.Contains(g) && library.Contains(g)))
        {
            RemovedByHand.TryAdd(id, madeIn);
        }

        foreach (var id in AddedByHand.Keys.Where(g => !current.Contains(g)).ToList())
        {
            AddedByHand.Remove(id);
        }

        foreach (var id in current.Where(g => !Given.Contains(g)))
        {
            AddedByHand.TryAdd(id, madeIn);
        }

        // After its season, what someone added is treated like the rest
        foreach (var id in Expired(AddedByHand))
        {
            AddedByHand.Remove(id);
            Given.Add(id);
        }

        foreach (var id in Expired(RemovedByHand).Concat(RemovedByHand.Keys.Where(current.Contains)).ToList())
        {
            RemovedByHand.Remove(id);
        }

        Given.IntersectWith(current);
        var toAdd = wanted.Where(g => !current.Contains(g) && !RemovedByHand.ContainsKey(g)).ToList();
        Adding = [.. toAdd];
        return (toAdd, Given.Where(g => !wanted.Contains(g)).ToList());

        List<Guid> Expired(Dictionary<Guid, List<string>> changes) =>
            changes.Where(c => !c.Value.Intersect(season, StringComparer.Ordinal).Any()).Select(c => c.Key).ToList();
    }

    // Once the plan is carried out.
    public void Done(IEnumerable<Guid> removed)
    {
        Given.UnionWith(Adding);
        Given.ExceptWith(removed);
        Adding = [];
    }
}
