using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.HolidayCollections.Api;
using Jellyfin.Plugin.HolidayCollections.Configuration;
using Jellyfin.Plugin.HolidayCollections.Sync;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public class HolidayRulesTests
{
    private static readonly PluginConfiguration Defaults = new();
    private static readonly HolidayInfo Christmas = new() { Value = "christmas", Slug = "christmas", Label = "Christmas" };

    private static HolidayMovie Movie(int agree = 0, int disagree = 0, int? visuals = null, int? themes = null, int? tradition = null) =>
        new()
        {
            TmdbId = 1,
            Agree = agree,
            Disagree = disagree,
            Axes = new Dictionary<string, HolidayAxis>
            {
                ["visuals"] = new() { Score = visuals },
                ["themes"] = new() { Score = themes },
                ["tradition"] = new() { Score = tradition },
                ["vibe"] = new() { Score = 95 }, // never counts
            },
        };

    [Theory]
    [InlineData(3, 2, true)] // 60% of 5 votes
    [InlineData(2, 3, false)] // 40% of 5 votes
    [InlineData(59, 41, false)] // just under 60%
    public void EnoughVotesDecide(int agree, int disagree, bool expected)
    {
        // High scores don't rescue a movie voters rejected, and low ones don't sink one they accepted
        var score = expected ? 10 : 95;
        Assert.Equal(expected, HolidayRules.Qualifies(Movie(agree, disagree, score, score, score), Defaults));
    }

    [Theory]
    [InlineData(84, 74, 48, true)] // The Apartment for New Year's
    [InlineData(96, 38, 17, true)] // Love Hard for Christmas: hardly any customs
    [InlineData(50, 50, 50, true)]
    [InlineData(50, 50, 49, false)] // not rounded up
    [InlineData(77, 25, 44, false)] // Forrest Gump for New Year's: one scene
    [InlineData(100, 100, null, false)] // a missing score never counts
    [InlineData(null, null, null, false)]
    public void WithFewVotesTheScoresDecide(int? visuals, int? themes, int? tradition, bool expected)
    {
        Assert.Equal(expected, HolidayRules.Qualifies(Movie(agree: 2, disagree: 0, visuals, themes, tradition), Defaults));
        Assert.Equal(expected, HolidayRules.Qualifies(Movie(agree: 0, disagree: 4, visuals, themes, tradition), Defaults));
    }

    [Fact]
    public void WithoutScoresAFewVotesDontCount()
    {
        Assert.False(HolidayRules.Qualifies(new HolidayMovie { TmdbId = 1, Agree = 4 }, new PluginConfiguration { MinAverage = 0 }));
    }

    [Theory]
    [InlineData("2026-12-25", "2026-12-20", true)]
    [InlineData("2026-12-25", "2026-12-25", true)] // the day itself
    [InlineData("2026-12-25", "2026-11-25", true)] // exactly 30 days out
    [InlineData("2026-12-25", "2026-11-24", false)]
    [InlineData(null, "2026-12-20", false)]
    public void SeasonStartsThirtyDaysOut(string? nextDate, string today, bool expected)
    {
        var holiday = new HolidayInfo { Value = "christmas", Label = "Christmas", NextDate = nextDate };
        Assert.Equal(expected, InSeason(holiday, null, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("christmas", true)]
    [InlineData("valentines", false)] // an exception
    [InlineData("arbor-day", true)] // a holiday the site adds later is used automatically
    public void EveryHolidayExceptTheExceptions(string value, bool expected)
    {
        var config = new PluginConfiguration { HolidaySelection = HolidaySelection.AllExcept, ExcludedHolidays = ["valentines"], IncludedHolidays = ["arbor-day"] };
        Assert.Equal(expected, HolidayRules.IsWanted(new HolidayInfo { Value = value, Label = value }, config));
    }

    [Theory]
    [InlineData("christmas", true)]
    [InlineData("halloween", false)]
    [InlineData("valentines", false)] // only the picks count, whatever the exceptions list says
    [InlineData("arbor-day", false)] // a holiday the site adds later is left out
    public void OnlyThePickedHolidays(string value, bool expected)
    {
        var config = new PluginConfiguration { HolidaySelection = HolidaySelection.OnlyPicked, IncludedHolidays = ["christmas"], ExcludedHolidays = ["christmas"] };
        Assert.Equal(expected, HolidayRules.IsWanted(new HolidayInfo { Value = value, Label = value }, config));
    }

    [Fact]
    public void ByDefaultEveryHolidayIsUsedButTheCatchAll()
    {
        var config = new PluginConfiguration();
        Assert.True(HolidayRules.IsWanted(new HolidayInfo { Value = "christmas", Label = "Christmas" }, config));
        Assert.False(HolidayRules.IsWanted(new HolidayInfo { Value = "holiday", Label = "Holiday", Generic = true }, config));
    }

    [Fact]
    public void TheGenericHolidayIsNeverInSeason()
    {
        var holiday = new HolidayInfo { Value = "holiday", Label = "Holiday", Generic = true, NextDate = "2026-12-20" };
        Assert.False(InSeason(holiday, new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 20)));
    }

    [Theory]
    [InlineData(25, true)] // 8 PM in New York, already the 26th for the site
    [InlineData(26, false)] // the next day it's over
    public void TheHolidayItselfStaysInSeasonWhenTheSiteHasMovedOn(int day, bool expected)
    {
        var holiday = new HolidayInfo { Value = "christmas", Label = "Christmas", NextDate = "2027-12-25" };
        Assert.Equal(expected, InSeason(holiday, new DateOnly(2026, 12, 25), new DateOnly(2026, 12, day)));
    }

    private static bool InSeason(HolidayInfo holiday, DateOnly? known, DateOnly today) =>
        HolidayRules.IsInSeason(HolidayRules.DateOf(holiday, known, today), today, 30);

    [Fact]
    public void NamesFollowTheHolidayLabel()
    {
        var christmas = new HolidayInfo { Label = "Christmas" };
        var hanukkah = new HolidayInfo { Label = "Hanukkah" };
        Assert.Equal("iiahm: christmas movie", HolidayRules.TagFor(christmas, Defaults));
        Assert.Equal("Seasonal: Christmas & Hanukkah", HolidayRules.CollectionName([christmas, hanukkah]));
    }

    [Theory]
    [InlineData("iiahm:", "iiahm: christmas movie")]
    [InlineData(" Holiday - ", "Holiday - christmas movie")]
    [InlineData("a|b", "ab christmas movie")] // Jellyfin would split it at the |
    [InlineData("", "christmas movie")]
    [InlineData("  ", "christmas movie")]
    [InlineData(null, "christmas movie")]
    public void TagsStartWithThePrefix(string? prefix, string expected) =>
        Assert.Equal(expected, HolidayRules.TagFor(Christmas, new PluginConfiguration { TagPrefix = prefix! }));

    [Fact]
    public void ItsOwnTagsAreOnlyRecognizedByAPrefix()
    {
        Assert.Equal(
            ["iiahm: christmas movie", "iiahm: technically christmas", "iiahm: christmas vibes"],
            HolidayRules.RecognizedTags([Christmas], Defaults));
        Assert.Empty(HolidayRules.RecognizedTags([Christmas], new PluginConfiguration { TagPrefix = " " }));
    }

    private static HolidayMovie Shaped(int? visuals, int? themes, int? vibe)
    {
        var axes = new Dictionary<string, HolidayAxis>();
        void Add(string name, int? score)
        {
            if (score is int s)
            {
                axes[name] = new HolidayAxis { Score = s, Source = "guess" };
            }
        }

        Add("visuals", visuals);
        Add("themes", themes);
        Add("vibe", vibe);
        return new HolidayMovie { TmdbId = 1, Axes = axes };
    }

    [Theory]
    [InlineData(70, 63, 37, "iiahm: technically christmas")] // Die Hard: there's no mistaking the season, little festive feeling
    [InlineData(60, 10, 49, "iiahm: technically christmas")] // just inside both limits
    [InlineData(59, 10, 10, "")] // not enough of the holiday on screen
    [InlineData(93, 43, 91, "")] // Home Alone: festive, so not just technically
    [InlineData(45, 20, 90, "iiahm: christmas vibes")] // feels like it without showing it
    [InlineData(10, 18, 70, "iiahm: christmas vibes")] // just inside the limit
    [InlineData(10, 18, 69, "")]
    [InlineData(49, 50, 90, "")] // about the holiday, so more than a vibe
    [InlineData(50, 10, 90, "")] // shows the holiday, so more than a vibe
    [InlineData(10, 10, 10, "")]
    public void ShapeTagsFollowTheAxes(int visuals, int themes, int vibe, string expected)
    {
        Assert.Equal(expected, string.Join(",", HolidayRules.ShapeTagsFor(Shaped(visuals, themes, vibe), Christmas, Defaults)));
    }

    [Theory]
    [InlineData(null, 10, 37)] // a rule never matches on a missing axis
    [InlineData(70, 10, null)]
    [InlineData(10, null, 90)]
    public void AMissingAxisGivesNoShapeTag(int? visuals, int? themes, int? vibe)
    {
        Assert.Empty(HolidayRules.ShapeTagsFor(Shaped(visuals, themes, vibe), Christmas, Defaults));
    }

    [Fact]
    public void AnAxisWithoutAScoreCountsAsMissing()
    {
        var movie = new HolidayMovie
        {
            TmdbId = 1,
            Axes = new Dictionary<string, HolidayAxis>
            {
                ["visuals"] = new() { Score = 90 },
                ["themes"] = new() { Score = 10 },
                ["vibe"] = new() { Score = null },
            },
        };
        Assert.Empty(HolidayRules.ShapeTagsFor(movie, Christmas, Defaults));
    }

    [Fact]
    public void AMovieWithoutAxesGetsNoShapeTags()
    {
        Assert.Empty(HolidayRules.ShapeTagsFor(Movie(agree: 8), Christmas, Defaults));
    }

    [Fact]
    public void ShapeTagsFollowTheHolidayLabel()
    {
        var halloween = new HolidayInfo { Value = "halloween", Slug = "halloween", Label = "Halloween" };
        Assert.Equal(["iiahm: technically halloween"], HolidayRules.ShapeTagsFor(Shaped(80, 10, 20), halloween, Defaults).ToList());
        Assert.Equal(["iiahm: halloween vibes"], HolidayRules.ShapeTagsFor(Shaped(20, 10, 90), halloween, Defaults).ToList());
    }

    [Theory]
    [InlineData(true, true, "iiahm: technically christmas", "iiahm: christmas vibes")]
    [InlineData(true, false, "iiahm: technically christmas", "")]
    [InlineData(false, true, "", "iiahm: christmas vibes")]
    [InlineData(false, false, "", "")]
    public void EachKindOfShapeTagHasItsOwnSwitch(bool technically, bool vibes, string dieHard, string ghostbusters)
    {
        var config = new PluginConfiguration { EnableTechnicallyTags = technically, EnableVibesTags = vibes };
        Assert.Equal(dieHard, string.Join(",", HolidayRules.ShapeTagsFor(Shaped(70, 63, 37), Christmas, config)));
        Assert.Equal(ghostbusters, string.Join(",", HolidayRules.ShapeTagsFor(Shaped(45, 20, 90), Christmas, config)));
    }

    [Theory]
    [InlineData("R", "PG", "R", "G")]
    [InlineData("TV-14-L", "TV-14", "TV-14-L", "PG")]
    [InlineData("PG", "NR", null, "PG", "")]
    [InlineData("NR", null, "NR")]
    [InlineData("PG-13", "TV-14", "PG-13", "PG-13")]
    [InlineData(null, null, "")]
    public void TheCollectionGetsItsStrictestMoviesRating(string? expected, params string?[] ratings) =>
        Assert.Equal(expected, HolidayRules.StrictestRating(ratings, r => r switch
        {
            "G" => new ParentalRatingScore(0, 0),
            "PG" => new ParentalRatingScore(10, 0),
            "PG-13" or "TV-14" => new ParentalRatingScore(14, 0),
            "TV-14-L" => new ParentalRatingScore(14, 1),
            "R" => new ParentalRatingScore(17, 0),
            _ => null,
        }));
}
