using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// Links Jellyfin users to their accounts on the site. The server waits for the approval itself, so linking finishes
/// even if the person closes the page.
/// </summary>
public sealed class LinkService : IDisposable
{
    private readonly ConcurrentDictionary<Guid, PendingLink> _pending = new();
    private readonly SemaphoreSlim _startLock = new(1, 1);
    private readonly CancellationTokenSource _stopping = new();
    private readonly SiteVoteClient _site;
    private readonly VoteSync _sync;
    private readonly IUserManager _userManager;
    private readonly IServerApplicationHost _host;
    private readonly ILogger<LinkService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="LinkService"/> class.
    /// </summary>
    /// <param name="site">The site's voting client.</param>
    /// <param name="sync">The vote sync.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="host">The server.</param>
    /// <param name="logger">The logger.</param>
    public LinkService(SiteVoteClient site, VoteSync sync, IUserManager userManager, IServerApplicationHost host, ILogger<LinkService> logger)
    {
        _site = site;
        _sync = sync;
        _userManager = userManager;
        _host = host;
        _logger = logger;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
        _startLock.Dispose();
    }

    // Gets the link someone has started, if any.
    internal PendingLink? GetPending(Guid userId) => _pending.GetValueOrDefault(userId);

    // Unlinks someone, and cancels a link they started. Cancelled under the vote store's lock, so an approval that arrives
    // at the same moment either comes first and is removed, or finds itself cancelled.
    internal Task<UnlinkResult> UnlinkAsync(Guid userId, bool force) =>
        // Not cancelled if they leave the page: half an unlink would leave playlists behind
        _sync.UnlinkAsync(userId, force, () => _pending.TryRemove(userId, out _), CancellationToken.None);

    // Gets a code for someone, the same one until it's used or expires.
    internal async Task<PendingLink> StartAsync(Guid userId, CancellationToken cancellationToken)
    {
        await _startLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pending.TryGetValue(userId, out var current) && current.State == PendingState.Waiting && current.ExpiresAt > DateTime.UtcNow)
            {
                return current;
            }

            var siteUrl = (Plugin.Instance ?? throw new InvalidOperationException("Holiday Collections isn't loaded")).Configuration.SiteUrl;
            var name = _userManager.GetUserById(userId)?.Username ?? "someone";
            var started = await _site.StartLinkAsync(siteUrl, BallotRules.LinkLabel(name, _host.FriendlyName), cancellationToken).ConfigureAwait(false);
            var link = new PendingLink(started.Code, started.VerifyUrl, DateTime.UtcNow.AddSeconds(Math.Clamp(started.ExpiresIn, 60, 3600)));
            _pending[userId] = link;
            _ = Task.Run(() => WaitForApprovalAsync(userId, link, siteUrl, started, _stopping.Token), CancellationToken.None);
            return link;
        }
        finally
        {
            _startLock.Release();
        }
    }

    private async Task WaitForApprovalAsync(Guid userId, PendingLink link, string siteUrl, StartedLink started, CancellationToken cancellationToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(started.Interval, 2, 60));
        // An approval at the last moment can still be collected for two minutes
        var deadline = link.ExpiresAt.AddMinutes(2);
        try
        {
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
                // Unlinked or started over meanwhile
                if (!ReferenceEquals(GetPending(userId), link))
                {
                    return;
                }

                LinkPoll result;
                string? key;
                try
                {
                    (result, key) = await _site.PollLinkAsync(siteUrl, started.PollToken, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidDataException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
                {
                    _logger.LogDebug(ex, "Holiday Collections couldn't check on a link code, and will ask again");
                    continue;
                }

                if (result == LinkPoll.Waiting)
                {
                    continue;
                }

                if (result == LinkPoll.Approved)
                {
                    if (!await _sync.LinkAsync(userId, siteUrl, key!, () => ReferenceEquals(GetPending(userId), link), cancellationToken).ConfigureAwait(false))
                    {
                        return;
                    }

                    _pending.TryRemove(userId, out _);
                    _logger.LogInformation("A Jellyfin user linked their Is It a Holiday Movie? account");
                    return;
                }

                link.State = result == LinkPoll.TooManyKeys ? PendingState.TooManyKeys : PendingState.Expired;
                return;
            }

            link.State = PendingState.Expired;
        }
        catch (OperationCanceledException)
        {
            // The server is stopping
        }
        catch (Exception ex)
        {
            // Nothing awaits this, so it has to be reported here. A saved link shows as linked whatever failed after it.
            _logger.LogError(ex, "Holiday Collections couldn't finish linking an account");
            link.State = PendingState.Expired;
        }
    }
}
