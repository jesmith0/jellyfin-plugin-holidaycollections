using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// Notes the order movies are added to voting playlists in. Jellyfin doesn't keep it, and someone who changes their mind
/// more than once between runs can leave a movie in both playlists: the one it was added to last is their answer.
/// </summary>
public sealed class PlaylistWatcher : IHostedService
{
    private readonly ILibraryManager _libraryManager;
    private readonly Lock _lock = new();

    // For each playlist, when each entry was added, as a running number. Null for those there from the start.
    private readonly Dictionary<Guid, Dictionary<string, long?>> _playlists = [];
    private long _count;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaylistWatcher"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    public PlaylistWatcher(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemUpdated += OnItemUpdated;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemUpdated -= OnItemUpdated;
        return Task.CompletedTask;
    }

    // Starts watching a voting playlist.
    internal void Watch(Playlist playlist) => Note(playlist.Id, EntriesOf(playlist), start: true);

    // Whether a movie in both was added to the second playlist last, or null when neither addition was seen.
    internal bool? IsSecondNewer(Guid first, string? firstPath, Guid second, string? secondPath)
    {
        lock (_lock)
        {
            var a = Find(first, firstPath);
            var b = Find(second, secondPath);
            // One that was there from the start is older than any that was seen being added
            return a is null && b is null ? null : (b ?? 0) > (a ?? 0);
        }
    }

    internal void Note(Guid playlistId, IReadOnlyCollection<string> entries, bool start)
    {
        lock (_lock)
        {
            if (!_playlists.TryGetValue(playlistId, out var known))
            {
                if (start)
                {
                    _playlists[playlistId] = entries.Distinct(StringComparer.Ordinal).ToDictionary(e => e, _ => (long?)null, StringComparer.Ordinal);
                }

                return;
            }

            foreach (var gone in known.Keys.Except(entries, StringComparer.Ordinal).ToList())
            {
                known.Remove(gone);
            }

            foreach (var entry in entries)
            {
                if (!known.ContainsKey(entry))
                {
                    known[entry] = ++_count;
                }
            }
        }
    }

    private static List<string> EntriesOf(Playlist playlist) =>
        playlist.LinkedChildren.Select(c => c.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();

    private long? Find(Guid playlistId, string? path) =>
        path is not null && _playlists.TryGetValue(playlistId, out var known) ? known.GetValueOrDefault(path) : null;

    private void OnItemUpdated(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is Playlist playlist)
        {
            Note(playlist.Id, EntriesOf(playlist), start: false);
        }
    }
}
