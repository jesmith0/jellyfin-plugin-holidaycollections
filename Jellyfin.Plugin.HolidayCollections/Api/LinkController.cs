using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.HolidayCollections.Voting;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayCollections.Api;

/// <summary>
/// The page where each person links their own account, and what it needs. Everything here acts only for the signed-in
/// user who asks.
/// </summary>
[ApiController]
[Route("HolidayCollections/Link")]
[Authorize]
public class LinkController : ControllerBase
{
    private readonly LinkService _links;
    private readonly VoteStore _store;
    private readonly IAuthorizationContext _authorization;
    private readonly IServerApplicationHost _host;
    private readonly ILogger<LinkController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="LinkController"/> class.
    /// </summary>
    /// <param name="links">The link service.</param>
    /// <param name="store">The record of links and votes.</param>
    /// <param name="authorization">Tells who is asking.</param>
    /// <param name="host">The server.</param>
    /// <param name="logger">The logger.</param>
    public LinkController(LinkService links, VoteStore store, IAuthorizationContext authorization, IServerApplicationHost host, ILogger<LinkController> logger)
    {
        _links = links;
        _store = store;
        _authorization = authorization;
        _host = host;
        _logger = logger;
    }

    /// <summary>
    /// Gets the page. It's the same for everyone, and uses the browser's Jellyfin sign-in to ask for the rest.
    /// </summary>
    /// <returns>The page.</returns>
    [HttpGet]
    [AllowAnonymous]
    [Produces(MediaTypeNames.Text.Html)]
    public async Task<ContentResult> GetPage()
    {
        var stream = typeof(LinkController).Assembly.GetManifestResourceStream("Jellyfin.Plugin.HolidayCollections.Voting.linkPage.html")
            ?? throw new InvalidOperationException("The link page is missing from the plugin");
        using var reader = new StreamReader(stream);
        var html = await reader.ReadToEndAsync().ConfigureAwait(false);
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        // Not framed by other sites, so nobody can be tricked into clicking it
        Response.Headers.ContentSecurityPolicy = $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        Response.Headers.CacheControl = "no-store";
        return Content(html.Replace("{{nonce}}", nonce, StringComparison.Ordinal).Replace("{{server}}", WebUtility.HtmlEncode(_host.SystemId), StringComparison.Ordinal), "text/html; charset=utf-8");
    }

    /// <summary>
    /// Gets where the signed-in user is with linking.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The status.</returns>
    [HttpGet("Status")]
    [Produces(MediaTypeNames.Application.Json)]
    public async Task<ActionResult<LinkStatus>> GetStatus(CancellationToken cancellationToken)
    {
        var user = await GetUserAsync().ConfigureAwait(false);
        return user is null ? Forbid() : await StatusAsync(user.Value.Id, user.Value.Name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the signed-in user a code to link with.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The status, with the code.</returns>
    [HttpPost("Start")]
    [Produces(MediaTypeNames.Application.Json)]
    public async Task<ActionResult<LinkStatus>> Start(CancellationToken cancellationToken)
    {
        var user = await GetUserAsync().ConfigureAwait(false);
        if (user is null)
        {
            return Forbid();
        }

        var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
        if (!state.Users.TryGetValue(user.Value.Id, out var linked) || linked.Broken)
        {
            try
            {
                await _links.StartAsync(user.Value.Id, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidDataException or TaskCanceledException)
            {
                _logger.LogWarning(ex, "Holiday Collections couldn't get a link code from the site");
                return StatusCode(StatusCodes.Status502BadGateway);
            }
        }

        return await StatusAsync(user.Value.Id, user.Value.Name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Unlinks the signed-in user and removes their voting playlists. Their votes stay on the site.
    /// </summary>
    /// <param name="force">Whether to unlink even if votes are still waiting to be sent.</param>
    /// <returns>Nothing, or 409 with how many votes are still waiting.</returns>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> Unlink([FromQuery] bool force = false)
    {
        var user = await GetUserAsync().ConfigureAwait(false);
        if (user is null)
        {
            return Forbid();
        }

        var result = await _links.UnlinkAsync(user.Value.Id, force).ConfigureAwait(false);
        return result.Unsent > 0 ? Conflict(new { unsent = result.Unsent }) : NoContent();
    }

    // An API key belongs to the server rather than a person, so it has nobody to link
    private async Task<(Guid Id, string Name)?> GetUserAsync()
    {
        var info = await _authorization.GetAuthorizationInfo(Request).ConfigureAwait(false);
        return info.User is null || info.IsApiKey ? null : (info.User.Id, info.User.Username);
    }

    private async Task<LinkStatus> StatusAsync(Guid userId, string name, CancellationToken cancellationToken)
    {
        var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
        var linked = state.Users.GetValueOrDefault(userId);
        var pending = _links.GetPending(userId);
        // The key is saved a moment before the playlists are made, and the page shouldn't name them until they're there
        if (linked is { Broken: false } && pending?.State != PendingState.Waiting)
        {
            var config = Plugin.Instance!.Configuration;
            var today = DateOnly.FromDateTime(DateTime.Now);
            var playlists = state.Seasons.Values
                .Where(s => BallotRules.IsVotingSeason(s, today, config.SeasonDays) && Sync.HolidayRules.IsWanted(new HolidayInfo { Value = s.Value }, config))
                .OrderBy(s => s.Date)
                .SelectMany(s => new[] { BallotRules.PlaylistName(s, true), BallotRules.PlaylistName(s, false) })
                .ToList();
            return new LinkStatus { UserName = name, State = "linked", Playlists = playlists };
        }

        return new LinkStatus
        {
            UserName = name,
            State = pending?.State switch
            {
                PendingState.Waiting => "waiting",
                PendingState.Expired => "expired",
                PendingState.TooManyKeys => "full",
                _ => linked is null ? "none" : "broken",
            },
            Relinking = linked is not null,
            Code = pending?.Code,
            VerifyUrl = pending?.VerifyUrl,
        };
    }
}
