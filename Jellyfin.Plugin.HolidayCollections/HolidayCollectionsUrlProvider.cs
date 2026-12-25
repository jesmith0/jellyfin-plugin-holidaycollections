using System.Collections.Generic;
using Jellyfin.Plugin.HolidayCollections.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.HolidayCollections;

/// <summary>
/// Adds an "Is It a Holiday Movie?" link to every movie with a TMDb id, where people can read the debate and vote.
/// </summary>
public class HolidayCollectionsUrlProvider : IExternalUrlProvider
{
    /// <inheritdoc />
    public string Name => "Is It a Holiday Movie?";

    /// <inheritdoc />
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item is Movie && item.GetProviderId(MetadataProvider.Tmdb) is string tmdbId && !string.IsNullOrEmpty(tmdbId))
        {
            var site = (Plugin.Instance?.Configuration.SiteUrl ?? PluginConfiguration.DefaultSiteUrl).TrimEnd('/');
            // The site redirects /movie/<id> to the movie's full page
            yield return $"{site}/movie/{tmdbId}";
        }
    }
}
