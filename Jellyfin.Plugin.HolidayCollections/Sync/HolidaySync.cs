using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.HolidayCollections.Api;
using Jellyfin.Plugin.HolidayCollections.Configuration;
using Jellyfin.Plugin.HolidayCollections.Voting;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// Downloads each holiday's list and applies it to the library: tags such as "Christmas movie" and
/// "Technically Christmas", and one "Seasonal" collection that follows the calendar.
/// </summary>
public sealed class HolidaySync : IDisposable
{
    // An id that marks the collection as the plugin's own, kept with its IMDb and TMDb ids
    private const string CollectionMark = "HolidayCollections";

    private readonly ILibraryManager _libraryManager;
    private readonly ICollectionManager _collectionManager;
    private readonly HolidayApiClient _api;
    private readonly VoteSync _votes;
    private readonly SeasonArtwork _artwork;
    private readonly ILocalizationManager _localization;
    private readonly ILogger<HolidaySync> _logger;

    // A change someone makes to the collection is rated right away, even during a sync
    private readonly SemaphoreSlim _ratingLock = new(1, 1);

    // The daily task and the post-scan task can fire together
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="HolidaySync"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="collectionManager">The collection manager.</param>
    /// <param name="api">The holiday list client.</param>
    /// <param name="votes">The vote sync, which needs the holidays' dates.</param>
    /// <param name="artwork">The collection's images.</param>
    /// <param name="localization">The localization manager, which knows how strict a rating is.</param>
    /// <param name="logger">The logger.</param>
    public HolidaySync(ILibraryManager libraryManager, ICollectionManager collectionManager, HolidayApiClient api, VoteSync votes, SeasonArtwork artwork, ILocalizationManager localization, ILogger<HolidaySync> logger)
    {
        _libraryManager = libraryManager;
        _collectionManager = collectionManager;
        _api = api;
        _votes = votes;
        _artwork = artwork;
        _localization = localization;
        _logger = logger;
    }

    /// <summary>
    /// Downloads the lists and updates tags and the collection.
    /// </summary>
    /// <param name="progress">Progress, 0 to 100.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the sync is done.</returns>
    public async Task RunAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance ?? throw new InvalidOperationException("Holiday Collections isn't loaded");
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var config = plugin.Configuration;
            var ledgerPath = plugin.LedgerPath;

