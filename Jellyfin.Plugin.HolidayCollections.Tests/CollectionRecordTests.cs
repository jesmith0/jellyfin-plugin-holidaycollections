using System.Collections.Generic;
using Jellyfin.Plugin.HolidayCollections.Sync;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public class CollectionRecordTests
{
    private readonly CollectionRecord _record = new();
    private string? _overview;
    private List<string>? _last;

    [Fact]
    public void ThePluginsDescriptionFollowsTheSeason()
    {
        Assert.Equal("For halloween", Sync("halloween"));
        Assert.Equal("For halloween, christmas", Sync("halloween", "christmas"));
        Assert.Equal("For christmas", Sync("christmas"));
    }

    [Theory]
    [InlineData("Our picks")]
    [InlineData("")]
    public void SomeonesOwnStaysUntilItsHolidayIsOver(string own)
    {
        Sync("halloween");
        _overview = own;
        Assert.Equal(own, Sync("halloween", "thanksgiving"));
        Assert.Equal(own, Sync("halloween", "thanksgiving"));
        Assert.Equal("For thanksgiving", Sync("thanksgiving"));
    }

    [Fact]
    public void ANewOneCountsFromWhenItWasWritten()
    {
        Sync("halloween", "thanksgiving");
        _overview = "First";
        Sync("thanksgiving");
        Sync("thanksgiving", "christmas");
        _overview = "Second";
        Assert.Equal("Second", Sync("christmas"));
    }

    [Fact]
    public void OneItWasJustChangingIsStillThePlugins()
    {
        Sync("halloween");
        _record.Overviews = ["For halloween", "For halloween, thanksgiving"];
        Assert.Equal("For thanksgiving", Sync("thanksgiving"));

        _record.Overviews = ["For thanksgiving", "For christmas"];
        _overview = "For christmas";
        Assert.Equal("For christmas, easter", Sync("christmas", "easter"));
    }

    private string Sync(params string[] season)
    {
        var standard = "For " + string.Join(", ", season);
        _overview = _record.OverviewFor(_overview, standard, _last ?? [.. season], [.. season]);
        if (_overview == standard)
        {
            _record.Overviews = [standard];
        }

        _last = [.. season];
        return _overview;
    }
}
