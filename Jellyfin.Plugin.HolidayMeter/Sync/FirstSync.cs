using System;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayMeter.Sync;

/// <summary>
/// Runs the sync once when Jellyfin starts with the plugin newly installed, so its tags don't wait for the next library
/// scan or 3 AM. Until a sync has worked, each start tries again.
/// </summary>
public sealed class FirstSync : BackgroundService
{
    private readonly IServerApplicationHost _applicationHost;
    private readonly ITaskManager _taskManager;
    private readonly ILogger<FirstSync> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FirstSync"/> class.
    /// </summary>
    /// <param name="applicationHost">The application host.</param>
    /// <param name="taskManager">The task manager.</param>
    /// <param name="logger">The logger.</param>
    public FirstSync(IServerApplicationHost applicationHost, ITaskManager taskManager, ILogger<FirstSync> logger)
    {
        _applicationHost = applicationHost;
        _taskManager = taskManager;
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
            if (!HolidaySync.HasSynced)
            {
                _logger.LogInformation("Holiday Meter hasn't synced yet, so it's syncing now");
                _taskManager.QueueIfNotRunning<HolidaySyncTask>();
            }
        }
        catch (Exception ex)
        {
            // An error that got out of here would stop Jellyfin; the daily sync still runs
            _logger.LogError(ex, "Holiday Meter couldn't start its first sync");
        }
    }
}
