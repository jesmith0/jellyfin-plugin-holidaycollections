using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Jellyfin.Plugin.HolidayCollections.Configuration;
using Jellyfin.Plugin.HolidayCollections.Sync;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.HolidayCollections;

/// <summary>
/// Holiday Collections: holiday movie scores and seasonal collections from isitaholidaymovie.com.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Instance of the <see cref="IApplicationPaths"/> interface.</param>
    /// <param name="xmlSerializer">Instance of the <see cref="IXmlSerializer"/> interface.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <inheritdoc />
    public override string Name => "Holiday Collections";

    /// <inheritdoc />
    public override string Description => "Holiday movie scores and seasonal collections from Is It a Holiday Movie?";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("1ecb2223-5432-454c-8640-c2c9ef148281");

    /// <summary>
    /// Gets the current plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    // Uninstalled, but still running until Jellyfin restarts
    internal bool IsUninstalled { get; private set; }

    // Kept when the plugin is uninstalled, so a reinstalled one still knows which tags it added
    internal string LedgerPath => Path.Join(DataFolderPath, "ledger.json");

    /// <inheritdoc />
    public override void OnUninstalling()
    {
        IsUninstalled = true;
        try
        {
            SyncLedger.ForgetCompleted(LedgerPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Not worth stopping the uninstall for: if it's installed again, it syncs at 3 AM or after a scan instead
        }

        base.OnUninstalling();
    }

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.configPage.html", GetType().Namespace)
            }
        ];
    }
}
