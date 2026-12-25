using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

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

    /// <summary>Gets or sets the ones of all these that weren't on the server at the last run, such as on an offline drive.</summary>
    public HashSet<Guid> Missing { get; set; } = [];

    /// <summary>Gets or sets the TMDb ids of what people changed: a replaced file is a new movie to Jellyfin.</summary>
    public Dictionary<Guid, string> TmdbIds { get; set; } = [];

    /// <summary>Gets or sets the holidays in season at the last run. Changes noticed now were made since then.</summary>
    public List<string> Season { get; set; } = [];

    // Works out what people changed since the last run, and what's left for the plugin to change. Library is every movie on
    // the server with its TMDb id. People can add other things than movies too, so whether one exists is asked separately.
    public (List<Guid> ToAdd, List<Guid> ToRemove) Plan(
        HashSet<Guid> current,
        HashSet<Guid> wanted,
        IReadOnlyDictionary<Guid, string?> library,
        Func<Guid, bool> exists,
        List<string> season)
    {
        var madeIn = Season.Count > 0 ? Season : season;
        Season = season;
        Given.UnionWith(Adding.Concat(Missing).Where(g => current.Contains(g) && !AddedByHand.ContainsKey(g)));

        // Nobody took these out: they were never added, or were gone from the server for a while
        var excused = Adding.Concat(Missing).ToHashSet();
        FollowReplaced(RemovedByHand);
        excused.UnionWith(FollowReplaced(AddedByHand));

        foreach (var id in Given.Concat(AddedByHand.Keys).Where(g => TakenOut(g) && wanted.Contains(g)))
        {
            RemovedByHand.TryAdd(id, madeIn);
        }

        foreach (var id in AddedByHand.Keys.Where(TakenOut).ToList())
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

        Missing = Missing.Concat(Given).Concat(AddedByHand.Keys).Where(g => !exists(g)).ToHashSet();
        Given.IntersectWith(current);
        TmdbIds = AddedByHand.Keys.Concat(RemovedByHand.Keys).Distinct()
            .Select(g => (Id: g, Tmdb: library.GetValueOrDefault(g) ?? TmdbIds.GetValueOrDefault(g)))
            .Where(m => m.Tmdb is not null)
            .ToDictionary(m => m.Id, m => m.Tmdb!);

        var toAdd = wanted.Concat(AddedByHand.Keys.Where(exists)).Where(g => !current.Contains(g) && !RemovedByHand.ContainsKey(g)).Distinct().ToList();
        Adding = [.. toAdd];
        return (toAdd, Given.Where(g => !wanted.Contains(g)).ToList());

        bool TakenOut(Guid id) => !current.Contains(id) && !excused.Contains(id) && exists(id);

        List<Guid> Expired(Dictionary<Guid, List<string>> changes) =>
            changes.Where(c => !c.Value.Intersect(season, StringComparer.Ordinal).Any()).Select(c => c.Key).ToList();

        // Moves a change to the same movie's new file, unless another copy of it is in the collection already.
        List<Guid> FollowReplaced(Dictionary<Guid, List<string>> changes)
        {
            var followed = new List<Guid>();
            foreach (var id in changes.Keys.Where(g => !exists(g) && TmdbIds.ContainsKey(g)).ToList())
            {
                var copies = library.Where(m => string.Equals(m.Value, TmdbIds[id], StringComparison.Ordinal)).Select(m => m.Key).ToList();
                if (copies.Count > 0 && !copies.Exists(c => current.Contains(c) || changes.ContainsKey(c)))
                {
                    changes[copies[0]] = changes[id];
                    changes.Remove(id);
                    followed.Add(copies[0]);
                }
            }

            return followed;
        }
    }

    // Once the plan is carried out.
    public void Done(IEnumerable<Guid> removed)
    {
        Given.UnionWith(Adding.Where(g => !AddedByHand.ContainsKey(g)));
        Given.ExceptWith(removed);
        Adding = [];
    }
}
