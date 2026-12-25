using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Plugin.HolidayCollections.Api;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// Decides when voting playlists exist, what they're called, and which votes a change to them casts.
/// </summary>
internal static class BallotRules
{
    /// <summary>
    /// How long the playlists stay after the holiday, so people can vote on what they watched that day.
    /// </summary>
    public const int DaysAfter = 7;

    /// <summary>
    /// How long votes that couldn't be sent wait after the season, so the person can link again and send them.
    /// </summary>
    public const int DaysToKeepUnsent = 30;

    // The site's limit, counted as JavaScript does, which is how .NET counts too
    private const int MaxLabelLength = 60;

    // The playlist's name: "🎄 Vote: a Christmas movie" or "🎄 Vote: not a Christmas movie".
    public static string PlaylistName(HolidaySeason holiday, bool agree)
    {
        var article = "AEIOU".Contains(holiday.Label[0], StringComparison.OrdinalIgnoreCase) ? "an" : "a";
        var emoji = string.IsNullOrWhiteSpace(holiday.Emoji) ? string.Empty : holiday.Emoji + " ";
        return $"{emoji}Vote: {(agree ? string.Empty : "not ")}{article} {holiday.Label} movie";
    }

    // Whether the holiday's playlists should exist: from the start of its season until a week after the day itself.
    public static bool IsVotingSeason(HolidaySeason holiday, DateOnly today, int seasonDays) =>
        today.DayNumber >= holiday.Date.DayNumber - seasonDays && today.DayNumber <= holiday.Date.DayNumber + DaysAfter;

    // The holidays to remember from the site's latest list. The site moves on to next year's date the day after a
    // holiday, so this year's is kept until its last week is over.
    public static Dictionary<string, HolidaySeason> UpdateSeasons(
        IReadOnlyDictionary<string, HolidaySeason> known,
        IEnumerable<HolidayInfo> fromSite,
        DateOnly today)
    {
        var seasons = new Dictionary<string, HolidaySeason>(StringComparer.Ordinal);
        foreach (var h in fromSite.Where(h => !h.Generic))
        {
            var old = known.GetValueOrDefault(h.Value);
            // From the day itself: the site's clock can be hours ahead, and already on next year's date that evening
            var inLastWeek = old is not null && old.Date <= today && today.DayNumber <= old.Date.DayNumber + DaysAfter;
            if (inLastWeek)
            {
                seasons[h.Value] = new HolidaySeason(h.Value, h.Slug, h.Label, h.Emoji, old!.Date);
            }
            else if (DateOnly.TryParseExact(h.NextDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var next))
            {
                seasons[h.Value] = new HolidaySeason(h.Value, h.Slug, h.Label, h.Emoji, next);
            }
            else if (old is not null)
            {
                // Still listed but without a date it can use: the last one known is better than closing the playlists
                seasons[h.Value] = old;
            }
        }

        return seasons;
    }

    // Whether a movie in both playlists was added to the no playlist last, or null when that can't be told. Jellyfin adds
    // movies at the end and keeps only when each playlist last got one, so that time is the movie's own if it's at the end.
    public static bool? NoIsNewer(bool lastInYes, DateTime? yesAdded, bool lastInNo, DateTime? noAdded)
    {
        if (lastInNo && noAdded > yesAdded)
        {
            return true;
        }

        return lastInYes && yesAdded > noAdded ? false : null;
    }

    // What to tell the site, given what's in the two playlists now and what it was told before.
    public static List<VoteChange> Plan(
        IReadOnlyCollection<BallotItem> yes,
        IReadOnlyCollection<BallotItem> no,
        IReadOnlyDictionary<string, SentVote> sent,
        Func<Guid, bool> inLibrary,
        Func<Guid, Guid, bool?> noIsNewer)
    {
        // The library can hold two copies of a movie; they're one vote
        static Dictionary<string, Guid> ByMovie(IEnumerable<BallotItem> items) =>
            items.Where(i => !string.IsNullOrEmpty(i.TmdbId))
                .GroupBy(i => i.TmdbId!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().ItemId, StringComparer.Ordinal);

        var yesMovies = ByMovie(yes);
        var noMovies = ByMovie(no);
        var unidentified = yes.Concat(no).Where(i => string.IsNullOrEmpty(i.TmdbId)).Select(i => i.ItemId).ToHashSet();
        var changes = new List<VoteChange>();

        foreach (var id in yesMovies.Keys.Union(noMovies.Keys, StringComparer.Ordinal))
        {
            var before = sent.GetValueOrDefault(id);
            var inYes = yesMovies.TryGetValue(id, out var yesItem);
            var inBoth = noMovies.TryGetValue(id, out var noItem) && inYes;
            // In both, the one it was added to last is the answer; if that can't be told, the one it wasn't in before
            var agree = inBoth ? !(noIsNewer(yesItem, noItem) ?? before?.Agree ?? false) : inYes;
            if (inBoth || before is null || before.Agree != agree || before.Resend)
            {
                changes.Add(new VoteChange(VoteChangeKind.Cast, id, agree, agree ? yesItem : noItem, inBoth));
            }
        }

        foreach (var (id, vote) in sent)
        {
            // An item that lost its TMDb id, as during a metadata refresh, is still in the playlist
            if (yesMovies.ContainsKey(id) || noMovies.ContainsKey(id) || unidentified.Contains(vote.ItemId))
            {
                continue;
            }

            // A movie deleted from the library leaves its playlists too, but nobody took the vote back
            var takenBack = vote.RejectedAt is null && inLibrary(vote.ItemId);
            changes.Add(new VoteChange(takenBack ? VoteChangeKind.TakeBack : VoteChangeKind.Forget, id, vote.Agree, vote.ItemId, false));
        }

        return changes;
    }

    // The movies a deleted playlist held, going by the votes sent from it.
    public static List<BallotItem> Remembered(IReadOnlyDictionary<string, SentVote> sent, bool agree) =>
        sent.Where(v => v.Value.Agree == agree).Select(v => new BallotItem(v.Value.ItemId, v.Key)).ToList();

    // Stops tracking votes whose movies aren't in the playlist that was made again for them.
    public static void ForgetMissing(IDictionary<string, SentVote> sent, bool agree, IReadOnlyCollection<BallotItem> items)
    {
        var missing = sent
            .Where(v => v.Value.Agree == agree && !items.Any(i => i.ItemId.Equals(v.Value.ItemId) || string.Equals(i.TmdbId, v.Key, StringComparison.Ordinal)))
            .Select(v => v.Key)
            .ToList();
        foreach (var id in missing)
        {
            sent.Remove(id);
        }
    }

    // The name the link has on the site, such as "Jellyfin · Sam on living-room", cut to the site's limit.
    public static string LinkLabel(string userName, string serverName)
    {
        var label = $"Jellyfin · {userName} on {serverName}";
        if (label.Length <= MaxLabelLength)
        {
            return label;
        }

        // Never cut an emoji in half
        var end = char.IsHighSurrogate(label[MaxLabelLength - 2]) ? MaxLabelLength - 2 : MaxLabelLength - 1;
        return label[..end].TrimEnd() + "…";
    }
}
