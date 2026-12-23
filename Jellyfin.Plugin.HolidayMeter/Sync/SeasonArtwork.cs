using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayMeter.Sync;

/// <summary>
/// Gives the "Seasonal" collection a poster, backdrops and thumb from its top movies' images, and a logo with its name. An
/// image someone picked or removed themselves is left alone.
/// </summary>
public sealed class SeasonArtwork
{
    private readonly IProviderManager _providerManager;
    private readonly ILogger<SeasonArtwork> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonArtwork"/> class.
    /// </summary>
    /// <param name="providerManager">The provider manager.</param>
    /// <param name="logger">The logger.</param>
    public SeasonArtwork(IProviderManager providerManager, ILogger<SeasonArtwork> logger)
    {
        _providerManager = providerManager;
        _logger = logger;
    }

    // Movies come best first.
    internal async Task ApplyAsync(BoxSet collection, IReadOnlyList<string> holidays, IReadOnlyList<BaseItem> movies, SyncLedger ledger, CancellationToken cancellationToken)
    {
        var posters = ImagesOf(movies, ImageType.Primary);
        var backdrops = ImagesOf(movies, ImageType.Backdrop);
        var name = string.Join('|', holidays);

        await SetAsync(ImageType.Logo, name, () => [(ArtworkPainter.Logo(holidays), "image/png")]).ConfigureAwait(false);
        if (posters.Count > 0)
        {
            var used = posters.Count < 4 ? posters.Take(1).ToList() : posters;
            await SetAsync(ImageType.Primary, Describe(used), () => [(ArtworkPainter.Poster(Paths(used)), "image/jpeg")]).ConfigureAwait(false);
        }

        if (backdrops.Count > 0)
        {
            await SetAsync(ImageType.Thumb, name + "|" + Describe(backdrops.Take(1)), () => [(ArtworkPainter.Thumb(backdrops[0].Path, holidays), "image/jpeg")]).ConfigureAwait(false);
            await SetAsync(ImageType.Backdrop, Describe(backdrops), () => backdrops.Select(b => (File.ReadAllBytes(b.Path), MimeTypes.GetMimeType(b.Path))).ToList()).ConfigureAwait(false);
        }

        async Task SetAsync(ImageType kind, string source, Func<IReadOnlyList<(byte[] Bytes, string MimeType)>> make)
        {
            try
            {
                var given = ledger.Images.GetValueOrDefault(kind);
                if (given?.Source == source || !IsOurs(collection, kind, given))
                {
                    return;
                }

                // Made before the old ones go, in case that fails
                var images = make();
                for (var i = collection.GetImages(kind).Count() - 1; i >= 0; i--)
                {
                    await collection.DeleteImageAsync(kind, i).ConfigureAwait(false);
                }

                for (var i = 0; i < images.Count; i++)
                {
                    // The provider manager closes the stream
                    await _providerManager.SaveImage(collection, new MemoryStream(images[i].Bytes), images[i].MimeType, kind, i, cancellationToken).ConfigureAwait(false);
                }

                await collection.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
                ledger.Images[kind] = new GivenImage { Source = source, Hash = HashOf(collection, kind) };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Tags and movies matter more than a picture
                _logger.LogError(ex, "Holiday Meter couldn't set the {Kind} image of its Seasonal collection", kind);
            }
        }
    }

    // The first image of that kind of the first four movies that have one. Jellyfin keeps them on the server.
    private static List<ItemImageInfo> ImagesOf(IEnumerable<BaseItem> movies, ImageType kind) =>
        movies.Select(m => m.GetImageInfo(kind, 0)).Where(i => i is { IsLocalFile: true } && File.Exists(i.Path)).Take(4).ToList();

    private static List<string> Paths(IEnumerable<ItemImageInfo> images) => images.Select(i => i.Path).ToList();

    private static string Describe(IEnumerable<ItemImageInfo> images) =>
        string.Join('|', images.Select(i => i.Path + "@" + File.GetLastWriteTimeUtc(i.Path).Ticks.ToString(CultureInfo.InvariantCulture)));

    // Whether the plugin may set this kind: it put the current image there, or nobody chose one yet.
    private static bool IsOurs(BoxSet collection, ImageType kind, GivenImage? given)
    {
        if (given is not null)
        {
            return string.Equals(HashOf(collection, kind), given.Hash, StringComparison.Ordinal);
        }

        // Jellyfin can make a collage of its own, which it keeps in its metadata folder. Images people pick go in the
        // collection's folder.
        var made = Path.GetFullPath(collection.GetInternalMetadataPath()) + Path.DirectorySeparatorChar;
        return collection.GetImages(kind).All(i => i.IsLocalFile && Path.GetFullPath(i.Path).StartsWith(made, StringComparison.Ordinal));
    }

    // Jellyfin doesn't keep backdrops in order, so it doesn't count.
    private static string HashOf(BoxSet collection, ImageType kind) =>
        string.Join('|', collection.GetImages(kind)
            .Select(i => i.IsLocalFile && File.Exists(i.Path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(i.Path))) : "missing")
            .Order(StringComparer.Ordinal));
}
