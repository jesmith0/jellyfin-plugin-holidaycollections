using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Plugin.HolidayCollections.Api;
using Jellyfin.Plugin.HolidayCollections.Configuration;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// Decides which movies count for a holiday and which holidays are in season.
/// </summary>
public static class HolidayRules
{
    // Limits for the shape tags, chosen against the site's lists in December 2026. "Technically" at a visuals limit of
    // 60 takes in Lethal Weapon, Carol and Kiss Kiss Bang Bang, which 70 would leave out.
    private const int TechnicallyMinVisuals = 60;
    private const int TechnicallyMaxVibe = 50;
    private const int VibesMinVibe = 70;
    private const int VibesMaxVisuals = 50;
    private const int VibesMaxThemes = 50;

    // The axes that decide whether a movie counts when it has few votes: the holiday on screen, in the story and in its
    // customs. Vibe is left out, since a movie can feel like a holiday it has nothing to do with.
    private static readonly string[] _countingAxes = ["visuals", "themes", "tradition"];

    /// <summary>
    /// Whether a movie counts as a movie for the holiday. Enough verdict votes decide it either way. Otherwise it counts
    /// when its visuals, themes and tradition average high enough, whether people or the site's AI estimated them.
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

        // A movie missing one of the scores never counts. An average with decimals, so nothing is rounded up to the limit.
        var scores = _countingAxes.Select(axis => AxisScore(movie, axis)).ToList();
        return !scores.Contains(null) && scores.Average() >= config.MinAverage;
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
    /// The holiday's date to go by. The site's clock can be hours ahead of the server's, so on the evening of a holiday it
    /// may already give next year's date; a holiday known to be today stays today.
    /// </summary>
    /// <param name="holiday">The holiday.</param>
    /// <param name="known">The date remembered from earlier replies, if any.</param>
    /// <param name="today">Today's date on the server.</param>
    /// <returns>The date, or null when it has none.</returns>
    public static DateOnly? DateOf(HolidayInfo holiday, DateOnly? known, DateOnly today)
    {
        if (holiday.Generic)
        {
            return null;
        }

        if (known == today)
        {
            return today;
        }

        return DateOnly.TryParseExact(holiday.NextDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var next) ? next : null;
    }

    /// <summary>
    /// Whether a holiday's date falls within the next <paramref name="seasonDays"/> days, counting today.
    /// </summary>
    /// <param name="date">The holiday's date.</param>
    /// <param name="today">Today's date on the server.</param>
    /// <param name="seasonDays">How many days before the holiday its season starts.</param>
    /// <returns>True when the holiday is in season.</returns>
    public static bool IsInSeason(DateOnly? date, DateOnly today, int seasonDays) =>
        date?.DayNumber - today.DayNumber is int daysAway && daysAway >= 0 && daysAway <= seasonDays;

    /// <summary>
    /// The tag for movies that count for a holiday, such as "iiahm: christmas movie".
    /// </summary>
    /// <param name="holiday">The holiday.</param>
    /// <param name="config">The plugin's settings, which have the prefix.</param>
    /// <returns>The tag.</returns>
    public static string TagFor(HolidayInfo holiday, PluginConfiguration config) => Tag(holiday.Label + " movie", config);

