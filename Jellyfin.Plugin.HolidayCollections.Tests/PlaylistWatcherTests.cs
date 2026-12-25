using System;
using Jellyfin.Plugin.HolidayCollections.Voting;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public class PlaylistWatcherTests
{
    private readonly Guid _yes = Guid.NewGuid();
    private readonly Guid _no = Guid.NewGuid();
    private readonly PlaylistWatcher _watcher = new(null!);

    private bool? NoIsNewer(string path) => _watcher.IsSecondNewer(_yes, path, _no, path);

    [Fact]
    public void RemembersTheLastPlaylistOfEachMovie()
    {
        _watcher.Note(_yes, ["a"], start: true);
        _watcher.Note(_no, ["b"], start: true);
        Assert.Null(NoIsNewer("a"));

        // "a" moves to no, then is added back to yes
        _watcher.Note(_yes, [], start: false);
        _watcher.Note(_no, ["b", "a"], start: false);
        _watcher.Note(_yes, ["a"], start: false);
        // "b" is only added to yes, after it
        _watcher.Note(_yes, ["a", "b"], start: false);
        Assert.False(NoIsNewer("a"));
        Assert.False(NoIsNewer("b"));

        // "b" is taken out of no and added again
        _watcher.Note(_no, ["a"], start: false);
        _watcher.Note(_no, ["a", "b"], start: false);
        Assert.False(NoIsNewer("a"));
        Assert.True(NoIsNewer("b"));
    }

    [Fact]
    public void IgnoresOtherPlaylists()
    {
        _watcher.Note(_yes, ["a"], start: false);
        _watcher.Note(_yes, ["a"], start: true);
        Assert.Null(NoIsNewer("a"));
        Assert.Null(NoIsNewer("unknown"));
    }
}
