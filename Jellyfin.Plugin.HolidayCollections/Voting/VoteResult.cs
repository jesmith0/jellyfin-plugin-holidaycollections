namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>What happened to a vote.</summary>
internal enum VoteResult
{
    /// <summary>The site has it.</summary>
    Saved,

    /// <summary>The key doesn't work any more.</summary>
    KeyRefused,

    /// <summary>The site doesn't take votes on this movie.</summary>
    MovieRefused,

    /// <summary>Too many votes at once.</summary>
    TooMany,

    /// <summary>A problem on the site's side.</summary>
    Failed,
}
