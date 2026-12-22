using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.HolidayMeter.Voting;

/// <summary>
/// One person's two voting playlists for a holiday, and the votes already sent from them.
/// </summary>
internal sealed class Ballot
{
    /// <summary>Gets or sets the "a Christmas movie" playlist.</summary>
    public Guid YesPlaylistId { get; set; }

    /// <summary>Gets or sets the "not a Christmas movie" playlist.</summary>
    public Guid NoPlaylistId { get; set; }

    /// <summary>Gets or sets the votes the site has, by TMDb id.</summary>
    public Dictionary<string, SentVote> Sent { get; set; } = [];
}
