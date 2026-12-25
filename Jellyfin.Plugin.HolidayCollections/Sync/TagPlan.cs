using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// What a sync does to one movie's tags.
/// </summary>
/// <param name="Tags">The tags the movie should have.</param>
/// <param name="Owned">The ones of those that are the plugin's.</param>
/// <param name="Touched">The plugin's tags from before and after, to keep on record until the movie is saved.</param>
/// <param name="Changed">Whether the movie has to be saved.</param>
internal sealed record TagPlan(List<string> Tags, List<string> Owned, List<string> Touched, bool Changed)
{
    // Tags are the plugin's when they're on record. With a prefix, its own exact tags are too, so they don't stay for good if
    // the record is lost. Not everything that starts with the prefix: someone could set it to a word their other tags use.
    public static TagPlan For(IReadOnlyList<string> current, IReadOnlyList<string> recorded, IReadOnlyList<string> wanted, IReadOnlySet<string> recognized)
    {
        var owned = recorded.Concat(current.Where(recognized.Contains)).Distinct(StringComparer.Ordinal).ToList();
        var toRemove = owned.Except(wanted, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var tags = current.Where(t => !toRemove.Contains(t)).ToList();

        // Jellyfin ignores case in tags. One already there that isn't the plugin's belongs to someone else, so it isn't
        // recorded as the plugin's. Compared after removing, as an old tag can differ from its new one only in case.
        var toAdd = wanted.Where(t => !tags.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();
        tags.AddRange(toAdd);
        return new TagPlan(
            tags,
            owned.Intersect(wanted, StringComparer.Ordinal).Union(toAdd, StringComparer.Ordinal).ToList(),
            owned.Union(toAdd, StringComparer.Ordinal).ToList(),
            toAdd.Count > 0 || toRemove.Count > 0);
    }
}
