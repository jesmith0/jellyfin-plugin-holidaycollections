using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// The "Sync holiday lists" task under Dashboard → Scheduled Tasks: daily at 3 AM, or run by hand.
/// </summary>
public class HolidaySyncTask : IScheduledTask
{
    private readonly HolidaySync _sync;

    /// <summary>
    /// Initializes a new instance of the <see cref="HolidaySyncTask"/> class.
    /// </summary>
    /// <param name="sync">The sync.</param>
    public HolidaySyncTask(HolidaySync sync)
    {
        _sync = sync;
    }

    /// <inheritdoc />
    public string Name => "Sync holiday lists";

    /// <inheritdoc />
    public string Key => "HolidayCollectionsSync";

    /// <inheritdoc />
    public string Description => "Downloads holiday lists from Is It a Holiday Movie? and updates tags and the Seasonal collection.";

    /// <inheritdoc />
    public string Category => "Holiday Collections";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        _sync.RunAsync(progress, cancellationToken);

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(3).Ticks },
    ];
}