            // Holidays the admin turned off aren't downloaded, so their tags are removed and they leave the collection
            var listed = await _api.GetHolidaysAsync(config.SiteUrl, cancellationToken).ConfigureAwait(false);
            IReadOnlyDictionary<string, HolidaySeason> known = new Dictionary<string, HolidaySeason>();
            try
            {
                known = await _votes.RecordHolidaysAsync(listed, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Voting's own file can be unreadable or the disk full; tags don't depend on it
                _logger.LogError(ex, "Holiday Collections couldn't save the holiday dates for voting");
            }

            var holidays = listed
                .Where(h => HolidayRules.IsWanted(h, config))
                .ToList();
            progress.Report(5);

            // TMDb id to the holidays the movie counts for, and to its shape tags
            var qualified = new Dictionary<string, List<HolidayInfo>>(StringComparer.Ordinal);
            var scores = new Dictionary<(string TmdbId, string Holiday), int>();
            var shapeTags = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (var i = 0; i < holidays.Count; i++)
            {
                var holiday = holidays[i];
                var list = await _api.GetHolidayMoviesAsync(config.SiteUrl, holiday.Slug, cancellationToken).ConfigureAwait(false);
                foreach (var movie in list)
                {
                    var key = movie.TmdbId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    // A list can repeat a movie, and the movie should still get each tag once
                    if (HolidayRules.Qualifies(movie, config))
                    {
                        AddOnce(qualified, key, holiday);
                        scores[(key, holiday.Value)] = movie.Score ?? 0;
                    }

                    foreach (var tag in HolidayRules.ShapeTagsFor(movie, holiday, config))
                    {
                        AddOnce(shapeTags, key, tag);
                    }
                }

                progress.Report(5 + (45.0 * (i + 1) / Math.Max(holidays.Count, 1)));
            }

            var movies = _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Movie],
                Recursive = true,
                // Movies without a TMDb id are included so ones that lost theirs have the plugin's tags removed
                IsVirtualItem = false,
            });
            List<HolidayInfo> QualifiedFor(BaseItem movie) =>
                movie.GetProviderId(MetadataProvider.Tmdb) is string id && qualified.TryGetValue(id, out var forMovie) ? forMovie : [];
            int ScoreFor(BaseItem movie, HolidayInfo holiday) =>
                movie.GetProviderId(MetadataProvider.Tmdb) is string id ? scores.GetValueOrDefault((id, holiday.Value)) : 0;
            List<string> TagsFor(BaseItem movie)
            {
                var tags = config.EnableTags ? QualifiedFor(movie).Select(HolidayRules.TagFor).ToList() : [];
                if (movie.GetProviderId(MetadataProvider.Tmdb) is string id && shapeTags.TryGetValue(id, out var shapes))
                {
                    tags.AddRange(shapes);
                }

                return tags.Distinct(StringComparer.Ordinal).ToList();
            }

            var ledger = await SyncLedger.LoadAsync(ledgerPath, _logger, cancellationToken).ConfigureAwait(false);
            int tagged, collected;
            try
            {
                tagged = await UpdateTagsAsync(movies, TagsFor, ledger, cancellationToken).ConfigureAwait(false);
                progress.Report(80);

                var today = DateOnly.FromDateTime(DateTime.Now);
                var inSeason = holidays
                    .Select(h => (Holiday: h, Date: HolidayRules.DateOf(h, known.GetValueOrDefault(h.Value)?.Date, today)))
                    .Where(h => HolidayRules.IsInSeason(h.Date, today, config.SeasonDays))
                    .OrderBy(h => h.Date)
                    .Select(h => h.Holiday)
                    .ToList();
                collected = await UpdateCollectionAsync(movies, QualifiedFor, ScoreFor, inSeason, ledger, config, cancellationToken).ConfigureAwait(false);
                ledger.CompletedBy = plugin.Version.ToString();
            }
            finally
            {
                // Saved even when the run is cancelled or fails partway: tags already added must stay recorded as the
                // plugin's, or the next run would take them for someone else's and never remove them
                ledger.CompletedBy = plugin.IsUninstalled ? null : ledger.CompletedBy;
                await ledger.SaveAsync(ledgerPath, CancellationToken.None).ConfigureAwait(false);
            }

            progress.Report(100);
            _logger.LogInformation(
                "Holiday Collections synced {Holidays} holiday lists: {Matched} of {Movies} movies count for a holiday, {Tagged} had their tags changed, {Collected} are in the Seasonal collection",
                holidays.Count,
                movies.Count(m => QualifiedFor(m).Count > 0),
                movies.Count,
                tagged,
                collected);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _lock.Dispose();
        _ratingLock.Dispose();
    }

    internal static bool IsOurs(BoxSet collection) => collection.HasProviderId(CollectionMark);

    // Jellyfin gives a collection its mildest movie's rating each time movies are added. This one's images show movies that
    // Jellyfin hides from some people, so it gets the strictest. Returns how many movies it has.
    internal async Task<int> RateAsync(Guid collectionId)
    {
        await _ratingLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Fetched again, since what the caller has can be from before the last change
            if (_libraryManager.GetItemById(collectionId) is not BoxSet collection)
            {
                return 0;
            }

            var movies = collection.GetLinkedChildren();
            var before = (collection.OfficialRating, collection.InheritedParentalRatingValue, collection.InheritedParentalRatingSubValue, collection.LockedFields);
            collection.OfficialRating = HolidayRules.StrictestRating(movies.Select(RatingOf), r => _localization.GetRatingScore(r));

            // What Jellyfin filters by, which it otherwise only works out in a refresh
            var score = collection.GetParentalRatingScore();
            collection.InheritedParentalRatingValue = score?.Score;
            collection.InheritedParentalRatingSubValue = score?.SubScore;

            // If someone unlocks the collection itself, a refresh would bring the mildest one back
            if (!collection.LockedFields.Contains(MetadataField.OfficialRating))
            {
                collection.LockedFields = [.. collection.LockedFields, MetadataField.OfficialRating];
            }

            if (before != (collection.OfficialRating, collection.InheritedParentalRatingValue, collection.InheritedParentalRatingSubValue, collection.LockedFields))
            {
                var saved = false;
                try
                {
                    await collection.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, CancellationToken.None).ConfigureAwait(false);
                    saved = true;
                }
                finally
                {
                    // So the next sync sees that it still has to be saved
                    if (!saved)
                    {
                        (collection.OfficialRating, collection.InheritedParentalRatingValue, collection.InheritedParentalRatingSubValue, collection.LockedFields) = before;
                    }
                }
            }

            return movies.Count;
        }
        finally
        {
            _ratingLock.Release();
        }
    }

    // Whether this version of the plugin has finished a sync. Waits for one that's running.
    internal async Task<bool> HasSyncedAsync(CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance ?? throw new InvalidOperationException("Holiday Collections isn't loaded");
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ledger = await SyncLedger.LoadAsync(plugin.LedgerPath, _logger, cancellationToken).ConfigureAwait(false);
            return string.Equals(ledger.CompletedBy, plugin.Version.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<int> UpdateTagsAsync(
        IReadOnlyList<BaseItem> movies,
        Func<BaseItem, List<string>> tagsFor,
        SyncLedger ledger,
        CancellationToken cancellationToken)
    {
        var changed = 0;
        var seen = new HashSet<Guid>();
        foreach (var movie in movies)
        {
            seen.Add(movie.Id);
            cancellationToken.ThrowIfCancellationRequested();
            var owned = ledger.Tags.GetValueOrDefault(movie.Id) ?? [];
            // A locked Tags field means hands off, so what the plugin added earlier stays recorded for later
            if (movie.LockedFields.Contains(MetadataField.Tags))
            {
                continue;
            }

            var wanted = tagsFor(movie);
            var tags = movie.Tags.ToList();
            var toRemove = owned.Where(t => !wanted.Contains(t, StringComparer.Ordinal)).ToList();
            // A tag already there that the plugin didn't add belongs to someone else, so it isn't recorded as ours
            var toAdd = wanted.Where(t => !tags.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();

            tags.RemoveAll(t => toRemove.Contains(t, StringComparer.Ordinal));
            tags.AddRange(toAdd);
            var nowOwned = owned.Where(t => wanted.Contains(t, StringComparer.Ordinal)).Concat(toAdd).Distinct(StringComparer.Ordinal).ToList();
            if (toAdd.Count > 0 || toRemove.Count > 0)
            {
                // Tags about to be added are recorded first and tags about to be removed stay recorded until the write
                // succeeds, so a failed or cancelled write never leaves a plugin tag that the plugin no longer owns
                SetOwned(ledger, movie.Id, owned.Concat(toAdd).Distinct(StringComparer.Ordinal).ToList());
                movie.Tags = [.. tags];
                await movie.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
                changed++;
            }

            SetOwned(ledger, movie.Id, nowOwned);
        }

        // Movies that left the library take their records with them. One that is only missing from this run's query
        // keeps its record, so its tags can still be removed later.
        foreach (var id in ledger.Tags.Keys.Where(id => !seen.Contains(id) && _libraryManager.GetItemById(id) is null).ToList())
        {
            ledger.Tags.Remove(id);
        }

        return changed;
    }

    /// <summary>
    /// Finds a seasonal collection the plugin made but lost track of, as when its record was damaged, so the plugin
    /// takes it over instead of making a second one and leaving the first behind for good. It goes by the plugin's mark, not
    /// the name, which someone could give a collection of their own.
    /// </summary>
    private BoxSet? FindSeasonCollection()
    {
        var found = _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.BoxSet],
                Recursive = true,
            })
            .OfType<BoxSet>()
            .FirstOrDefault(c => IsOurs(c) && IsThere(c));
        if (found is not null)
        {
            _logger.LogInformation("Holiday Collections took over the collection {Name}, which it had lost track of", found.Name);
        }

        // Jellyfin's own copy of it, which adding movies changes
        return found is null ? null : _libraryManager.GetItemById(found.Id) as BoxSet ?? found;
    }

    // One deleted while Jellyfin was refreshing it comes back as a ghost: Jellyfin still has it by id, but no longer in the
    // collections folder.
    private bool IsThere(BoxSet collection) =>
        _libraryManager.GetItemIds(new InternalItemsQuery { ItemIds = [collection.Id], AncestorIds = [collection.ParentId], IncludeItemTypes = [BaseItemKind.BoxSet] }).Count > 0;

    private static void AddOnce<T>(Dictionary<string, List<T>> map, string key, T value)
    {
        if (!map.TryGetValue(key, out var values))
        {
            map[key] = values = [];
        }

        if (!values.Contains(value))
        {
            values.Add(value);
        }
    }

    private static void SetOwned(SyncLedger ledger, Guid movieId, List<string> owned)
    {
        if (owned.Count > 0)
        {
            ledger.Tags[movieId] = owned;
        }
        else
        {
            ledger.Tags.Remove(movieId);
        }
    }

    private async Task<int> UpdateCollectionAsync(
        IReadOnlyList<BaseItem> movies,
        Func<BaseItem, List<HolidayInfo>> qualifiedFor,
        Func<BaseItem, HolidayInfo, int> scoreFor,
        List<HolidayInfo> inSeason,
        SyncLedger ledger,
        PluginConfiguration config,
        CancellationToken cancellationToken)
    {
        var seasonValues = inSeason.Select(h => h.Value).ToHashSet(StringComparer.Ordinal);
        var wanted = config.EnableSeasonCollection
            ? movies.Where(m => qualifiedFor(m).Any(h => seasonValues.Contains(h.Value))).Select(m => m.Id).ToHashSet()
            : [];
        var season = inSeason.Select(h => h.Value).ToList();
        var existing = (ledger.CollectionId is Guid id && _libraryManager.GetItemById(id) is BoxSet known && IsThere(known) ? known : null) ?? FindSeasonCollection();
        ledger.CollectionId = existing?.Id;
        CollectionPlan? plan = null;
        if (existing is not null && config.EnableSeasonCollection && season.Count > 0)
        {
            if (LoadRecord(existing) is not CollectionRecord loaded)
            {
                // Without it, people's changes would be undone, so the collection waits for the next sync
                return await RateAsync(existing.Id).ConfigureAwait(false);
            }

            plan = PlanFor(existing, loaded);
        }

        // Out of season, the collection goes away rather than sitting empty for months. In season, movies people added keep it.
        if (wanted.Count == 0 && plan?.HasPeoplesMovies != true)
        {
            if (existing is not null)
            {
                _libraryManager.DeleteItem(existing, new DeleteOptions { DeleteFileLocation = true }, notifyParentItem: true);
                _logger.LogInformation("Holiday Collections removed its Seasonal collection: nothing is in season");
            }

            ledger.CollectionId = null;
            return 0;
        }

        var name = HolidayRules.CollectionName(inSeason);
        var isNew = existing is null;
        if (existing is null)
        {
            // Made empty, so its images are there before its movies: Jellyfin refreshes it in the background when movies are
            // added, and can make a collage if there's no poster yet
            existing = await _collectionManager.CreateCollectionAsync(new CollectionCreationOptions
            {
                Name = name,
                IsLocked = true,
                ProviderIds = new Dictionary<string, string> { [CollectionMark] = "season" },
            }).ConfigureAwait(false);
            ledger.CollectionId = existing.Id;
            _logger.LogInformation("Holiday Collections made the collection {Name}", name);
        }

        var (record, contents, lastSeason, toAdd, toRemove, _) = plan ?? PlanFor(existing, new CollectionRecord());
        SaveRecord(record, existing);

        // Jellyfin can hide unrated movies from people who still see a rated collection, so its images leave them out
        var adding = toAdd.ToHashSet();
        var removing = toRemove.ToHashSet();
        var anyRated = existing.GetLinkedChildren().Where(m => !removing.Contains(m.Id)).Concat(movies.Where(m => adding.Contains(m.Id))).Any(IsRated);

        // Two copies of a movie count once
        var best = movies
            .Where(m => wanted.Contains(m.Id) && !contents.RemovedByHand.ContainsKey(m.Id) && (!anyRated || IsRated(m)))
            .OrderByDescending(m => inSeason.Max(h => scoreFor(m, h)))
            .ThenBy(m => m.Name, StringComparer.Ordinal)
            .DistinctBy(m => m.GetProviderId(MetadataProvider.Tmdb))
            .ToList();
        try
        {
            await _artwork.ApplyAsync(existing, inSeason.Select(h => h.Label).ToList(), best, record, cancellationToken).ConfigureAwait(false);
            await DescribeAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (isNew)
        {
            // Better without all its images than without movies
            await SetMoviesAsync().ConfigureAwait(false);
            throw;
        }

        return await SetMoviesAsync().ConfigureAwait(false);

        async Task DescribeAsync()
        {
            var standard = HolidayRules.CollectionOverview(inSeason);
            var overview = record.OverviewFor(existing.Overview, standard, lastSeason, season);
            if (!string.Equals(existing.Overview ?? string.Empty, overview, StringComparison.Ordinal) || !string.Equals(existing.Name, name, StringComparison.Ordinal))
            {
                // Noted first, so if this is cut short the text isn't taken for someone's own
                if (string.Equals(overview, standard, StringComparison.Ordinal))
                {
                    record.Overviews = [existing.Overview ?? string.Empty, standard];
                    SaveRecord(record, existing);
                }

                existing.Name = name;
                existing.Overview = overview;
                await existing.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
            }

            if (string.Equals(overview, standard, StringComparison.Ordinal))
            {
                record.Overviews = [standard];
            }
        }

        CollectionPlan PlanFor(BoxSet collection, CollectionRecord record)
        {
            // Jellyfin gives up on a movie whose file was missing, even once it's back, unless it's told to look again
            foreach (var link in collection.LinkedChildren.Where(l => l.ItemId == Guid.Empty))
            {
                link.ItemId = null;
            }

            var current = collection.GetLinkedChildren().Select(c => c.Id).ToHashSet();
            // Without a record, as after updating from 0.1.1, what's there counts as the plugin's
            record.Movies ??= new CollectionMovies { Given = [.. current] };
            var lastSeason = record.Movies.Season.Count > 0 ? record.Movies.Season : season;
            var library = movies.DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => m.GetProviderId(MetadataProvider.Tmdb));
            var (toAdd, toRemove) = record.Movies.Plan(current, wanted, library, g => library.ContainsKey(g) || _libraryManager.GetItemById(g) is not null, season);
            var hasPeoples = record.Movies.AddedByHand.Keys.Any(g => current.Contains(g) || toAdd.Contains(g));
            return new CollectionPlan(record, record.Movies, lastSeason, toAdd, toRemove, hasPeoples);
        }

        async Task<int> SetMoviesAsync()
        {
            if (toAdd.Count > 0)
            {
                await _collectionManager.AddToCollectionAsync(existing.Id, toAdd).ConfigureAwait(false);
            }

            if (toRemove.Count > 0)
            {
                await _collectionManager.RemoveFromCollectionAsync(existing.Id, toRemove).ConfigureAwait(false);
            }

            contents.Done(toRemove);
            SaveRecord(record, existing);
            return await RateAsync(existing.Id).ConfigureAwait(false);
        }
    }

    // Null when it's there but can't be read right now.
    private CollectionRecord? LoadRecord(BoxSet collection)
    {
        try
        {
            return CollectionRecord.Load(collection.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Holiday Collections couldn't read its record in {Folder}, so it leaves the collection as it is until the next sync", collection.Path);
            return null;
        }
    }

    // One that can't be written costs people's changes, not the whole collection.
    private void SaveRecord(CollectionRecord record, BoxSet collection)
    {
        try
        {
            record.Save(collection.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Holiday Collections couldn't save its record in {Folder}, so changes people make to the collection may be undone", collection.Path);
        }
    }

    // As Jellyfin's parental controls see it: a custom rating comes first, and both can come from the movie's folder or library.
    private static string? RatingOf(BaseItem movie) =>
        string.IsNullOrEmpty(movie.CustomRatingForComparison) ? movie.OfficialRatingForComparison : movie.CustomRatingForComparison;

    private bool IsRated(BaseItem movie) => RatingOf(movie) is string rating && !string.IsNullOrWhiteSpace(rating) && _localization.GetRatingScore(rating) is not null;

    private sealed record CollectionPlan(CollectionRecord Record, CollectionMovies Movies, List<string> LastSeason, List<Guid> ToAdd, List<Guid> ToRemove, bool HasPeoplesMovies);
}
