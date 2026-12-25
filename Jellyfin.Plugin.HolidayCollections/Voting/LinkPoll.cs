namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>What the site says about a code.</summary>
internal enum LinkPoll
{
    /// <summary>Not approved yet.</summary>
    Waiting,

    /// <summary>Approved, with a key.</summary>
    Approved,

    /// <summary>Expired or cancelled.</summary>
    Expired,

    /// <summary>The account has as many keys as it can.</summary>
    TooManyKeys,
}