    /// <summary>
    /// Every tag the plugin can give, to find its own by when the record of them is lost. Without a prefix it's none, since
    /// anyone could have added those; and not everything that starts with the prefix, which could be a word other tags use.
    /// </summary>
    /// <param name="holidays">All the site's holidays, including ones that are turned off.</param>
    /// <param name="config">The plugin's settings, which have the prefix.</param>
    /// <returns>The tags.</returns>
    public static IReadOnlySet<string> RecognizedTags(IEnumerable<HolidayInfo> holidays, PluginConfiguration config) =>
        PrefixOf(config).Length == 0
            ? new HashSet<string>()
            : holidays.SelectMany(h => new[] { TagFor(h, config), TechnicallyTagFor(h, config), VibesTagFor(h, config) }).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The shape tags a movie gets for a holiday: "technically christmas" when the holiday is on screen but the movie
    /// doesn't feel festive, like Die Hard, and "christmas vibes" when the movie feels like the holiday without showing
    /// it or being about it, like Ghostbusters for Halloween. Axis scores may be AI guesses: these tags describe what a
    /// movie is like rather than claim it counts for the holiday, and votes replace the guesses as they come in.
    /// </summary>
    /// <param name="movie">The movie's entry in the holiday's list.</param>
    /// <param name="holiday">The holiday.</param>
    /// <param name="config">The plugin's settings, which turn each kind of shape tag on or off and have the prefix.</param>
    /// <returns>The tags, none when an axis the rule needs is missing.</returns>
    public static IEnumerable<string> ShapeTagsFor(HolidayMovie movie, HolidayInfo holiday, PluginConfiguration config)
    {
        var visuals = AxisScore(movie, "visuals");
        var themes = AxisScore(movie, "themes");
        var vibe = AxisScore(movie, "vibe");

        if (config.EnableTechnicallyTags && visuals >= TechnicallyMinVisuals && vibe < TechnicallyMaxVibe)
        {
            yield return TechnicallyTagFor(holiday, config);
        }

        if (config.EnableVibesTags && vibe >= VibesMinVibe && visuals < VibesMaxVisuals && themes < VibesMaxThemes)
        {
            yield return VibesTagFor(holiday, config);
        }
    }

    /// <summary>
    /// The seasonal collection's name, such as "Seasonal: Christmas &amp; Hanukkah".
    /// </summary>
    /// <param name="holidays">The holidays in season, soonest first.</param>
    /// <returns>The name.</returns>
    public static string CollectionName(IEnumerable<HolidayInfo> holidays) =>
        "Seasonal: " + string.Join(" & ", holidays.Select(h => h.Label));

    private static string TechnicallyTagFor(HolidayInfo holiday, PluginConfiguration config) => Tag("technically " + holiday.Label, config);

    private static string VibesTagFor(HolidayInfo holiday, PluginConfiguration config) => Tag(holiday.Label + " vibes", config);

    // Lowercase, like the TMDb keywords that most of a library's tags are
#pragma warning disable CA1308 // It's for people to read, not to compare
    private static string Tag(string name, PluginConfiguration config) =>
        (PrefixOf(config) + " " + name.ToLowerInvariant()).TrimStart();
#pragma warning restore CA1308

    // Jellyfin keeps a movie's tags in one text with | between them, so one in a tag would split it
    private static string PrefixOf(PluginConfiguration config) =>
        (config.TagPrefix ?? string.Empty).Replace("|", string.Empty, StringComparison.Ordinal).Trim();

    // A missing axis reads as null, which fails every comparison, so a rule that needs it never matches
    private static int? AxisScore(HolidayMovie movie, string axis) =>
        movie.Axes is not null && movie.Axes.TryGetValue(axis, out var found) ? found?.Score : null;

    /// <summary>
    /// Picks the strictest of some movies' ratings. Ones Jellyfin doesn't know, such as "NR", only count when there are no
    /// others. Between equally strict ones from different countries, it's the most common.
    /// </summary>
    /// <param name="ratings">The movies' ratings.</param>
    /// <param name="scoreOf">Gives a rating's age, or null for an unknown one.</param>
    /// <returns>The rating, or null when no movie has one.</returns>
    public static string? StrictestRating(IEnumerable<string?> ratings, Func<string, ParentalRatingScore?> scoreOf) =>
        ratings
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .GroupBy(r => r!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Rating: g.Key, Count: g.Count(), Score: scoreOf(g.Key)))
            .OrderByDescending(r => r.Score?.Score ?? -1)
            .ThenByDescending(r => r.Score?.SubScore ?? 0)
            .ThenByDescending(r => r.Count)
            .ThenBy(r => r.Rating, StringComparer.Ordinal)
            .Select(r => r.Rating)
            .FirstOrDefault();

    /// <summary>
    /// Writes the "Seasonal" collection's description.
    /// </summary>
    /// <param name="inSeason">The holidays in season, soonest first.</param>
    /// <returns>The description.</returns>
    public static string CollectionOverview(IReadOnlyList<HolidayInfo> inSeason) =>
        $"The movies in your library that count for {string.Join(" or ", inSeason.Select(h => h.Label))}, according to isitaholidaymovie.com. The Holiday Collections plugin keeps this collection up to date and changes it with the holidays.";
}
