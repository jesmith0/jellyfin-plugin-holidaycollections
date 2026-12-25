using System;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// Syncs after each library scan, so a new movie is tagged the same day rather than at the next 3 AM run.
/// </summary>
public class NewMoviesPostScanTask : ILibraryPostScanTask
{
    private readonly HolidaySync _sync;
    private readonly ILogger<NewMoviesPostScanTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="NewMoviesPostScanTask"/> class.
    /// </summary>
    /// <param name="sync">The sync.</param>
    /// <param name="logger">The logger.</param>
    public NewMoviesPostScanTask(HolidaySync sync, ILogger<NewMoviesPostScanTask> logger)
    {
        _sync = sync;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        try
        {
            await _sync.RunAsync(progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Jellyfin cancels post-scan work when another scan starts; that scan syncs again
            _logger.LogInformation("Holiday Collections' sync was cancelled by a new library scan");
        }
        catch (Exception ex)
        {
            // A site outage shouldn't fail the library scan; the daily task tries again
            _logger.LogWarning(ex, "Holiday Collections couldn't sync after the library scan");
        }
    }
}
