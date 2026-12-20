using System;

namespace Jellyfin.Plugin.PauseTimeout.Models;

/// <summary>
/// Tracks pause state and metadata for an active paused session.
/// </summary>
internal sealed class PausedSessionState
{
    public required Guid ItemId { get; init; }

    public required DateTimeOffset PausedSinceUtc { get; set; }

    public bool WarningSent { get; set; }

    public bool DryRunLogged { get; set; }

    public string UserName { get; set; } = "Unknown";

    public string ItemName { get; set; } = "Unknown";

    public string DeviceName { get; set; } = "Unknown";

    public string Client { get; set; } = "Unknown";

    public string MediaType { get; set; } = "Unknown";

    public string PlayMethod { get; set; } = "Unknown";

    public int EffectiveLimitSeconds { get; set; }
}
