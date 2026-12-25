using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.HolidayCollections.Api;
using Jellyfin.Plugin.HolidayCollections.Configuration;
using Jellyfin.Plugin.HolidayCollections.Sync;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Playlists;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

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
    private readonly PlaylistWatcher _watcher;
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
    /// <param name="watcher">Knows which playlist a movie was added to last.</param>
    /// <param name="logger">The logger.</param>
    public VoteSync(
        VoteStore store,
        SiteVoteClient site,
        HolidayApiClient holidays,
        IPlaylistManager playlistManager,
        ILibraryManager libraryManager,
        IUserManager userManager,
        PlaylistWatcher watcher,
        ILogger<VoteSync> logger)
    {
        _store = store;
        _site = site;
        _holidays = holidays;
        _playlistManager = playlistManager;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _watcher = watcher;
        _logger = logger;
    }

    private static PluginConfiguration Config => (Plugin.Instance ?? throw new InvalidOperationException("Holiday Collections isn't loaded")).Configuration;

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
                    _logger.LogError(ex, "Holiday Collections couldn't bring the voting playlists of user {User} up to date", userId);
                }

                progress.Report(100.0 * ++done / total);
            }
        }
        finally
        {
            await SaveAndReleaseAsync().ConfigureAwait(false);
        }
    }

    // Remembers the site's holidays and their dates, so this year's date is still known in the week after it. Returns them.
    internal async Task<IReadOnlyDictionary<string, HolidaySeason>> RecordHolidaysAsync(IReadOnlyList<HolidayInfo> holidays, CancellationToken cancellationToken)
    {
        await _store.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
            Record(state, holidays);
            await _store.SaveAsync().ConfigureAwait(false);
            return state.Seasons;
        }
        finally
        {
            _store.Lock.Release();
        }
    }

    // Saves a new link and makes its playlists, unless they were unlinked while the site was being asked.
    internal async Task<bool> LinkAsync(Guid userId, string siteUrl, string key, Func<bool> stillWanted, CancellationToken cancellationToken)
    {
        await _store.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
            if (!stillWanted())
            {
                return false;
            }

            // Linking again keeps the playlists. It may be to another account, so every vote is sent again.
            var ballots = state.Users.TryGetValue(userId, out var before) ? before.Ballots : [];
            foreach (var vote in ballots.Values.SelectMany(b => b.Sent.Values))
            {
                vote.Resend = true;
            }

            state.Users[userId] = new LinkedUser { Key = key, Site = siteUrl, LinkedAt = DateTime.UtcNow, Ballots = ballots };
            // Saved before anything can fail: the site gives the key out only until it's used
            await _store.SaveAsync().ConfigureAwait(false);
            await RefreshSeasonsAsync(state, cancellationToken).ConfigureAwait(false);
            await SyncUserAsync(state, userId, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            await SaveAndReleaseAsync().ConfigureAwait(false);
        }
    }

    // Forgets someone's link and removes their voting playlists. Their votes stay on the site. Unless forced, it first
    // sends what's waiting, and stops if some of it can't be sent, so they can choose. The callback runs just before the
    // link is removed, or when there was none.
    internal async Task<UnlinkResult> UnlinkAsync(Guid userId, bool force, Action beforeRemoving, CancellationToken cancellationToken)
    {
        await _store.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
            if (!state.Users.TryGetValue(userId, out var user))
            {
                beforeRemoving();
                return new UnlinkResult(false, 0);
            }

            if (!force)
            {
                var unsent = 0;
                foreach (var (value, ballot) in user.Ballots)
                {
                    try
                    {
                        unsent += await SendAndCountAsync(state, userId, user, value, ballot, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // It may hold votes, so they're asked; unlinking anyway doesn't come through here
                        _logger.LogError(ex, "Holiday Collections couldn't send the last votes of user {User}", userId);
                        unsent++;
                    }
                }

                if (unsent > 0)
                {
                    return new UnlinkResult(true, unsent);
                }
            }

            beforeRemoving();
            state.Users.TryRemove(userId, out _);
            // The key goes first, whatever happens to the playlists
            await _store.SaveAsync().ConfigureAwait(false);
            foreach (var ballot in user.Ballots.Values)
            {
                try
                {
                    await DeletePlaylistsAsync(userId, ballot).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Holiday Collections unlinked user {User} but couldn't delete their voting playlists", userId);
                }
            }

            return new UnlinkResult(true, 0);
        }
        finally
        {
            await SaveAndReleaseAsync().ConfigureAwait(false);
        }
    }

    // A failed save, as on a full disk, must not keep the lock: every later run would wait for it forever
    private async Task SaveAndReleaseAsync()
    {
        try
        {
            await _store.SaveAsync().ConfigureAwait(false);
        }
        finally
        {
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

    private List<BallotItem> MoviesIn(Playlist playlist)
    {
        _watcher.Watch(playlist);
        // Jellyfin gives up for good on a movie it once couldn't find, as while its drive was offline, and hides it from the
        // playlist. If it's back, let Jellyfin look again, or it would seem to have been taken out.
        foreach (var child in playlist.LinkedChildren)
        {
            if (child.ItemId == Guid.Empty && !string.IsNullOrEmpty(child.Path) && _libraryManager.FindByPath(child.Path, null) is not null)
            {
                child.ItemId = null;
            }
        }

        return playlist.GetManageableItems()
            .Where(i => i.Item2 is Movie)
            .Select(i => new BallotItem(i.Item2.Id, i.Item2.GetProviderId(MetadataProvider.Tmdb)))
            .ToList();
    }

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
            _logger.LogWarning(ex, "Holiday Collections couldn't refresh the holiday dates, so it's using the ones it has");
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
            var unsent = await SendAndCountAsync(state, userId, user, value, ballot, cancellationToken).ConfigureAwait(false);
            if (open.ContainsKey(value))
            {
                ballot.ClosedOn = null;
                continue;
            }

            // Votes that can't be sent, as when the key was revoked, wait a while for the person to link again
            ballot.ClosedOn ??= Today;
            if (unsent == 0 || Today.DayNumber > ballot.ClosedOn.Value.DayNumber + BallotRules.DaysToKeepUnsent)
            {
                await DeletePlaylistsAsync(userId, ballot).ConfigureAwait(false);
                user.Ballots.Remove(value);
            }
        }

        // Revoking the key on the site is also a way to stop voting, so no playlists are made until they link again
        if (user.Broken)
        {
            return;
        }

        foreach (var season in open.Values)
        {
            var isNew = !user.Ballots.TryGetValue(season.Value, out var ballot);
            ballot ??= new Ballot();
            // Recorded before the playlists exist, so a failure making one can't orphan the other
            user.Ballots[season.Value] = ballot;
            await EnsurePlaylistAsync(userId, ballot, season, true).ConfigureAwait(false);
            await EnsurePlaylistAsync(userId, ballot, season, false).ConfigureAwait(false);
            if (isNew && SiteVoteClient.IsKeyFor(user.Site, config.SiteUrl))
            {
                // A playlist found again after its record was lost can already hold votes
                await SendVotesAsync(userId, user, ballot, season, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Sends one holiday's changes if the link works, and says how many are still waiting.
    private async Task<int> SendAndCountAsync(VoteState state, Guid userId, LinkedUser user, string holiday, Ballot ballot, CancellationToken cancellationToken)
    {
        // A holiday the site no longer lists takes no votes for now, and neither does a site other than the one the key is
        // from: while the Site setting points elsewhere, votes wait
        if (state.Seasons.TryGetValue(holiday, out var season) && !user.Broken && SiteVoteClient.IsKeyFor(user.Site, Config.SiteUrl))
        {
            await SendVotesAsync(userId, user, ballot, season, cancellationToken).ConfigureAwait(false);
        }

        return PlanFor(ballot, FindPlaylist(ballot.YesPlaylistId, userId), FindPlaylist(ballot.NoPlaylistId, userId))
            .Count(c => c.Kind != VoteChangeKind.Forget);
    }

    // A deleted playlist isn't a vote taken back: it counts as still holding the votes sent from it, until it's remade.
    private List<VoteChange> PlanFor(Ballot ballot, Playlist? yes, Playlist? no)
    {
        // The site may have refused a movie by mistake, or it's on TMDb now
        foreach (var vote in ballot.Sent.Values.Where(v => v.RejectedAt < DateTime.UtcNow.AddDays(-1)))
        {
            vote.Resend = true;
        }

        var yesMovies = yes is null ? BallotRules.Remembered(ballot.Sent, true) : MoviesIn(yes);
        var noMovies = no is null ? BallotRules.Remembered(ballot.Sent, false) : MoviesIn(no);
        return BallotRules.Plan(
            yesMovies,
            noMovies,
            ballot.Sent,
            id => _libraryManager.GetItemById(id) is not null,
            // Additions from before a restart weren't seen, so those go by the playlists' own times
            (yesItem, noItem) => _watcher.IsSecondNewer(ballot.YesPlaylistId, _libraryManager.GetItemById(yesItem)?.Path, ballot.NoPlaylistId, _libraryManager.GetItemById(noItem)?.Path)
                ?? BallotRules.NoIsNewer(
                yesMovies[^1].ItemId.Equals(yesItem),
                yes?.DateLastMediaAdded,
                noMovies[^1].ItemId.Equals(noItem),
                no?.DateLastMediaAdded));
    }

    // Sends what changed in one holiday's playlists, until the site stops taking votes.
    private async Task SendVotesAsync(Guid userId, LinkedUser user, Ballot ballot, HolidaySeason season, CancellationToken cancellationToken)
    {
        var yes = FindPlaylist(ballot.YesPlaylistId, userId);
        var no = FindPlaylist(ballot.NoPlaylistId, userId);
        var changes = PlanFor(ballot, yes, no);
        var failures = 0;
        foreach (var change in changes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (change.Kind == VoteChangeKind.Forget)
            {
                ballot.Sent.Remove(change.TmdbId);
                continue;
            }

            if (change.RemoveFromOther && (change.Agree ? no : yes) is { } other)
            {
                // Before voting: if it stayed in both, the next run would take the old answer for the new one
                await RemoveAsync(other, change.TmdbId).ConfigureAwait(false);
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
                _logger.LogWarning(ex, "Holiday Collections couldn't reach the site to send a vote, and will try again");
                return;
            }

            switch (result)
            {
                case VoteResult.Saved or VoteResult.MovieRefused when change.Kind == VoteChangeKind.TakeBack:
                    ballot.Sent.Remove(change.TmdbId);
                    failures = 0;
                    break;
                case VoteResult.Saved or VoteResult.MovieRefused:
                    // A refused movie is remembered too, so it's sent again once a day rather than every 15 minutes
                    ballot.Sent[change.TmdbId] = new SentVote { Agree = change.Agree, ItemId = change.ItemId, RejectedAt = result == VoteResult.MovieRefused ? DateTime.UtcNow : null };
                    failures = 0;
                    break;
                case VoteResult.KeyRefused:
                    user.Broken = true;
                    _logger.LogWarning("The site no longer accepts a linked account's key, so its votes aren't being sent. They can link again on the Holiday Collections link page.");
                    return;
                case VoteResult.TooMany:
                    _logger.LogInformation("Holiday Collections reached the site's limit for votes at once, and will send the rest next time");
                    return;
                default:
                    if (++failures >= MaxFailuresInARow)
                    {
                        _logger.LogWarning("The site couldn't save votes, so Holiday Collections will try again next time");
                        return;
                    }

                    break;
            }
        }
    }

    // Null when it was deleted or never made. A playlist deleted just after a change comes back as a ghost when Jellyfin
    // finishes refreshing it: it's found by its id, but isn't in the playlists folder, so its owner can't see it.
    private Playlist? FindPlaylist(Guid id, Guid userId) =>
        FindOwn(id, userId) is { } playlist
        && _libraryManager.GetItemIds(new InternalItemsQuery { ItemIds = [id], AncestorIds = [playlist.ParentId], IncludeItemTypes = [BaseItemKind.Playlist] }).Count > 0
            ? playlist
            : null;

    // Jellyfin makes a playlist's id from its folder's name, so after someone deletes theirs, another person's new one can
    // have the same id: it only counts if it's still their own.
    private Playlist? FindOwn(Guid id, Guid userId) =>
        !id.Equals(Guid.Empty) && _libraryManager.GetItemById(id) is Playlist playlist && playlist.OwnerUserId.Equals(userId) ? playlist : null;

    private async Task RemoveAsync(Playlist playlist, string tmdbId)
    {
        var entries = playlist.GetManageableItems()
            .Where(i => string.Equals(i.Item2.GetProviderId(MetadataProvider.Tmdb), tmdbId, StringComparison.Ordinal))
            .Select(i => i.Item2.Id.ToString("N"))
            .ToList();
        await _playlistManager.RemoveItemFromPlaylistAsync(playlist.Id.ToString("N"), entries).ConfigureAwait(false);
    }

    private async Task EnsurePlaylistAsync(Guid userId, Ballot ballot, HolidaySeason season, bool agree)
    {
        var oldId = ballot.PlaylistId(agree);
        if (FindPlaylist(oldId, userId) is not null)
        {
            return;
        }

        // Saved as missing first. The new one can have the old one's id, so if the server stopped before its movies were
        // added, the next run would take them for votes taken back.
        ballot.SetPlaylistId(agree, Guid.Empty);
        await _store.SaveAsync().ConfigureAwait(false);
        // If all that's left is a ghost, it goes, or a scan would turn its folder into a playlist nobody owns
        await DeletePlaylistAsync(oldId, userId).ConfigureAwait(false);

        var name = BallotRules.PlaylistName(season, agree);
        var id = _playlistManager.GetPlaylists(userId)
            .FirstOrDefault(p => p.OwnerUserId.Equals(userId) && string.Equals(p.Name, name, StringComparison.Ordinal) && FindPlaylist(p.Id, userId) is not null)?.Id;
        if (id is null)
        {
            var created = await _playlistManager.CreatePlaylist(new PlaylistCreationRequest
            {
                Name = name,
                UserId = userId,
                MediaType = MediaType.Video,
                Public = false,
                // Empty the first time; if someone deleted the playlist, the votes they still have
                ItemIdList = ballot.Sent.Values.Where(v => v.Agree == agree && _libraryManager.GetItemById(v.ItemId) is not null).Select(v => v.ItemId).ToList(),
            }).ConfigureAwait(false);
            id = Guid.Parse(created.Id);
        }

        // Jellyfin leaves out movies they no longer have access to. Those votes stay on the site, untracked.
        if (FindPlaylist(id.Value, userId) is { } playlist)
        {
            BallotRules.ForgetMissing(ballot.Sent, agree, MoviesIn(playlist));
        }

        ballot.SetPlaylistId(agree, id.Value);
    }

    private async Task DeletePlaylistsAsync(Guid userId, Ballot ballot)
    {
        await DeletePlaylistAsync(ballot.YesPlaylistId, userId).ConfigureAwait(false);
        await DeletePlaylistAsync(ballot.NoPlaylistId, userId).ConfigureAwait(false);
    }

    private async Task DeletePlaylistAsync(Guid id, Guid userId)
    {
        // Jellyfin refreshes a playlist in the background after each change. Deleted before that's done, its folder is
        // written back, and the next scan turns it into a playlist nobody owns and everyone sees.
        for (var i = 0; i < 10 && FindOwn(id, userId) is { } recent && DateTime.UtcNow - LastChange(recent) < _refreshTime; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        }

        if (FindOwn(id, userId) is { } playlist)
        {
            _libraryManager.DeleteItem(playlist, new DeleteOptions { DeleteFileLocation = true }, notifyParentItem: true);
        }
    }
}
