using System;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Collections;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// Rates the "Seasonal" collection again as soon as someone changes its movies. Jellyfin would otherwise leave it with its
/// mildest movie's rating until the next sync.
/// </summary>
public sealed class CollectionWatcher : IHostedService
{
    private readonly ICollectionManager _collectionManager;
    private readonly HolidaySync _sync;
    private readonly ILogger<CollectionWatcher> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="CollectionWatcher"/> class.
    /// </summary>
    /// <param name="collectionManager">The collection manager.</param>
    /// <param name="sync">The sync, which knows how to rate it.</param>
    /// <param name="logger">The logger.</param>
    public CollectionWatcher(ICollectionManager collectionManager, HolidaySync sync, ILogger<CollectionWatcher> logger)
    {
        _collectionManager = collectionManager;
        _sync = sync;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _collectionManager.ItemsAddedToCollection += OnChanged;
        _collectionManager.ItemsRemovedFromCollection += OnChanged;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _collectionManager.ItemsAddedToCollection -= OnChanged;
        _collectionManager.ItemsRemovedFromCollection -= OnChanged;
        return Task.CompletedTask;
    }

    private void OnChanged(object? sender, CollectionModifiedEventArgs e)
    {
        if (HolidaySync.IsOurs(e.Collection))
        {
            _ = RateAsync(e.Collection.Id);
        }
    }

    private async Task RateAsync(Guid collectionId)
    {
        try
        {
            await _sync.RateAsync(collectionId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Holiday Collections couldn't rate its Seasonal collection after a change; the next sync will");
        }
    }
}
