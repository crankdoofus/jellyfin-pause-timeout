using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.PauseTimeout.Models;
using Jellyfin.Plugin.PauseTimeout.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.PauseTimeout.Api;

/// <summary>
/// Admin API endpoints for inspecting paused sessions, triggering manual actions,
/// and testing notification channels.
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("PauseTimeout")]
public sealed class PauseTimeoutController : ControllerBase
{
    private readonly PauseTimeoutService _pauseTimeoutService;
    private readonly NotificationService _notificationService;

    /// <summary>
    /// Initializes a new instance of the <see cref="PauseTimeoutController"/> class.
    /// </summary>
    public PauseTimeoutController(
        PauseTimeoutService pauseTimeoutService,
        NotificationService notificationService)
    {
        _pauseTimeoutService = pauseTimeoutService;
        _notificationService = notificationService;
    }

    /// <summary>
    /// Lists all currently tracked paused sessions.
    /// </summary>
    [HttpGet("Sessions")]
    [ProducesResponseType(typeof(List<TrackedSessionDto>), StatusCodes.Status200OK)]
    public ActionResult<List<TrackedSessionDto>> GetSessions()
    {
        return Ok(_pauseTimeoutService.GetTrackedSessions());
    }

    /// <summary>
    /// Resets the pause timer for a tracked session.
    /// </summary>
    [HttpPost("Sessions/{sessionId}/Reset")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult ResetSessionTimer([FromRoute] string sessionId)
    {
        if (!_pauseTimeoutService.ResetSessionTimer(sessionId))
        {
            return NotFound();
        }

        return NoContent();
    }

    /// <summary>
    /// Immediately stops playback for the specified session.
    /// </summary>
    [HttpPost("Sessions/{sessionId}/Stop")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult> StopSessionNow([FromRoute] string sessionId, CancellationToken cancellationToken)
    {
        var stopped = await _pauseTimeoutService.StopSessionManuallyAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (!stopped)
        {
            return StatusCode(StatusCodes.Status502BadGateway);
        }

        return NoContent();
    }

    /// <summary>
    /// Sends a test notification to all enabled channels using the currently saved plugin configuration.
    /// </summary>
    [HttpPost("TestNotification")]
    [ProducesResponseType(typeof(TestNotificationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<TestNotificationResponse>> SendTestNotification(CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var context = new TemplateContext
        {
            Server = Environment.MachineName,
            User = "TestUser",
            Item = "Sample Movie (Test)",
            Device = "Dashboard",
            Client = "Jellyfin Web",
            ElapsedSeconds = Math.Max(0, config.PauseLimitSeconds),
            RemainingSeconds = 0,
            LimitSeconds = Math.Max(0, config.PauseLimitSeconds),
            MediaType = "Movie",
            PlayMethod = "DirectPlay"
        };

        var titleTemplate = string.IsNullOrWhiteSpace(config.NotificationTitleTemplate)
            ? "{server} Jellyfin Stop"
            : config.NotificationTitleTemplate;
        var messageTemplate = string.IsNullOrWhiteSpace(config.NotificationMessageTemplate)
            ? "Stopped '{item}' for {user} on {device} ({client}) after pausing for {elapsed_min}m ({elapsed}s)."
            : config.NotificationMessageTemplate;

        var title = "[TEST] " + TemplateFormatter.Format(titleTemplate, context);
        var message = TemplateFormatter.Format(messageTemplate, context);

        var results = await _notificationService.NotifyAllAsync(config, title, message, context, cancellationToken).ConfigureAwait(false);

        return Ok(new TestNotificationResponse
        {
            AnyAttempted = results.Count > 0,
            Results = results
        });
    }
}
