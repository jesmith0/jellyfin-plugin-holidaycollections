using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Mime;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.HolidayMeter.Configuration;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HolidayMeter.Api;

/// <summary>
/// Serves the settings page. Browsers won't let the page read the site's API directly, so the server fetches it.
/// </summary>
[ApiController]
[Route("HolidayMeter")]
[Authorize(Policy = Policies.RequiresElevation)]
public class HolidayMeterController : ControllerBase
{
    private readonly HolidayApiClient _api;
    private readonly ILogger<HolidayMeterController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HolidayMeterController"/> class.
    /// </summary>
    /// <param name="api">The holiday list client.</param>
    /// <param name="logger">The logger.</param>
    public HolidayMeterController(HolidayApiClient api, ILogger<HolidayMeterController> logger)
    {
        _api = api;
        _logger = logger;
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
            _logger.LogWarning(ex, "Holiday Meter couldn't load the holiday list from {Site}", siteUrl);
            return StatusCode(StatusCodes.Status502BadGateway, "Couldn't reach " + siteUrl);
        }
    }
}
