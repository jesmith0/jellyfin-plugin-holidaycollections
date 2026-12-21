using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Plugin.HolidayMeter.Api;
using Jellyfin.Plugin.HolidayMeter.Configuration;

namespace Jellyfin.Plugin.HolidayMeter.Sync;

/// <summary>
/// Decides which movies count for a holiday and which holidays are in season.
/// </summary>
public static class HolidayRules
{
    /// <summary>
    /// The start of every name the seasonal collection takes.
    /// </summary>
    public const string CollectionPrefix = "In season: ";

    // Score sources that include people's answers. Anything else, including a source the plugin doesn't know yet, is
    // treated as an AI estimate.
    private static readonly string[] _answeredSources = ["votes", "mixed"];

    /// <summary>
    /// Whether a movie counts as a movie for the holiday. Enough verdict votes decide it either way. Otherwise a high
    /// score counts, but only when people answered its questions: an AI guess alone never does.
    /// </summary>
    /// <param name="movie">The movie's entry in the holiday's list.</param>
    /// <param name="config">The plugin's settings.</param>
    /// <returns>True when the movie counts.</returns>
    public static bool Qualifies(HolidayMovie movie, PluginConfiguration config)
    {
        var votes = movie.Agree + movie.Disagree;
        if (votes >= config.MinVotes && votes > 0)
        {
            return movie.Agree * 100 >= config.MinAgreePercent * votes;
        }

        return movie.Score is int score
            && score >= config.MinScore
            && _answeredSources.Contains(movie.ScoreSource, StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether the admin wants the holiday: every holiday but the exceptions, or only the ones picked. The catch-all
    /// "holiday" is never used, since it has no list of its own.
    /// </summary>
    /// <param name="holiday">The holiday.</param>
    /// <param name="config">The plugin's settings.</param>
    /// <returns>True when the plugin should use the holiday.</returns>
    public static bool IsWanted(HolidayInfo holiday, PluginConfiguration config)
    {
        if (holiday.Generic)
        {
            return false;
        }

        return config.HolidaySelection == HolidaySelection.OnlyPicked
            ? config.IncludedHolidays.Contains(holiday.Value, StringComparer.Ordinal)
            : !config.ExcludedHolidays.Contains(holiday.Value, StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether the holiday falls within the next <paramref name="seasonDays"/> days, counting today.
    /// </summary>
    /// <param name="holiday">The holiday.</param>
    /// <param name="today">Today's date on the server.</param>
    /// <param name="seasonDays">How many days before the holiday its season starts.</param>
    /// <returns>True when the holiday is in season.</returns>
    public static bool IsInSeason(HolidayInfo holiday, DateOnly today, int seasonDays)
    {
        if (holiday.Generic
            || !DateOnly.TryParseExact(holiday.NextDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var next))
        {
            return false;
        }

        var daysAway = next.DayNumber - today.DayNumber;
        return daysAway >= 0 && daysAway <= seasonDays;
    }

    /// <summary>
    /// The tag for movies that count for a holiday, such as "Christmas movie".
    /// </summary>
    /// <param name="holiday">The holiday.</param>
    /// <returns>The tag.</returns>
    public static string TagFor(HolidayInfo holiday) => holiday.Label + " movie";

    /// <summary>
    /// The seasonal collection's name, such as "In season: Christmas &amp; Hanukkah".
    /// </summary>
    /// <param name="holidays">The holidays in season, soonest first.</param>
    /// <returns>The name.</returns>
    public static string CollectionName(IEnumerable<HolidayInfo> holidays) =>
        CollectionPrefix + string.Join(" & ", holidays.Select(h => h.Label));

    /// <summary>
    /// Whether a collection's name is one the seasonal collection takes, such as "In season: Halloween".
    /// </summary>
    /// <param name="name">The collection's name.</param>
    /// <returns>True when it is.</returns>
    public static bool IsSeasonCollectionName(string? name) =>
        name is not null && name.StartsWith(CollectionPrefix, StringComparison.Ordinal) && name.Length > CollectionPrefix.Length;
}
