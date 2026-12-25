using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.HolidayCollections.Api;
using Jellyfin.Plugin.HolidayCollections.Voting;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public class BallotRulesTests
{
    private static readonly Guid _a = Guid.NewGuid();
    private static readonly Guid _b = Guid.NewGuid();

    private static HolidaySeason Season(string label = "Christmas", string? emoji = "🎄", string date = "2026-12-25") =>
        new("key", "slug", label, emoji, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture));

    private static DateOnly Day(string date) => DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture);

    private static HolidayInfo FromSite(string? next, string value = "christmas") => new() { Value = value, Slug = value, Label = "Christmas", NextDate = next };

    private static Dictionary<string, SentVote> Sent(string id, bool agree, Guid item, bool rejected = false, bool resend = false) =>
        new() { [id] = new SentVote { Agree = agree, ItemId = item, RejectedAt = rejected ? DateTime.UtcNow : null, Resend = resend } };

    private static List<VoteChange> Plan(BallotItem[] yes, BallotItem[] no, Dictionary<string, SentVote>? sent = null, bool inLibrary = true, bool? noIsNewer = null) =>
        BallotRules.Plan(yes, no, sent ?? [], _ => inLibrary, (_, _) => noIsNewer);

    [Theory]
    [InlineData("Christmas", "🎄", true, "🎄 Vote: a Christmas movie")]
    [InlineData("Christmas", "🎄", false, "🎄 Vote: not a Christmas movie")]
    [InlineData("Easter", null, true, "Vote: an Easter movie")]
    [InlineData("Easter", "", false, "Vote: not an Easter movie")]
    public void NamesPlaylists(string label, string? emoji, bool agree, string expected) =>
        Assert.Equal(expected, BallotRules.PlaylistName(Season(label, emoji), agree));

    [Theory]
    [InlineData("2026-11-24", false)]
    [InlineData("2026-11-25", true)]
    [InlineData("2026-12-25", true)]
    [InlineData("2027-01-01", true)]
    [InlineData("2027-01-02", false)]
    public void PlaylistsStayAWeekAfterTheHoliday(string today, bool expected) =>
        Assert.Equal(expected, BallotRules.IsVotingSeason(Season(), Day(today), 30));

    [Theory]
    [InlineData("2026-12-25", "2026-12-25")]
    [InlineData("2026-12-26", "2026-12-25")]
    [InlineData("2027-01-01", "2026-12-25")]
    [InlineData("2027-01-02", "2027-12-25")]
    public void KeepsThisYearsDateThroughTheLastWeek(string today, string expected)
    {
        var known = new Dictionary<string, HolidaySeason> { ["christmas"] = Season() };
        var next = today == "2026-12-25" ? "2026-12-25" : "2027-12-25";
        Assert.Equal(Day(expected), BallotRules.UpdateSeasons(known, [FromSite(next)], Day(today))["christmas"].Date);
    }

    [Fact]
    public void KeepsTodaysHolidayWhenTheSiteIsAlreadyOnTomorrow()
    {
        // 8 PM on December 25 in New York is December 26 for the site
        var known = new Dictionary<string, HolidaySeason> { ["christmas"] = Season() };
        Assert.Equal(Day("2026-12-25"), BallotRules.UpdateSeasons(known, [FromSite("2027-12-25")], Day("2026-12-25"))["christmas"].Date);
    }

    [Fact]
    public void FollowsADateTheSiteCorrects()
    {
        var known = new Dictionary<string, HolidaySeason> { ["christmas"] = Season(date: "2026-12-24") };
        Assert.Equal(Day("2026-12-25"), BallotRules.UpdateSeasons(known, [FromSite("2026-12-25")], Day("2026-12-01"))["christmas"].Date);
    }

    [Fact]
    public void SkipsHolidaysWithoutADateAndDropsRemovedOnes()
    {
        var known = new Dictionary<string, HolidaySeason> { ["gone"] = Season() };
        Assert.Empty(BallotRules.UpdateSeasons(known, [FromSite(null), new HolidayInfo { Value = "holiday", Generic = true, NextDate = "2026-12-25" }], Day("2026-12-01")));
    }

    [Fact]
    public void AddingAMovieVotes()
    {
        var changes = Plan([new(_a, "1")], [new(_b, "2")]);
        Assert.Equal([new(VoteChangeKind.Cast, "1", true, _a, false), new(VoteChangeKind.Cast, "2", false, _b, false)], changes);
    }

    [Fact]
    public void NothingChangedSendsNothing() => Assert.Empty(Plan([new(_a, "1")], [], Sent("1", true, _a)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddingToTheOtherPlaylistChangesTheVote(bool before)
    {
        var change = Assert.Single(Plan([new(_a, "1")], [new(_a, "1")], Sent("1", before, _a)));
        Assert.Equal(new VoteChange(VoteChangeKind.Cast, "1", !before, _a, true), change);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NewInBothTakesTheLastChangedPlaylist(bool noIsNewer)
    {
        var change = Assert.Single(Plan([new(_a, "1")], [new(_a, "1")], noIsNewer: noIsNewer));
        Assert.Equal(!noIsNewer, change.Agree);
        Assert.True(change.RemoveFromOther);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangingTheirMindTwiceKeepsTheLastAnswer(bool before)
    {
        // Moved to the other playlist, then added back to the first
        var change = Assert.Single(Plan([new(_a, "1")], [new(_a, "1")], Sent("1", before, _a), noIsNewer: !before));
        Assert.Equal(new VoteChange(VoteChangeKind.Cast, "1", before, _a, true), change);
    }

    [Theory]
    [InlineData(true, 1, true, 2, true)]
    [InlineData(true, 2, true, 1, false)]
    [InlineData(false, 1, true, 2, true)] // others were added to yes after it, but all before no's last
    [InlineData(true, 2, false, 1, false)]
    [InlineData(false, 2, true, 1, null)] // yes got another movie since: can't tell
    [InlineData(true, 1, false, 2, null)]
    [InlineData(true, null, true, 1, null)]
    public void TellsWhichPlaylistAMovieWasAddedToLast(bool lastInYes, int? yesAdded, bool lastInNo, int? noAdded, bool? expected)
    {
        static DateTime? At(int? minute) => minute is int m ? new DateTime(2026, 12, 20, 12, m, 0, DateTimeKind.Utc) : null;
        Assert.Equal(expected, BallotRules.NoIsNewer(lastInYes, At(yesAdded), lastInNo, At(noAdded)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("soon")]
    public void KeepsTheKnownDateWhenTheSiteStopsGivingOne(string? next)
    {
        var known = new Dictionary<string, HolidaySeason> { ["christmas"] = Season() };
        Assert.Equal(Day("2026-12-25"), BallotRules.UpdateSeasons(known, [FromSite(next)], Day("2026-12-20"))["christmas"].Date);
    }

    [Fact]
    public void MovingChangesTheVoteOnce()
    {
        var change = Assert.Single(Plan([], [new(_a, "1")], Sent("1", true, _a)));
        Assert.Equal(new VoteChange(VoteChangeKind.Cast, "1", false, _a, false), change);
    }

    [Fact]
    public void RemovingTakesTheVoteBack() =>
        Assert.Equal(VoteChangeKind.TakeBack, Assert.Single(Plan([], [], Sent("1", true, _a))).Kind);

    [Fact]
    public void DeletingTheMovieFromTheLibraryKeepsTheVote() =>
        Assert.Equal(VoteChangeKind.Forget, Assert.Single(Plan([], [], Sent("1", true, _a), inLibrary: false)).Kind);

    [Fact]
    public void LosingItsTmdbIdKeepsTheVote() => Assert.Empty(Plan([new(_a, null)], [], Sent("1", true, _a)));

    [Fact]
    public void CorrectingTheMatchMovesTheVote()
    {
        var changes = Plan([new(_a, "2")], [], Sent("1", true, _a));
        Assert.Equal([(VoteChangeKind.Cast, "2"), (VoteChangeKind.TakeBack, "1")], changes.Select(c => (c.Kind, c.TmdbId)));
    }

    [Fact]
    public void TwoCopiesAreOneVote() => Assert.Single(Plan([new(_a, "1"), new(_b, "1")], []));

    [Fact]
    public void ARefusedMovieIsntSentAgainOrTakenBack()
    {
        Assert.Empty(Plan([new(_a, "1")], [], Sent("1", true, _a, rejected: true)));
        Assert.Equal(VoteChangeKind.Forget, Assert.Single(Plan([], [], Sent("1", true, _a, rejected: true))).Kind);
    }

    [Fact]
    public void LinkingAgainSendsVotesAgain() =>
        Assert.Equal(VoteChangeKind.Cast, Assert.Single(Plan([new(_a, "1")], [], Sent("1", true, _a, resend: true))).Kind);

    [Fact]
    public void ADeletedPlaylistTakesNothingBackAndTheOtherStillVotes()
    {
        var sent = Sent("1", true, _a);
        var change = Assert.Single(Plan([.. BallotRules.Remembered(sent, true)], [new(_b, "2")], sent));
        Assert.Equal(new VoteChange(VoteChangeKind.Cast, "2", false, _b, false), change);
        // Its movie added to the other one is a changed answer
        change = Assert.Single(Plan([.. BallotRules.Remembered(sent, true)], [new(_a, "1")], sent));
        Assert.Equal((VoteChangeKind.Cast, false), (change.Kind, change.Agree));
    }

    [Fact]
    public void ForgetsOnlyVotesWhoseMoviesDidntComeBack()
    {
        var sent = Sent("1", true, _a);
        sent["2"] = new SentVote { Agree = true, ItemId = _b };
        sent["3"] = new SentVote { Agree = false, ItemId = _b };
        BallotRules.ForgetMissing(sent, true, [new(_a, null)]);
        Assert.Equal(["1", "3"], sent.Keys.Order());
    }

    [Fact]
    public void LinkLabelsFitTheSitesLimit()
    {
        Assert.Equal("Jellyfin · Sam on living-room", BallotRules.LinkLabel("Sam", "living-room"));
        foreach (var padding in Enumerable.Range(20, 30))
        {
            var label = BallotRules.LinkLabel(new string('x', padding) + "🎄🎄🎄🎄🎄🎄🎄🎄🎄🎄🎄🎄", "server");
            Assert.True(label.Length <= 60, label);
            Assert.False(label.Any(c => char.IsSurrogate(c)) && !IsWellFormed(label), label);
        }
    }

    private static bool IsWellFormed(string text) =>
        text.EnumerateRunes().All(r => r.Value != 0xFFFD);
}
