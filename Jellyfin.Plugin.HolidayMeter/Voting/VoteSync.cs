using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.HolidayMeter.Api;
using Jellyfin.Plugin.HolidayMeter.Configuration;
using Jellyfin.Plugin.HolidayMeter.Sync;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Playlists;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayMeter.Voting;

/// <summary>
/// Gives everyone who linked an account two voting playlists for each holiday in season, and sends the site a vote when
/// they add or remove a movie.
/// </summary>
public sealed class VoteSync
{
    // After this many failures in a row the site is probably down, so the rest waits for the next run
    private const int MaxFailuresInARow = 3;

    // Long enough for Jellyfin's own refresh of a playlist that just changed
    private static readonly TimeSpan _refreshTime = TimeSpan.FromSeconds(4);

    private readonly VoteStore _store;
    private readonly SiteVoteClient _site;
    private readonly HolidayApiClient _holidays;
    private readonly IPlaylistManager _playlistManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly ILogger<VoteSync> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="VoteSync"/> class.
    /// </summary>
    /// <param name="store">The record of links and votes.</param>
    /// <param name="site">The site's voting client.</param>
    /// <param name="holidays">The holiday list client.</param>
    /// <param name="playlistManager">The playlist manager.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="logger">The logger.</param>
    public VoteSync(
        VoteStore store,
        SiteVoteClient site,
        HolidayApiClient holidays,
        IPlaylistManager playlistManager,
        ILibraryManager libraryManager,
        IUserManager userManager,
        ILogger<VoteSync> logger)
    {
        _store = store;
        _site = site;
        _holidays = holidays;
        _playlistManager = playlistManager;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _logger = logger;
    }

    private static PluginConfiguration Config => (Plugin.Instance ?? throw new InvalidOperationException("Holiday Meter isn't loaded")).Configuration;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>
    /// Brings everyone's playlists and votes up to date.
    /// </summary>
    /// <param name="progress">Progress, 0 to 100.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the run is done.</returns>
    public async Task RunAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        await _store.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
            if (state.Users.IsEmpty)
            {
                return;
            }

