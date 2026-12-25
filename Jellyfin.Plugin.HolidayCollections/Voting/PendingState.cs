namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>What became of a code.</summary>
internal enum PendingState
{
    /// <summary>Not approved yet.</summary>
    Waiting,

    /// <summary>Expired or cancelled.</summary>
    Expired,

    /// <summary>The account has as many keys as it can.</summary>
    TooManyKeys,
}
