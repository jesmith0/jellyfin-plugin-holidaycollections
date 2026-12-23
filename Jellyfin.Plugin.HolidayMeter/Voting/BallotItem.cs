using System;

namespace Jellyfin.Plugin.HolidayMeter.Voting;

/// <summary>A movie in a voting playlist.</summary>
internal readonly record struct BallotItem(Guid ItemId, string? TmdbId);
