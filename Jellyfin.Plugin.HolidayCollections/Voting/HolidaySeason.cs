using System;

namespace Jellyfin.Plugin.HolidayCollections.Voting;

/// <summary>
/// A holiday and the date its season is counted from.
/// </summary>
internal sealed record HolidaySeason(string Value, string Slug, string Label, string? Emoji, DateOnly Date);
