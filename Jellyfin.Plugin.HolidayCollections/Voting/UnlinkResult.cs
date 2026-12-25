namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// What happened when unlinking someone: whether they were linked, and how many votes still waiting to be sent stopped it.
/// </summary>
internal readonly record struct UnlinkResult(bool WasLinked, int Unsent);
