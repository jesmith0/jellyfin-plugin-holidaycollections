using System;
using Jellyfin.Plugin.HolidayMeter.Api;
using Jellyfin.Plugin.HolidayMeter.Configuration;
using Jellyfin.Plugin.HolidayMeter.Sync;
using Xunit;

namespace Jellyfin.Plugin.HolidayMeter.Tests;

public class HolidayRulesTests
{
    private static readonly PluginConfiguration Defaults = new();

    private static HolidayMovie Movie(int agree = 0, int disagree = 0, int? score = null, string? source = null) =>
        new() { TmdbId = 1, Agree = agree, Disagree = disagree, Score = score, ScoreSource = source };

    [Theory]
    [InlineData(3, 2, true)] // 60% of 5 votes
    [InlineData(2, 3, false)] // 40% of 5 votes
    [InlineData(59, 41, false)] // just under 60%
    public void EnoughVotesDecide(int agree, int disagree, bool expected)
    {
        // A high score doesn't rescue a movie voters rejected, and a low one doesn't sink one they accepted
        Assert.Equal(expected, HolidayRules.Qualifies(Movie(agree, disagree, score: expected ? 10 : 95, source: "votes"), Defaults));
    }

    [Theory]
    [InlineData(70, "votes", true)]
    [InlineData(70, "mixed", true)]
    [InlineData(69, "votes", false)]
    [InlineData(95, "guess", false)] // an AI estimate alone never counts
    [InlineData(95, null, false)] // a source left out is treated as an estimate
    [InlineData(95, "ai", false)] // so is one the plugin doesn't know yet
    [InlineData(95, "Votes", false)]
    [InlineData(null, null, false)]
    public void WithFewVotesTheScoreDecides(int? score, string? source, bool expected)
    {
        Assert.Equal(expected, HolidayRules.Qualifies(Movie(agree: 2, disagree: 0, score: score, source: source), Defaults));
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
        Assert.Equal(expected, HolidayRules.IsInSeason(holiday, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture), 30));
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
        Assert.False(HolidayRules.IsInSeason(holiday, new DateOnly(2026, 12, 20), 30));
    }

    [Fact]
    public void NamesFollowTheHolidayLabel()
    {
        var christmas = new HolidayInfo { Label = "Christmas" };
        var hanukkah = new HolidayInfo { Label = "Hanukkah" };
        Assert.Equal("Christmas movie", HolidayRules.TagFor(christmas));
        Assert.Equal("In season: Christmas & Hanukkah", HolidayRules.CollectionName([christmas, hanukkah]));
    }

    [Theory]
    [InlineData("In season: Christmas", true)]
    [InlineData("In season: Christmas & Hanukkah", true)]
    [InlineData("In season: ", false)]
    [InlineData("in season: Christmas", false)]
    [InlineData("Christmas favourites", false)]
    [InlineData(null, false)]
    public void RecognisesSeasonCollectionNames(string? name, bool expected)
    {
        Assert.Equal(expected, HolidayRules.IsSeasonCollectionName(name));
    }
}
