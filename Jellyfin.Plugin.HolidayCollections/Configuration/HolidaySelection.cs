namespace Jellyfin.Plugin.HolidayCollections.Configuration;

/// <summary>
/// Which of the site's holidays the plugin uses.
/// </summary>
public enum HolidaySelection
{
    /// <summary>
    /// Every holiday on the site except <see cref="PluginConfiguration.ExcludedHolidays"/>. Holidays the site adds
    /// later are used automatically.
    /// </summary>
    AllExcept,

    /// <summary>
    /// Only <see cref="PluginConfiguration.IncludedHolidays"/>. Holidays the site adds later are left out.
    /// </summary>
    OnlyPicked,
}
