using System;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// Runs the sync once when Jellyfin starts with the plugin newly installed or updated, so its tags and a new version's
/// changes don't wait for the next library scan or 3 AM. Until a sync has finished, each start tries again.
/// </summary>
public sealed class FirstSync : BackgroundService
{
    private readonly IServerApplicationHost _applicationHost;
    private readonly ITaskManager _taskManager;
    private readonly HolidaySync _sync;
    private readonly ILogger<FirstSync> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FirstSync"/> class.
    /// </summary>
    /// <param name="applicationHost">The application host.</param>
    /// <param name="taskManager">The task manager.</param>
    /// <param name="sync">The sync.</param>
    /// <param name="logger">The logger.</param>
    public FirstSync(IServerApplicationHost applicationHost, ITaskManager taskManager, HolidaySync sync, ILogger<FirstSync> logger)
    {
        _applicationHost = applicationHost;
        _taskManager = taskManager;
        _sync = sync;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Services start before Jellyfin knows its scheduled tasks
        while (!_applicationHost.CoreStartupHasCompleted)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken).ConfigureAwait(false);
        }

        try
        {
            if (!await _sync.HasSyncedAsync(stoppingToken).ConfigureAwait(false))
            {
                _logger.LogInformation("This version of Holiday Collections hasn't finished a sync yet, so it's syncing now");
                _taskManager.QueueIfNotRunning<HolidaySyncTask>();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An error that got out of here would stop Jellyfin; the daily sync still runs
            _logger.LogError(ex, "Holiday Collections couldn't start its first sync");
        }
    }
}
