using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.PauseTimeout.Models;

/// <summary>
/// API representation of a currently tracked paused session.
/// </summary>
public sealed class TrackedSessionDto
{
    public string SessionId { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string ItemName { get; set; } = string.Empty;

    public string DeviceName { get; set; } = string.Empty;

    public string Client { get; set; } = string.Empty;

    public string MediaType { get; set; } = string.Empty;

    public string PlayMethod { get; set; } = string.Empty;

    public DateTimeOffset PausedSinceUtc { get; set; }

    public int ElapsedSeconds { get; set; }

    public int EffectiveLimitSeconds { get; set; }

    public int RemainingSeconds { get; set; }

    public bool WarningSent { get; set; }

    public bool DryRunLogged { get; set; }
}

/// <summary>
/// Result of sending a notification to an individual channel.
/// </summary>
public sealed class NotificationChannelResult
{
    public string Channel { get; set; } = string.Empty;

    public bool Success { get; set; }

    public string? Error { get; set; }
}

/// <summary>
/// Response returned by the test notification endpoint.
/// </summary>
public sealed class TestNotificationResponse
{
    public bool AnyAttempted { get; set; }

    public List<NotificationChannelResult> Results { get; set; } = new();
}
