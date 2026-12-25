using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jellyfin.Plugin.HolidayCollections.Sync;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public class CollectionMoviesTests
{
    private static readonly Guid _a = Guid.NewGuid();
    private static readonly Guid _b = Guid.NewGuid();
    private static readonly Guid _c = Guid.NewGuid();
    private static readonly Guid _d = Guid.NewGuid();
    private static readonly Guid _e = Guid.NewGuid();
    private readonly Dictionary<Guid, string?> _library = new() { [_a] = "1", [_b] = "2", [_c] = "3" };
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

        _library[_b] = "2";
        Assert.Equal([_a, _b], Sync([_a, _b]));
    }

    [Fact]
    public void ARunCutShortIsNotSomeonesChange()
    {
        Sync([_a, _b]);
        // Should add c and remove b, but only gets as far as removing
        _movies.Plan([.. _collection], [_a, _c], _library, _library.ContainsKey, ["christmas"]);
        _collection.Remove(_b);
        Assert.Equal([_a, _c], Sync([_a, _c]));

        // And the other way around
        _movies.Plan([.. _collection], [_a, _b], _library, _library.ContainsKey, ["christmas"]);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMovieThatWasAwayIsStillThePlugins(bool linkKept)
    {
        Sync([_a, _b], "halloween", "thanksgiving");
        _library.Remove(_b);
        _collection.Remove(_b);
        Sync([_a], "halloween", "thanksgiving");
        Sync([_a], "halloween", "thanksgiving");

        _library[_b] = "2";
        if (linkKept)
        {
            _collection.Add(_b);
        }

        Assert.Equal([_a, _b], Sync([_a, _b], "halloween", "thanksgiving"));
        Assert.Empty(_movies.AddedByHand);
        Assert.Equal([_a], Sync([_a], "thanksgiving"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatSomeoneAddedComesBackWithItsDrive(bool linkKept)
    {
        Sync([_a]);
        _collection.Add(_c);
        Sync([_a]);
        _library.Remove(_c);
        _collection.Remove(_c);
        Assert.Equal([_a], Sync([_a]));

        _library[_c] = "3";
        if (linkKept)
        {
            _collection.Add(_c);
        }

        Assert.Equal([_a, _c], Sync([_a]));
        Assert.Contains(_c, _movies.AddedByHand.Keys);
        _collection.Remove(_c);
        Assert.Equal([_a], Sync([_a]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangesFollowAReplacedFile(bool syncedBetween)
    {
        // Someone took out b and added c; then new files take their places
        Sync([_a, _b]);
        _collection.Remove(_b);
        _collection.Add(_c);
        Sync([_a, _b]);

        Replace(_b, _d, "2");
        Assert.Equal([_a, _c], Sync([_a, _d]));
        Assert.Equal([_a, _c], Sync([_a, _d]));

        Replace(_c, _e, "3");
        _collection.Remove(_c);
        Assert.Equal([_a, _e], Sync([_a, _d]));
        Assert.Equal([_a, _e], Sync([_a, _d]));
        Assert.Contains(_e, _movies.AddedByHand.Keys);

        void Replace(Guid old, Guid replacement, string tmdb)
        {
            _library.Remove(old);
            if (syncedBetween)
            {
                _collection.Remove(old);
                Sync([_a]);
            }

            _library[replacement] = tmdb;
        }
    }

    // A whole run, with the record saved and loaded again
    private List<Guid> Sync(HashSet<Guid> wanted, params string[] season)
    {
        _movies = JsonSerializer.Deserialize<CollectionMovies>(JsonSerializer.Serialize(_movies))!;
        var (toAdd, toRemove) = _movies.Plan([.. _collection], wanted, _library, _library.ContainsKey, season.Length == 0 ? ["christmas"] : [.. season]);
        _collection.UnionWith(toAdd);
        _collection.ExceptWith(toRemove);
        _movies.Done(toRemove);
        return new[] { _a, _b, _c, _d, _e }.Where(_collection.Contains).ToList();
    }
}
