using System.Collections.Generic;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.PauseTimeout.Configuration;

/// <summary>
/// Controls how a filter list (users, clients, or devices) is applied.
/// </summary>
public enum FilterMode
{
    /// <summary>Filter is disabled.</summary>
    Disabled = 0,

    /// <summary>Skip sessions matching any entry in the list.</summary>
    Exclude = 1,

    /// <summary>Only monitor sessions matching an entry in the list.</summary>
    Include = 2
}

/// <summary>
/// Target dimension for a timeout override rule.
/// </summary>
public enum TimeoutOverrideMatchType
{
    /// <summary>Match by Jellyfin username.</summary>
    User = 0,

    /// <summary>Match by client application name.</summary>
    Client = 1,

    /// <summary>Match by device name.</summary>
    Device = 2
}

/// <summary>
/// Controls how the enforcement schedule window behaves.
/// </summary>
public enum ScheduleMode
{
    /// <summary>Only enforce pause timeouts during the configured window.</summary>
    EnforceOnlyDuringWindow = 0,

    /// <summary>Pause enforcement during the configured window (quiet hours).</summary>
    PauseEnforcementDuringWindow = 1
}

/// <summary>
/// Authentication mode for ntfy requests.
/// </summary>
public enum NtfyAuthMode
{
    /// <summary>No authentication header.</summary>
    None = 0,

    /// <summary>Bearer token authentication.</summary>
    Bearer = 1,

    /// <summary>HTTP Basic authentication.</summary>
    Basic = 2
}

/// <summary>
/// Represents a per-user, per-client, or per-device pause timeout override.
/// </summary>
public class TimeoutOverride
{
    /// <summary>
    /// Gets or sets the field to match against.
    /// </summary>
    public TimeoutOverrideMatchType MatchType { get; set; } = TimeoutOverrideMatchType.User;

    /// <summary>
    /// Gets or sets the case-insensitive value to match.
    /// </summary>
    public string MatchValue { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the pause timeout in seconds for matching sessions.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 300;
}

/// <summary>
/// Plugin configuration stored by Jellyfin.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfiguration"/> class.
    /// </summary>
    public PluginConfiguration()
    {
        // Core
        PauseLimitSeconds = 180;
        PollIntervalSeconds = 15;
        OnlyTranscoding = false;
        DryRun = false;
        DryRunLogOncePerPause = true;
        DryRunSendNotifications = false;
        VerboseLogging = false;
        HttpTimeoutSeconds = 15;

        // Media type filters
        MonitorMovies = true;
        MonitorEpisodes = true;
        MonitorOtherVideos = true;
        MonitorLiveTv = true;
        MonitorAudio = false;
        MonitorOtherMedia = false;
        LiveTvPauseLimitSeconds = 0;

        // On-screen client messages
        EnableWarningMessage = false;
        WarningLeadSeconds = 60;
        WarningMessageHeader = "Pause Timeout";
        WarningMessageText = "Playback will stop in {remaining}s due to inactivity.";
        WarningMessageTimeoutMs = 10000;

        EnableStopMessage = false;
        StopMessageHeader = "Playback Stopped";
        StopMessageText = "Playback was stopped after being paused for {elapsed_min}m.";
        StopMessageTimeoutMs = 10000;

        // User / client / device filters
        UserFilterMode = FilterMode.Disabled;
        UserFilterList = string.Empty;
        ClientFilterMode = FilterMode.Disabled;
        ClientFilterList = string.Empty;
        DeviceFilterMode = FilterMode.Disabled;
        DeviceFilterList = string.Empty;

        // Per-user / client / device timeout overrides
        TimeoutOverrides = new List<TimeoutOverride>();

        // Enforcement schedule & notification quiet hours
        EnableSchedule = false;
        ScheduleMode = ScheduleMode.EnforceOnlyDuringWindow;
        ScheduleStartTime = "23:00";
        ScheduleEndTime = "07:00";

        EnableNotificationQuietHours = false;
        NotificationQuietStart = "23:00";
        NotificationQuietEnd = "07:00";

        // Notification templates
        NotificationTitleTemplate = "{server} Jellyfin Stop";
        NotificationMessageTemplate = "Stopped '{item}' for {user} on {device} ({client}) after pausing for {elapsed_min}m ({elapsed}s).";

        // ntfy
        NtfyUrl = string.Empty;
        NtfyPriority = "default";
        NtfyTags = string.Empty;
        NtfyAuthMode = NtfyAuthMode.None;
        NtfyToken = string.Empty;
        NtfyUsername = string.Empty;
        NtfyPassword = string.Empty;
        NtfyCustomHeaders = string.Empty;

        // Telegram
        TelegramBotToken = string.Empty;
        TelegramChatId = string.Empty;
        TelegramTopicId = string.Empty;

        // Generic Webhook
        WebhookUrl = string.Empty;
        WebhookMethod = "POST";
        WebhookContentType = "application/json";
        WebhookBodyTemplate = string.Empty;
        WebhookHeaders = string.Empty;

        // Discord
        DiscordWebhookUrl = string.Empty;

        // Gotify
        GotifyUrl = string.Empty;
        GotifyToken = string.Empty;
        GotifyPriority = 5;

        // Pushover
        PushoverAppToken = string.Empty;
        PushoverUserKey = string.Empty;
        PushoverPriority = 0;
        PushoverDevice = string.Empty;
    }

