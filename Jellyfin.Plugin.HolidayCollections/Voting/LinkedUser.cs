using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// One Jellyfin user's link to their account on the site.
/// </summary>
internal sealed class LinkedUser
{
    /// <summary>Gets or sets the key that votes as them.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the address of the site the key is from. It's never sent anywhere else.</summary>
    public string Site { get; set; } = string.Empty;

    /// <summary>Gets or sets when they linked.</summary>
    public DateTime LinkedAt { get; set; }

    /// <summary>Gets or sets a value indicating whether the site refused the key, as after it's revoked there.</summary>
    public bool Broken { get; set; }

    /// <summary>Gets or sets their voting playlists, by holiday key.</summary>
    public Dictionary<string, Ballot> Ballots { get; set; } = [];
}
