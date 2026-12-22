using System;

namespace Jellyfin.Plugin.HolidayMeter.Voting;

/// <summary>
/// A vote the site has been told about.
/// </summary>
internal sealed class SentVote
{
    /// <summary>Gets or sets a value indicating whether the vote was yes.</summary>
    public bool Agree { get; set; }

    /// <summary>Gets or sets the library item it came from.</summary>
    public Guid ItemId { get; set; }

    /// <summary>Gets or sets a value indicating whether the site refused the movie, so there's nothing to take back.</summary>
    public bool Rejected { get; set; }

    /// <summary>Gets or sets a value indicating whether to send it again, as after linking again, maybe to another account.</summary>
    public bool Resend { get; set; }
}
