using System.Net.Http;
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
        serviceCollection.AddHostedService<FirstSync>();
        serviceCollection.AddHostedService<CollectionWatcher>();
        serviceCollection.AddSingleton<SeasonArtwork>();
        serviceCollection.AddHttpClient(SiteVoteClient.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        serviceCollection.AddSingleton<SiteVoteClient>();
        serviceCollection.AddSingleton<VoteStore>();
        serviceCollection.AddSingleton<PlaylistWatcher>();
        serviceCollection.AddHostedService(services => services.GetRequiredService<PlaylistWatcher>());
        serviceCollection.AddSingleton<VoteSync>();
        serviceCollection.AddSingleton<LinkService>();
    }
}
