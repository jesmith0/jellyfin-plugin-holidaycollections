using Jellyfin.Plugin.HolidayCollections.Sync;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public class TagPlanTests
{
    private const string Movie = "iiahm: christmas movie";

    [Fact]
    public void AddsItsTagsAndLeavesTheRest()
    {
        var plan = TagPlan.For(["heist"], [], [Movie]);
        Assert.Equal(["heist", Movie], plan.Tags);
        Assert.Equal([Movie], plan.Owned);
        Assert.True(plan.Changed);
        Assert.False(TagPlan.For(plan.Tags, plan.Owned, [Movie]).Changed);
    }

    [Fact]
    public void ANewPrefixReplacesTheOldTags()
    {
        var plan = TagPlan.For(["heist", "Christmas movie"], ["Christmas movie"], [Movie]);
        Assert.Equal(["heist", Movie], plan.Tags);
        Assert.Equal([Movie], plan.Owned);
        Assert.Equal(["Christmas movie", Movie], plan.Touched);
    }

    [Fact]
    public void ATagThatOnlyChangesItsCaseIsReplacedAtOnce()
    {
        var plan = TagPlan.For(["Christmas movie"], ["Christmas movie"], ["christmas movie"]);
        Assert.Equal(["christmas movie"], plan.Tags);
        Assert.Equal(["christmas movie"], plan.Owned);
    }

    [Theory]
    [InlineData("christmas movie")]
    [InlineData("Christmas Movie")]
    public void ATagSomeoneElseAddedStaysTheirs(string theirs)
    {
        var plan = TagPlan.For([theirs], [], ["christmas movie"]);
        Assert.Equal([theirs], plan.Tags);
        Assert.Empty(plan.Owned);
        Assert.False(plan.Changed);
        Assert.Equal([theirs], TagPlan.For(plan.Tags, plan.Owned, []).Tags);
    }
}
