using System;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>One change to make on the site.</summary>
internal readonly record struct VoteChange(VoteChangeKind Kind, string TmdbId, bool Agree, Guid ItemId, bool RemoveFromOther);