    // --- Core ---

    public int PauseLimitSeconds { get; set; }

    public int PollIntervalSeconds { get; set; }

    public bool OnlyTranscoding { get; set; }

    public bool DryRun { get; set; }

    public bool DryRunLogOncePerPause { get; set; }

    public bool DryRunSendNotifications { get; set; }

    public bool VerboseLogging { get; set; }

    public int HttpTimeoutSeconds { get; set; }

    // --- Media type filters ---

    public bool MonitorMovies { get; set; }

    public bool MonitorEpisodes { get; set; }

    public bool MonitorOtherVideos { get; set; }

    public bool MonitorLiveTv { get; set; }

    public bool MonitorAudio { get; set; }

    public bool MonitorOtherMedia { get; set; }

    /// <summary>
    /// Gets or sets a dedicated pause limit in seconds for Live TV (0 = use standard limit).
    /// </summary>
    public int LiveTvPauseLimitSeconds { get; set; }

    // --- On-screen client messages ---

    public bool EnableWarningMessage { get; set; }

    public int WarningLeadSeconds { get; set; }

    public string WarningMessageHeader { get; set; }

    public string WarningMessageText { get; set; }

    public int WarningMessageTimeoutMs { get; set; }

    public bool EnableStopMessage { get; set; }

    public string StopMessageHeader { get; set; }

    public string StopMessageText { get; set; }

    public int StopMessageTimeoutMs { get; set; }

    // --- User / client / device filters ---

    public FilterMode UserFilterMode { get; set; }

    public string UserFilterList { get; set; }

    public FilterMode ClientFilterMode { get; set; }

    public string ClientFilterList { get; set; }

    public FilterMode DeviceFilterMode { get; set; }

    public string DeviceFilterList { get; set; }

    // --- Per-user / client / device timeout overrides ---

    public List<TimeoutOverride> TimeoutOverrides { get; set; }

    // --- Schedule & quiet hours ---

    public bool EnableSchedule { get; set; }

    public ScheduleMode ScheduleMode { get; set; }

    public string ScheduleStartTime { get; set; }

    public string ScheduleEndTime { get; set; }

    public bool EnableNotificationQuietHours { get; set; }

    public string NotificationQuietStart { get; set; }

    public string NotificationQuietEnd { get; set; }

    // --- Notification templates ---

    public string NotificationTitleTemplate { get; set; }

    public string NotificationMessageTemplate { get; set; }

    // --- ntfy ---

    public string NtfyUrl { get; set; }

    public string NtfyPriority { get; set; }

    public string NtfyTags { get; set; }

    public NtfyAuthMode NtfyAuthMode { get; set; }

    public string NtfyToken { get; set; }

    public string NtfyUsername { get; set; }

    public string NtfyPassword { get; set; }

    public string NtfyCustomHeaders { get; set; }

    // --- Telegram ---

    public string TelegramBotToken { get; set; }

    public string TelegramChatId { get; set; }

    public string TelegramTopicId { get; set; }

    // --- Generic Webhook ---

    public string WebhookUrl { get; set; }

    public string WebhookMethod { get; set; }

    public string WebhookContentType { get; set; }

    public string WebhookBodyTemplate { get; set; }

    public string WebhookHeaders { get; set; }

    // --- Discord ---

    public string DiscordWebhookUrl { get; set; }

    // --- Gotify ---

    public string GotifyUrl { get; set; }

    public string GotifyToken { get; set; }

    public int GotifyPriority { get; set; }

    // --- Pushover ---

    public string PushoverAppToken { get; set; }

    public string PushoverUserKey { get; set; }

    public int PushoverPriority { get; set; }

    public string PushoverDevice { get; set; }
}
