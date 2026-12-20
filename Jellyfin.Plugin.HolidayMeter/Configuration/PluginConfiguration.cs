using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.HolidayMeter.Configuration;

/// <summary>
/// Holiday Meter's settings, saved by Jellyfin in the plugin configurations folder.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// The site the plugin reads from unless an admin points it elsewhere.
    /// </summary>
    public const string DefaultSiteUrl = "https://isitaholidaymovie.com";

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfiguration"/> class.
    /// </summary>
    public PluginConfiguration()
    {
        SiteUrl = DefaultSiteUrl;
    }

    /// <summary>
    /// Gets or sets the site the plugin reads holiday lists from. Changing it is only for testing against a local copy.
    /// </summary>
    public string SiteUrl { get; set; }
}
