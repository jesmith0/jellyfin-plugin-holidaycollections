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
        EnableTags = true;
        EnableSeasonCollection = true;
        MinVotes = 5;
        MinAgreePercent = 60;
        MinScore = 70;
        SeasonDays = 30;
    }

    /// <summary>
    /// Gets or sets the site the plugin reads holiday lists from. Changing it is only for testing against a local copy.
    /// </summary>
    public string SiteUrl { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether movies get tags such as "Christmas movie".
    /// </summary>
    public bool EnableTags { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the plugin keeps an "In season" collection.
    /// </summary>
    public bool EnableSeasonCollection { get; set; }

    /// <summary>
    /// Gets or sets how many verdict votes a movie needs before they decide whether it counts.
    /// </summary>
    public int MinVotes { get; set; }

    /// <summary>
    /// Gets or sets the share of verdict votes, in percent, that must agree for a movie to count.
    /// </summary>
    public int MinAgreePercent { get; set; }

    /// <summary>
    /// Gets or sets the holiday score a movie with too few votes needs to count.
    /// </summary>
    public int MinScore { get; set; }

    /// <summary>
    /// Gets or sets how many days before a holiday its season starts.
    /// </summary>
    public int SeasonDays { get; set; }
}
