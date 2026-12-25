using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Mime;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.HolidayCollections.Configuration;
using Jellyfin.Plugin.HolidayCollections.Voting;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// Serves the settings page. Browsers won't let the page read the site's API directly, so the server fetches it.
/// </summary>
[ApiController]
[Route("HolidayCollections")]
[Authorize(Policy = Policies.RequiresElevation)]
public class HolidayCollectionsController : ControllerBase
{
    private readonly HolidayApiClient _api;
    private readonly VoteStore _store;
    private readonly LinkService _links;
    private readonly IUserManager _userManager;
    private readonly ILogger<HolidayCollectionsController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HolidayCollectionsController"/> class.
    /// </summary>
    /// <param name="api">The holiday list client.</param>
    /// <param name="store">The record of links and votes.</param>
    /// <param name="links">The link service.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="logger">The logger.</param>
    public HolidayCollectionsController(HolidayApiClient api, VoteStore store, LinkService links, IUserManager userManager, ILogger<HolidayCollectionsController> logger)
    {
        _api = api;
        _store = store;
        _links = links;
        _userManager = userManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets who has linked an account to vote with. Their keys are never sent.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The linked users, by name.</returns>
    [HttpGet("Voters")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<Voter>>> GetVoters(CancellationToken cancellationToken)
    {
        var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
        return state.Users
            .Select(u => (User: _userManager.GetUserById(u.Key), Link: u.Value))
            .Where(u => u.User is not null)
            .Select(u => new Voter { UserId = u.User!.Id, UserName = u.User.Username, LinkedAt = u.Link.LinkedAt, Broken = u.Link.Broken })
            .OrderBy(v => v.UserName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Unlinks someone and removes their voting playlists. Their votes stay on the site.
    /// </summary>
    /// <param name="userId">The Jellyfin user.</param>
    /// <param name="force">Whether to unlink even if votes are still waiting to be sent.</param>
    /// <returns>Nothing, 404 when they aren't linked, or 409 with how many votes are still waiting.</returns>
    [HttpDelete("Voters/{userId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> Unlink([FromRoute] Guid userId, [FromQuery] bool force = false)
    {
        var result = await _links.UnlinkAsync(userId, force).ConfigureAwait(false);
        if (result.Unsent > 0)
        {
            return Conflict(new { unsent = result.Unsent });
        }

        return result.WasLinked ? NoContent() : NotFound();
    }

    /// <summary>
    /// Gets the holidays an admin can choose from: every one on the site but the catch-all "holiday".
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The holidays, or 502 when the site can't be reached.</returns>
    [HttpGet("Holidays")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<IEnumerable<HolidayInfo>>> GetHolidays(CancellationToken cancellationToken)
    {
        var siteUrl = Plugin.Instance?.Configuration.SiteUrl ?? PluginConfiguration.DefaultSiteUrl;
        try
        {
            var holidays = await _api.GetHolidaysAsync(siteUrl, cancellationToken).ConfigureAwait(false);
            return Ok(holidays.Where(h => !h.Generic).ToList());
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or System.IO.InvalidDataException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Holiday Collections couldn't load the holiday list from {Site}", siteUrl);
            return StatusCode(StatusCodes.Status502BadGateway, "Couldn't reach " + siteUrl);
        }
    }
}
