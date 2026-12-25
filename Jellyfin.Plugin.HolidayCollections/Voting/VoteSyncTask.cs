using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// The "Send votes" task under Dashboard → Scheduled Tasks: every 15 minutes, or run by hand.
/// </summary>
public class VoteSyncTask : IScheduledTask
{
    private readonly VoteSync _sync;

    /// <summary>
    /// Initializes a new instance of the <see cref="VoteSyncTask"/> class.
    /// </summary>
    /// <param name="sync">The vote sync.</param>
    public VoteSyncTask(VoteSync sync)
    {
        _sync = sync;
    }

    /// <inheritdoc />
    public string Name => "Send votes";

    /// <inheritdoc />
    public string Key => "HolidayCollectionsVotes";

    /// <inheritdoc />
    public string Description => "Sends votes from people's holiday voting playlists to Is It a Holiday Movie?, and adds or removes the playlists as seasons change.";

    /// <inheritdoc />
    public string Category => "Holiday Collections";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        _sync.RunAsync(progress, cancellationToken);

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromMinutes(15).Ticks },
    ];
}
