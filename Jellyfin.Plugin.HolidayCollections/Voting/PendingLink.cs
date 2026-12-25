using System;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>A code someone was given and what became of it.</summary>
internal sealed class PendingLink(string code, string verifyUrl, DateTime expiresAt)
{
    /// <summary>Gets the code.</summary>
    public string Code { get; } = code;

    /// <summary>Gets the page to approve it on.</summary>
    public string VerifyUrl { get; } = verifyUrl;

    /// <summary>Gets when it stops working.</summary>
    public DateTime ExpiresAt { get; } = expiresAt;

    /// <summary>Gets or sets what became of it.</summary>
    public PendingState State { get; set; }
}
