using System.Collections.Generic;
using Jellyfin.Plugin.HolidayCollections.Sync;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public class TagPlanTests
{
    private const string Movie = "iiahm: christmas movie";
    private const string Vibes = "iiahm: christmas vibes";
    private static readonly HashSet<string> _recognized = [Movie, Vibes];
    private static readonly HashSet<string> _none = [];

    [Fact]
    public void AddsItsTagsAndLeavesTheRest()
    {
        var plan = TagPlan.For(["heist"], [], [Movie], _recognized);
        Assert.Equal(["heist", Movie], plan.Tags);
        Assert.Equal([Movie], plan.Owned);
        Assert.True(plan.Changed);
        Assert.False(TagPlan.For(plan.Tags, plan.Owned, [Movie], _recognized).Changed);
    }

    [Fact]
    public void ANewPrefixReplacesTheOldTags()
    {
        var plan = TagPlan.For(["heist", "Christmas movie"], ["Christmas movie"], [Movie], _recognized);
        Assert.Equal(["heist", Movie], plan.Tags);
        Assert.Equal([Movie], plan.Owned);
        Assert.Equal(["Christmas movie", Movie], plan.Touched);
    }

    [Fact]
    public void ATagThatOnlyChangesItsCaseIsReplacedAtOnce()
    {
        var plan = TagPlan.For(["Christmas movie"], ["Christmas movie"], ["christmas movie"], _none);
        Assert.Equal(["christmas movie"], plan.Tags);
        Assert.Equal(["christmas movie"], plan.Owned);
    }

    [Fact]
    public void ItsTagsAreItsOwnEvenWithoutTheRecord()
    {
        var plan = TagPlan.For(["heist", Movie, Vibes], [], [Movie], _recognized);
        Assert.Equal(["heist", Movie], plan.Tags);
        Assert.Equal([Movie], plan.Owned);
    }

    [Fact]
    public void OtherTagsThatStartWithThePrefixAreNotItsOwn()
    {
        var plan = TagPlan.For(["iiahm: my own"], [], [], _recognized);
        Assert.Equal(["iiahm: my own"], plan.Tags);
        Assert.False(plan.Changed);
    }

    [Theory]
    [InlineData("christmas movie")]
    [InlineData("Christmas Movie")]
    public void WithoutAPrefixATagSomeoneElseAddedStaysTheirs(string theirs)
    {
        var plan = TagPlan.For([theirs], [], ["christmas movie"], _none);
        Assert.Equal([theirs], plan.Tags);
        Assert.Empty(plan.Owned);
        Assert.False(plan.Changed);
        Assert.Equal([theirs], TagPlan.For(plan.Tags, plan.Owned, [], _none).Tags);
    }
}
