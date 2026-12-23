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
    internal async Task ApplyAsync(BoxSet collection, IReadOnlyList<string> holidays, IReadOnlyList<BaseItem> movies, CancellationToken cancellationToken)
    {
        var name = string.Join('|', holidays);
        var posters = new Recipe(ImageType.Primary, string.Empty, p => p.Count < 4 ? 1 : 4, p => [(ArtworkPainter.Poster(p), "image/jpeg")]);
        var thumb = new Recipe(ImageType.Backdrop, name + "|", _ => 1, p => [(ArtworkPainter.Thumb(p[0], holidays), "image/jpeg")]);
        var backdrops = new Recipe(ImageType.Backdrop, string.Empty, _ => 4, p => p.Select(b => (File.ReadAllBytes(b), MimeTypes.GetMimeType(b))).ToList());
        var logo = new Recipe(null, name, _ => 0, _ => [(ArtworkPainter.Logo(holidays), "image/png")]);

        var record = ArtworkRecord.Load(collection.Path);
        foreach (var (kind, recipe) in new[] { (ImageType.Logo, logo), (ImageType.Primary, posters), (ImageType.Thumb, thumb), (ImageType.Backdrop, backdrops) })
        {
            try
            {
                await SetAsync(collection, kind, recipe, movies, record, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Tags and movies matter more than a picture
                _logger.LogError(ex, "Holiday Meter couldn't set the {Kind} image of its Seasonal collection", kind);
            }
        }
    }

    private async Task SetAsync(BoxSet collection, ImageType kind, Recipe recipe, IReadOnlyList<BaseItem> movies, ArtworkRecord record, CancellationToken cancellationToken)
    {
        var given = record.Images.GetValueOrDefault(kind);
        if (!IsOurs(collection, kind, given))
        {
            return;
        }

        // The best movies' images, passing over any that can't be read
        var unreadable = new HashSet<string>(StringComparer.Ordinal);
        List<string> used;
        string source;
        while (true)
        {
            used = recipe.From is ImageType from ? ImagesOf(movies, from, unreadable) : [];
            used = used.Take(recipe.Count(used)).ToList();
            source = recipe.Label + string.Join('|', used.Select(p => p + "@" + File.GetLastWriteTimeUtc(p).Ticks.ToString(CultureInfo.InvariantCulture)));
            if (given is { Unfinished: false } && string.Equals(given.Source, source, StringComparison.Ordinal))
            {
                return;
            }

            var bad = used.Where(p => !ArtworkPainter.CanRead(p)).ToList();
            if (bad.Count == 0)
            {
                break;
            }

            unreadable.UnionWith(bad);
        }

        // With nothing to make it from, the plugin's old one goes: it can name or show another holiday
        var images = recipe.From is not null && used.Count == 0 ? [] : recipe.Make(used);
        if (images.Count == 0 && given is null)
        {
            return;
        }

        // Noted before anything changes, so a run that's cut short is finished by the next one
        var hashes = images.Select(i => Convert.ToHexString(SHA256.HashData(i.Bytes))).ToList();
        record.Images[kind] = new GivenImage { Hashes = [.. given?.Hashes ?? [], .. HashesOf(collection, kind), .. hashes], Unfinished = true };
        record.Save(collection.Path);

        for (var i = collection.GetImages(kind).Count() - 1; i >= 0; i--)
        {
            await collection.DeleteImageAsync(kind, i).ConfigureAwait(false);
        }

        for (var i = 0; i < images.Count; i++)
        {
            using var stream = new MemoryStream(images[i].Bytes);
            await _providerManager.SaveImage(collection, stream, images[i].MimeType, kind, i, cancellationToken).ConfigureAwait(false);
        }

        await collection.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, cancellationToken).ConfigureAwait(false);
        if (images.Count == 0)
        {
            record.Images.Remove(kind);
        }
        else
        {
            record.Images[kind] = new GivenImage { Source = source, Hashes = hashes };
        }

        record.Save(collection.Path);
    }

    // The first image of that kind of the first four movies that have one. Jellyfin keeps them on the server.
    private static List<string> ImagesOf(IEnumerable<BaseItem> movies, ImageType kind, HashSet<string> except) =>
        movies.Select(m => m.GetImageInfo(kind, 0))
            .Where(i => i is { IsLocalFile: true } && !except.Contains(i.Path) && File.Exists(i.Path))
            .Select(i => i.Path)
            .Take(4)
            .ToList();

    // Whether the plugin may set this kind: it put the current images there, or nobody chose one yet.
    private static bool IsOurs(BoxSet collection, ImageType kind, GivenImage? given)
    {
        if (given is not null)
        {
            // Jellyfin doesn't keep backdrops in order, so it doesn't count
            var current = HashesOf(collection, kind);
            return given.Unfinished
                ? current.All(h => h.Length == 0 || given.Hashes.Contains(h))
                : current.Order(StringComparer.Ordinal).SequenceEqual(given.Hashes.Order(StringComparer.Ordinal));
        }

        // Jellyfin can make a collage of its own, which it keeps in its metadata folder. Images people pick go in the
        // collection's folder.
        var made = Path.GetFullPath(collection.GetInternalMetadataPath()) + Path.DirectorySeparatorChar;
        return collection.GetImages(kind).All(i => i.IsLocalFile && Path.GetFullPath(i.Path).StartsWith(made, StringComparison.Ordinal));
    }

    // Empty for an image whose file is gone.
    private static List<string> HashesOf(BoxSet collection, ImageType kind) =>
        collection.GetImages(kind)
            .Select(i => i.IsLocalFile && File.Exists(i.Path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(i.Path))) : string.Empty)
            .ToList();

    // How one kind of image is made: from which kind of the movies' images (none for the logo), what else is on it, how many
    // of the images found it takes, and the drawing itself.
    private sealed record Recipe(ImageType? From, string Label, Func<List<string>, int> Count, Func<List<string>, IReadOnlyList<(byte[] Bytes, string MimeType)>> Make);
}
