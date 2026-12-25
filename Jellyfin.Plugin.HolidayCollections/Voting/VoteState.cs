using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// Who linked an account, and what each of them has voted from their playlists.
/// </summary>
internal sealed class VoteState
{
    /// <summary>Gets or sets the people who linked an account, by Jellyfin user id.</summary>
    public ConcurrentDictionary<Guid, LinkedUser> Users { get; set; } = new();

    /// <summary>Gets or sets the site's holidays by key. Replaced as a whole, never changed in place.</summary>
    public IReadOnlyDictionary<string, HolidaySeason> Seasons { get; set; } = new Dictionary<string, HolidaySeason>();

    /// <summary>Gets or sets when <see cref="Seasons"/> was last read from the site.</summary>
    public DateTime? SeasonsUpdated { get; set; }
}
