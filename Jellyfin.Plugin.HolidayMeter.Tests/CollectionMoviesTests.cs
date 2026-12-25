using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jellyfin.Plugin.HolidayMeter.Sync;
using Xunit;

namespace Jellyfin.Plugin.HolidayMeter.Tests;

public class CollectionMoviesTests
{
    private static readonly Guid _a = Guid.NewGuid();
    private static readonly Guid _b = Guid.NewGuid();
    private static readonly Guid _c = Guid.NewGuid();
    private readonly HashSet<Guid> _library = [_a, _b, _c];
    private readonly HashSet<Guid> _collection = [];
    private CollectionMovies _movies = new();

    [Fact]
    public void FollowsWhatIsWanted()
    {
        Assert.Equal([_a, _b], Sync([_a, _b]));
        Assert.Equal([_b, _c], Sync([_b, _c]));
    }

    [Fact]
    public void WhatSomeoneAddsStaysUntilItsHolidayIsOver()
    {
        Sync([_a], "halloween", "thanksgiving");
        _collection.Add(_c);

        Assert.Equal([_a, _c], Sync([_a], "halloween", "thanksgiving"));
        Assert.Equal([_a, _c], Sync([_a], "thanksgiving", "christmas"));
        Assert.Equal([_a], Sync([_a], "christmas"));
    }

    [Fact]
    public void WhatSomeoneTakesOutStaysOutUntilItsHolidayIsOver()
    {
        Sync([_a, _b], "thanksgiving");
        _collection.Remove(_b);

        Assert.Equal([_a], Sync([_a, _b], "thanksgiving"));
        Assert.Equal([_a], Sync([_a, _b], "thanksgiving", "christmas"));
        Assert.Equal([_a, _b], Sync([_a, _b], "christmas"));
    }

    [Fact]
    public void PuttingOneBackOrTakingOneOutAgainWorks()
    {
        Sync([_a, _b]);
        _collection.Remove(_b);
        Sync([_a, _b]);
        _collection.Add(_b);
        Assert.Equal([_a, _b], Sync([_a, _b]));
        Assert.Empty(_movies.RemovedByHand);

        _collection.Add(_c);
        Sync([_a, _b]);
        _collection.Remove(_c);
        Assert.Equal([_a, _b], Sync([_a, _b]));
        Assert.Empty(_movies.AddedByHand.Keys.Where(k => k == _c));
    }

    [Fact]
    public void AMovieThatLeftTheLibraryComesBackWithIt()
    {
        Sync([_a, _b]);
        _library.Remove(_b);
        _collection.Remove(_b);
        Sync([_a]);

        _library.Add(_b);
        Assert.Equal([_a, _b], Sync([_a, _b]));
    }

    [Fact]
    public void ARunCutShortIsNotSomeonesChange()
    {
        Sync([_a, _b]);
        // Should add c and remove b, but only gets as far as removing
        _movies.Plan([.. _collection], [_a, _c], _library, ["christmas"]);
        _collection.Remove(_b);
        Assert.Equal([_a, _c], Sync([_a, _c]));

        // And the other way around
        _movies.Plan([.. _collection], [_a, _b], _library, ["christmas"]);
        _collection.Add(_b);
        Assert.Equal([_a, _b], Sync([_a, _b]));
        Assert.Empty(_movies.AddedByHand);
        Assert.Empty(_movies.RemovedByHand);
    }

    [Fact]
    public void TakingOutOneSomeonePutBackSticks()
    {
        Sync([_a, _b]);
        _collection.Remove(_b);
        Sync([_a, _b]);
        _collection.Add(_b);
        Sync([_a, _b]);
        _collection.Remove(_b);
        Assert.Equal([_a], Sync([_a, _b]));
        Assert.Equal([_a], Sync([_a, _b]));
    }

    [Fact]
    public void AChangeJustBeforeAHolidayEndsGoesWithIt()
    {
        Sync([_a, _b], "thanksgiving");
        _collection.Add(_c);
        _collection.Remove(_b);

        Assert.Equal([_a, _b], Sync([_a, _b], "christmas"));
    }

    // A whole run, with the record saved and loaded again
    private List<Guid> Sync(HashSet<Guid> wanted, params string[] season)
    {
        _movies = JsonSerializer.Deserialize<CollectionMovies>(JsonSerializer.Serialize(_movies))!;
        var (toAdd, toRemove) = _movies.Plan([.. _collection], wanted, _library, season.Length == 0 ? ["christmas"] : [.. season]);
        _collection.UnionWith(toAdd);
        _collection.ExceptWith(toRemove);
        _movies.Done(toRemove);
        return new[] { _a, _b, _c }.Where(_collection.Contains).ToList();
    }
}