            await RefreshSeasonsAsync(state, cancellationToken).ConfigureAwait(false);
            var done = 0;
            var total = state.Users.Count;
            foreach (var userId in state.Users.Keys)
            {
                try
                {
                    await SyncUserAsync(state, userId, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One person's problem shouldn't stop everyone else's votes
                    _logger.LogError(ex, "Holiday Meter couldn't bring the voting playlists of user {User} up to date", userId);
                }

                progress.Report(100.0 * ++done / total);
            }
        }
        finally
        {
            await _store.SaveAsync().ConfigureAwait(false);
            _store.Lock.Release();
        }
    }

    // Remembers the site's holidays and their dates, so this year's date is still known in the week after it.
    internal async Task RecordHolidaysAsync(IReadOnlyList<HolidayInfo> holidays, CancellationToken cancellationToken)
    {
        await _store.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Record(await _store.GetAsync(cancellationToken).ConfigureAwait(false), holidays);
            await _store.SaveAsync().ConfigureAwait(false);
        }
        finally
        {
            _store.Lock.Release();
        }
    }

    // Saves a new link and makes its playlists.
    internal async Task LinkAsync(Guid userId, string key, CancellationToken cancellationToken)
    {
        await _store.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
            // Linking again keeps the playlists. It may be to another account, so every vote is sent again.
            var ballots = state.Users.TryGetValue(userId, out var before) ? before.Ballots : [];
            foreach (var vote in ballots.Values.SelectMany(b => b.Sent.Values))
            {
                vote.Resend = true;
            }

            state.Users[userId] = new LinkedUser { Key = key, LinkedAt = DateTime.UtcNow, Ballots = ballots };
            // Saved before anything can fail: the site gives the key out only until it's used
            await _store.SaveAsync().ConfigureAwait(false);
            await RefreshSeasonsAsync(state, cancellationToken).ConfigureAwait(false);
            await SyncUserAsync(state, userId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await _store.SaveAsync().ConfigureAwait(false);
            _store.Lock.Release();
        }
    }

    // Forgets someone's link and removes their voting playlists. Their votes stay on the site.
    internal async Task<bool> UnlinkAsync(Guid userId, CancellationToken cancellationToken)
    {
        await _store.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
            if (!state.Users.ContainsKey(userId))
            {
                return false;
            }

            // Votes added since the last run still count
            await SyncUserAsync(state, userId, cancellationToken).ConfigureAwait(false);
            if (state.Users.TryRemove(userId, out var user))
            {
                foreach (var ballot in user.Ballots.Values)
                {
                    await DeletePlaylistsAsync(userId, ballot).ConfigureAwait(false);
                }
            }

            return true;
        }
        finally
        {
            await _store.SaveAsync().ConfigureAwait(false);
            _store.Lock.Release();
        }
    }

    private static void Record(VoteState state, IReadOnlyList<HolidayInfo> holidays)
    {
        state.Seasons = BallotRules.UpdateSeasons(state.Seasons, holidays, Today);
        state.SeasonsUpdated = DateTime.UtcNow;
    }

    private static DateTime LastChange(Playlist playlist) =>
        playlist.DateLastSaved > playlist.DateCreated ? playlist.DateLastSaved : playlist.DateCreated;

    private static List<BallotItem> MoviesIn(Playlist playlist) =>
        playlist.GetManageableItems()
            .Where(i => i.Item2 is Movie)
            .Select(i => new BallotItem(i.Item2.Id, i.Item2.GetProviderId(MetadataProvider.Tmdb)))
            .ToList();

    // The daily list sync normally keeps the dates fresh; this covers the first link and days when it failed
    private async Task RefreshSeasonsAsync(VoteState state, CancellationToken cancellationToken)
    {
        if (state.SeasonsUpdated > DateTime.UtcNow.AddHours(-26))
        {
            return;
        }

        try
        {
            Record(state, await _holidays.GetHolidaysAsync(Config.SiteUrl, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (IsSiteProblem(ex, cancellationToken))
        {
            _logger.LogWarning(ex, "Holiday Meter couldn't refresh the holiday dates, so it's using the ones it has");
        }
    }

    private static bool IsSiteProblem(Exception ex, CancellationToken cancellationToken) =>
        ex is HttpRequestException or JsonException or InvalidDataException
        || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private async Task SyncUserAsync(VoteState state, Guid userId, CancellationToken cancellationToken)
    {
        var user = state.Users[userId];
        if (_userManager.GetUserById(userId) is null)
        {
            // Jellyfin removes a deleted user's playlists itself
            state.Users.TryRemove(userId, out _);
            return;
        }

        var config = Config;
        var open = state.Seasons.Values
            .Where(s => BallotRules.IsVotingSeason(s, Today, config.SeasonDays)
                && HolidayRules.IsWanted(new HolidayInfo { Value = s.Value, Slug = s.Slug, Label = s.Label }, config))
            .ToDictionary(s => s.Value, StringComparer.Ordinal);

        // Votes first, so changes made on the last day are sent before the playlists go away
        foreach (var (value, ballot) in user.Ballots.ToList())
        {
            var sent = !state.Seasons.TryGetValue(value, out var season)
                || user.Broken
                || await SendVotesAsync(userId, user, ballot, season, cancellationToken).ConfigureAwait(false);
            if (!open.ContainsKey(value) && sent)
            {
                await DeletePlaylistsAsync(userId, ballot).ConfigureAwait(false);
                user.Ballots.Remove(value);
            }
        }

        foreach (var season in open.Values)
        {
            var isNew = !user.Ballots.TryGetValue(season.Value, out var ballot);
            ballot ??= new Ballot();
            ballot.YesPlaylistId = await EnsurePlaylistAsync(userId, ballot, season, true).ConfigureAwait(false);
            // Recorded as soon as one exists, so a failure making the other can't orphan it
            user.Ballots[season.Value] = ballot;
            ballot.NoPlaylistId = await EnsurePlaylistAsync(userId, ballot, season, false).ConfigureAwait(false);
            if (isNew && !user.Broken)
            {
                // A playlist found again after its record was lost can already hold votes
                await SendVotesAsync(userId, user, ballot, season, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Sends what changed in one holiday's playlists. False when some of it still has to be sent.
    private async Task<bool> SendVotesAsync(Guid userId, LinkedUser user, Ballot ballot, HolidaySeason season, CancellationToken cancellationToken)
    {
        // A deleted playlist isn't a vote taken back. It's made again below, with its votes in it.
        if (FindPlaylist(ballot.YesPlaylistId, userId) is not { } yes || FindPlaylist(ballot.NoPlaylistId, userId) is not { } no)
        {
            return true;
        }

        var changes = BallotRules.Plan(
            MoviesIn(yes),
            MoviesIn(no),
            ballot.Sent,
            id => _libraryManager.GetItemById(id) is not null,
            no.DateLastSaved > yes.DateLastSaved);
        var failures = 0;
        var complete = true;
        foreach (var change in changes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (change.Kind == VoteChangeKind.Forget)
            {
                ballot.Sent.Remove(change.TmdbId);
                continue;
            }

            if (change.RemoveFromOther)
            {
                // Before voting: if it stayed in both, the next run would take the old answer for the new one
                await RemoveAsync(change.Agree ? no : yes, change.TmdbId).ConfigureAwait(false);
            }

            VoteResult result;
            try
            {
                result = change.Kind == VoteChangeKind.Cast
                    ? await _site.CastAsync(Config.SiteUrl, user.Key, change.TmdbId, season.Slug, change.Agree, cancellationToken).ConfigureAwait(false)
                    : await _site.TakeBackAsync(Config.SiteUrl, user.Key, change.TmdbId, season.Slug, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsSiteProblem(ex, cancellationToken))
            {
                _logger.LogWarning(ex, "Holiday Meter couldn't reach the site to send a vote, and will try again");
                return false;
            }

            switch (result)
            {
                case VoteResult.Saved or VoteResult.MovieRefused when change.Kind == VoteChangeKind.TakeBack:
                    ballot.Sent.Remove(change.TmdbId);
                    failures = 0;
                    break;
                case VoteResult.Saved or VoteResult.MovieRefused:
                    // A refused movie is remembered too, so it isn't sent again every 15 minutes
                    ballot.Sent[change.TmdbId] = new SentVote { Agree = change.Agree, ItemId = change.ItemId, Rejected = result == VoteResult.MovieRefused };
                    failures = 0;
                    break;
                case VoteResult.KeyRefused:
                    user.Broken = true;
                    _logger.LogWarning("The site no longer accepts a linked account's key, so its votes aren't being sent. They can link again on the Holiday Meter link page.");
                    return false;
                case VoteResult.TooMany:
                    _logger.LogInformation("Holiday Meter reached the site's limit for votes at once, and will send the rest next time");
                    return false;
                default:
                    complete = false;
                    if (++failures >= MaxFailuresInARow)
                    {
                        _logger.LogWarning("The site couldn't save votes, so Holiday Meter will try again next time");
                        return false;
                    }

                    break;
            }
        }

        return complete;
    }

    // Null when it was deleted or never made. Jellyfin makes a playlist's id from its folder's name, so after someone
    // deletes theirs, another person's new one can have the same id: it only counts if it's still their own.
    private Playlist? FindPlaylist(Guid id, Guid userId) =>
        !id.Equals(Guid.Empty) && _libraryManager.GetItemById(id) is Playlist playlist && playlist.OwnerUserId.Equals(userId) ? playlist : null;

    private async Task RemoveAsync(Playlist playlist, string tmdbId)
    {
        var entries = playlist.GetManageableItems()
            .Where(i => string.Equals(i.Item2.GetProviderId(MetadataProvider.Tmdb), tmdbId, StringComparison.Ordinal))
            .Select(i => i.Item2.Id.ToString("N"))
            .ToList();
        await _playlistManager.RemoveItemFromPlaylistAsync(playlist.Id.ToString("N"), entries).ConfigureAwait(false);
    }

    private async Task<Guid> EnsurePlaylistAsync(Guid userId, Ballot ballot, HolidaySeason season, bool agree)
    {
        var id = agree ? ballot.YesPlaylistId : ballot.NoPlaylistId;
        if (FindPlaylist(id, userId) is not null)
        {
            return id;
        }

        var name = BallotRules.PlaylistName(season, agree);
        var found = _playlistManager.GetPlaylists(userId).FirstOrDefault(p => p.OwnerUserId.Equals(userId) && string.Equals(p.Name, name, StringComparison.Ordinal));
        if (found is not null)
        {
            return found.Id;
        }

        var created = await _playlistManager.CreatePlaylist(new PlaylistCreationRequest
        {
            Name = name,
            UserId = userId,
            MediaType = MediaType.Video,
            Public = false,
            // Empty the first time; if someone deleted the playlist, the votes they still have
            ItemIdList = ballot.Sent.Values.Where(v => v.Agree == agree && _libraryManager.GetItemById(v.ItemId) is not null).Select(v => v.ItemId).ToList(),
        }).ConfigureAwait(false);
        return Guid.Parse(created.Id);
    }

    private async Task DeletePlaylistsAsync(Guid userId, Ballot ballot)
    {
        foreach (var id in new[] { ballot.YesPlaylistId, ballot.NoPlaylistId })
        {
            // Jellyfin refreshes a playlist in the background after each change. Deleted before that's done, its folder is
            // written back, and the next scan turns it into a playlist nobody owns and everyone sees.
            for (var i = 0; i < 10 && FindPlaylist(id, userId) is { } recent && DateTime.UtcNow - LastChange(recent) < _refreshTime; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }

            if (FindPlaylist(id, userId) is { } playlist)
            {
                _libraryManager.DeleteItem(playlist, new DeleteOptions { DeleteFileLocation = true }, notifyParentItem: true);
            }
        }
    }
}
