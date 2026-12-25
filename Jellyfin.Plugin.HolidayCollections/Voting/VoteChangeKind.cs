namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>What a <see cref="VoteChange"/> does.</summary>
internal enum VoteChangeKind
{
    /// <summary>Casts or changes a vote.</summary>
    Cast,

    /// <summary>Takes a vote back.</summary>
    TakeBack,

    /// <summary>Stops tracking a vote, which stays on the site.</summary>
    Forget,
}
