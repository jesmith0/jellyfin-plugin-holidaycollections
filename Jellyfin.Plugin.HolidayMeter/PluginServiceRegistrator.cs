using Jellyfin.Plugin.HolidayMeter.Api;
using Jellyfin.Plugin.HolidayMeter.Sync;
using Jellyfin.Plugin.HolidayMeter.Voting;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.HolidayMeter;

/// <summary>
/// Registers Holiday Meter's services with Jellyfin.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<HolidayApiClient>();
        // One instance, so its lock keeps the daily and post-scan runs from overlapping
        serviceCollection.AddSingleton<HolidaySync>();
        serviceCollection.AddSingleton<SiteVoteClient>();
        serviceCollection.AddSingleton<VoteStore>();
        serviceCollection.AddSingleton<VoteSync>();
        serviceCollection.AddSingleton<LinkService>();
    }
}
