using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.HolidayCollections.Configuration;

/// <summary>
/// Holiday Collections' settings, saved by Jellyfin in the plugin configurations folder.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// The site the plugin reads from unless an admin points it elsewhere.
    /// </summary>
    public const string DefaultSiteUrl = "https://isitaholidaymovie.com";

    /// <summary>
    /// What the plugin's tags start with unless an admin changes it: short for "Is It a Holiday Movie?".
    /// </summary>
    public const string DefaultTagPrefix = "iiahm:";

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfiguration"/> class.
    /// </summary>
    public PluginConfiguration()
    {
        SiteUrl = DefaultSiteUrl;
        TagPrefix = DefaultTagPrefix;
        EnableTags = true;
        EnableTechnicallyTags = true;
        EnableVibesTags = true;
        EnableSeasonCollection = true;
        MinVotes = 5;
        MinAgreePercent = 60;
        MinAverage = 50;
        SeasonDays = 30;
        HolidaySelection = HolidaySelection.AllExcept;
        ExcludedHolidays = [];
        IncludedHolidays = [];
    }

    /// <summary>
    /// Gets or sets the site the plugin reads holiday lists from. Changing it is only for testing against a local copy.
    /// </summary>
    public string SiteUrl { get; set; }

    /// <summary>
    /// Gets or sets what each of the plugin's tags starts with, before a space, so they can't be mistaken for anyone else's.
    /// Empty for no prefix.
    /// </summary>
    public string TagPrefix { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether movies get tags such as "iiahm: christmas movie".
    /// </summary>
    public bool EnableTags { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether movies get shape tags such as "iiahm: technically christmas", for movies set at
    /// the holiday that don't feel festive.
    /// </summary>
    public bool EnableTechnicallyTags { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether movies get shape tags such as "iiahm: halloween vibes", for movies that feel
    /// like the holiday without showing it.
    /// </summary>
    public bool EnableVibesTags { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the plugin keeps a "Seasonal" collection.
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
    /// Gets or sets what a movie's visuals, themes and tradition scores must average for it to count with too few votes.
    /// </summary>
    public int MinAverage { get; set; }

    /// <summary>
    /// Gets or sets how many days before a holiday its season starts.
    /// </summary>
    public int SeasonDays { get; set; }

    /// <summary>
    /// Gets or sets which of the site's holidays the plugin uses.
    /// </summary>
    public HolidaySelection HolidaySelection { get; set; }

    /// <summary>
    /// Gets or sets the holidays left out when using every holiday, by the site's key for them, such as "valentines".
    /// Kept separately from <see cref="IncludedHolidays"/>, so switching between the two loses neither list.
    /// </summary>
#pragma warning disable CA1819 // Jellyfin saves settings with XmlSerializer, which needs a settable array
    public string[] ExcludedHolidays { get; set; }

    /// <summary>
    /// Gets or sets the only holidays used when picking them one by one, by the site's key for them.
    /// </summary>
    public string[] IncludedHolidays { get; set; }
#pragma warning restore CA1819
}
