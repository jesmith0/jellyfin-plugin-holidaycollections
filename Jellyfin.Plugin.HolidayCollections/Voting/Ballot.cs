using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// One person's two voting playlists for a holiday, and the votes already sent from them.
/// </summary>
internal sealed class Ballot
{
    /// <summary>Gets or sets the "a Christmas movie" playlist.</summary>
    public Guid YesPlaylistId { get; set; }

    /// <summary>Gets or sets the "not a Christmas movie" playlist.</summary>
    public Guid NoPlaylistId { get; set; }

    /// <summary>Gets or sets the day its season was over while votes were still waiting to be sent.</summary>
    public DateOnly? ClosedOn { get; set; }

    /// <summary>Gets or sets the votes the site has, by TMDb id.</summary>
    public Dictionary<string, SentVote> Sent { get; set; } = [];

    // The playlist for one answer.
    public Guid PlaylistId(bool agree) => agree ? YesPlaylistId : NoPlaylistId;

    // Records the playlist for one answer.
    public void SetPlaylistId(bool agree, Guid id)
    {
        if (agree)
        {
            YesPlaylistId = id;
        }
        else
        {
            NoPlaylistId = id;
        }
    }
}
