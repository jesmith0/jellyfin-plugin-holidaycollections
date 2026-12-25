using System;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>A movie in a voting playlist.</summary>
internal readonly record struct BallotItem(Guid ItemId, string? TmdbId);
