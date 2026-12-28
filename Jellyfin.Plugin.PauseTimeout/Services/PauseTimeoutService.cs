using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.PauseTimeout.Configuration;
using Jellyfin.Plugin.PauseTimeout.Models;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PauseTimeout.Services;

/// <summary>
/// Background service that monitors active Jellyfin sessions and stops playback
/// when a session remains paused beyond the configured timeout.
/// </summary>
public sealed partial class PauseTimeoutService : BackgroundService
{
    private readonly ISessionManager _sessionManager;
    private readonly NotificationService _notificationService;
    private readonly ILogger<PauseTimeoutService> _logger;
    private readonly ConcurrentDictionary<string, PausedSessionState> _trackedSessions = new(StringComparer.Ordinal);
    private readonly string _hostName = Environment.MachineName;

    /// <summary>
    /// Initializes a new instance of the <see cref="PauseTimeoutService"/> class.
    /// </summary>
    public PauseTimeoutService(
        ISessionManager sessionManager,
        NotificationService notificationService,
        ILogger<PauseTimeoutService> logger)
    {
        _sessionManager = sessionManager;
        _notificationService = notificationService;
        _logger = logger;
    }

    /// <inheritdoc />
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _sessionManager.PlaybackStopped += OnPlaybackStopped;
        _sessionManager.SessionEnded += OnSessionEnded;
        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _sessionManager.PlaybackStopped -= OnPlaybackStopped;
        _sessionManager.SessionEnded -= OnSessionEnded;
        return base.StopAsync(cancellationToken);
    }

    /// <summary>
    /// Returns a snapshot of all currently tracked paused sessions.
    /// </summary>
    public List<TrackedSessionDto> GetTrackedSessions()
    {
        var now = DateTimeOffset.UtcNow;
        var list = new List<TrackedSessionDto>();

        foreach (var pair in _trackedSessions)
        {
            var state = pair.Value;
            lock (state)
            {
                var elapsed = Math.Max(0, (int)(now - state.PausedSinceUtc).TotalSeconds);
                var remaining = Math.Max(0, state.EffectiveLimitSeconds - elapsed);

                list.Add(new TrackedSessionDto
                {
                    SessionId = pair.Key,
                    UserName = state.UserName,
                    ItemName = state.ItemName,
                    DeviceName = state.DeviceName,
                    Client = state.Client,
                    MediaType = state.MediaType,
                    PlayMethod = state.PlayMethod,
                    PausedSinceUtc = state.PausedSinceUtc,
                    ElapsedSeconds = elapsed,
                    EffectiveLimitSeconds = state.EffectiveLimitSeconds,
                    RemainingSeconds = remaining,
                    WarningSent = state.WarningSent,
                    DryRunLogged = state.DryRunLogged
                });
            }
        }

        return list.OrderBy(s => s.RemainingSeconds).ThenBy(s => s.UserName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Resets the pause timer for a currently tracked session.
    /// </summary>
    public bool ResetSessionTimer(string sessionId)
    {
        if (string.IsNullOrEmpty(sessionId) || !_trackedSessions.TryGetValue(sessionId, out var state))
        {
            return false;
        }

        lock (state)
        {
            state.PausedSinceUtc = DateTimeOffset.UtcNow;
            state.WarningSent = false;
            state.DryRunLogged = false;
        }

        _logger.LogInformation("Manually reset pause timer for session '{SessionId}'.", sessionId);
        return true;
    }

    /// <summary>
    /// Manually stops a session immediately from the dashboard UI.
    /// </summary>
    public async Task<bool> StopSessionManuallyAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(sessionId))
        {
            return false;
        }

        var stopped = await TryStopSessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (!stopped)
        {
            return false;
        }

        if (_trackedSessions.TryRemove(sessionId, out var state))
        {
            _logger.LogInformation("Manually stopped session '{SessionId}' ({ItemName}). Tracker cleared.", sessionId, state.ItemName);
        }
        else
        {
            _logger.LogInformation("Manually stopped session '{SessionId}'.", sessionId);
        }

        return true;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Pause Timeout background service started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            var pollIntervalSeconds = 15;

            try
            {
                var config = Plugin.Instance?.Configuration;
                if (config is not null)
                {
                    pollIntervalSeconds = Math.Max(5, config.PollIntervalSeconds);
                    await EvaluateSessionsAsync(config, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error while evaluating paused sessions.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(pollIntervalSeconds), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _trackedSessions.Clear();
        _logger.LogInformation("Pause Timeout background service stopped.");
    }

    private async Task EvaluateSessionsAsync(PluginConfiguration config, CancellationToken cancellationToken)
    {
        var localNow = DateTimeOffset.Now;
        if (!IsEnforcementActive(config, localNow.TimeOfDay))
        {
            if (!_trackedSessions.IsEmpty)
            {
                _trackedSessions.Clear();
                _logger.LogInformation("Outside active enforcement schedule window. Cleared pause trackers.");
            }

            return;
        }

        var now = DateTimeOffset.UtcNow;
        var dryRun = config.DryRun;
        var verbose = config.VerboseLogging;
        var isQuietHours = IsNotificationQuietHours(config, localNow.TimeOfDay);

        var seenSessions = new HashSet<string>(StringComparer.Ordinal);
        var stoppedSessions = new HashSet<string>(StringComparer.Ordinal);

        foreach (var session in _sessionManager.Sessions)
        {
            if (string.IsNullOrEmpty(session.Id))
            {
                continue;
            }

            var item = session.NowPlayingItem;
            if (item is null || session.PlayState?.IsPaused != true)
            {
                continue;
            }

            var isLiveTv = IsLiveTvItem(item);
            if (!ShouldMonitorMediaItem(config, item, isLiveTv))
            {
                continue;
            }

            if (config.OnlyTranscoding && session.PlayState.PlayMethod != PlayMethod.Transcode)
            {
                continue;
            }

            var rawUserName = session.UserName ?? string.Empty;
            var rawClient = session.Client ?? string.Empty;
            var rawDeviceName = session.DeviceName ?? string.Empty;

            if (!MatchesFilter(config.UserFilterMode, config.UserFilterList, rawUserName)
                || !MatchesFilter(config.ClientFilterMode, config.ClientFilterList, rawClient)
                || !MatchesFilter(config.DeviceFilterMode, config.DeviceFilterList, rawDeviceName))
            {
                continue;
            }

            seenSessions.Add(session.Id);

            var itemId = item.Id;
            var itemName = SanitizeLogValue(item.Name);
            var userName = SanitizeLogValue(rawUserName);
            var client = SanitizeLogValue(rawClient);
            var deviceName = SanitizeLogValue(rawDeviceName);
            var mediaTypeLabel = isLiveTv ? "LiveTv" : item.Type.ToString();
            var playMethodLabel = session.PlayState.PlayMethod?.ToString() ?? "Unknown";
            var effectiveLimit = ResolveTimeoutSeconds(config, rawUserName, rawClient, rawDeviceName, isLiveTv);

            if (_trackedSessions.TryGetValue(session.Id, out var existing) && existing.ItemId == itemId)
            {
                int elapsedSeconds;
                bool warningSent;
                bool dryRunLogged;

                lock (existing)
                {
                    existing.UserName = userName;
                    existing.ItemName = itemName;
                    existing.DeviceName = deviceName;
                    existing.Client = client;
                    existing.MediaType = mediaTypeLabel;
                    existing.PlayMethod = playMethodLabel;
                    existing.EffectiveLimitSeconds = effectiveLimit;

                    elapsedSeconds = Math.Max(0, (int)(now - existing.PausedSinceUtc).TotalSeconds);
                    warningSent = existing.WarningSent;
                    dryRunLogged = existing.DryRunLogged;
                }

                var remainingSeconds = Math.Max(0, effectiveLimit - elapsedSeconds);
                var context = new TemplateContext
                {
                    Server = _hostName,
                    User = userName,
                    Item = itemName,
                    Device = deviceName,
                    Client = client,
                    ElapsedSeconds = elapsedSeconds,
                    RemainingSeconds = remainingSeconds,
                    LimitSeconds = effectiveLimit,
                    MediaType = mediaTypeLabel,
                    PlayMethod = playMethodLabel
                };

                if (elapsedSeconds >= effectiveLimit)
                {
                    if (dryRun)
                    {
                        if (!config.DryRunLogOncePerPause || !dryRunLogged)
                        {
                            _logger.LogInformation(
                                "[DRY RUN] Would stop session '{SessionId}' (user='{UserName}', item='{ItemName}', device='{DeviceName}', client='{Client}', media='{MediaType}', method='{PlayMethod}') paused for {ElapsedSeconds}s (limit {LimitSeconds}s).",
                                session.Id,
                                userName,
                                itemName,
                                deviceName,
                                client,
                                mediaTypeLabel,
                                playMethodLabel,
                                elapsedSeconds,
                                effectiveLimit);

                            if (config.DryRunSendNotifications && !isQuietHours)
                            {
                                var dryTitle = "[DRY RUN] " + BuildNotificationTitle(config, context);
                                var dryMessage = BuildNotificationMessage(config, context);
                                await _notificationService.NotifyAllAsync(config, dryTitle, dryMessage, context, cancellationToken).ConfigureAwait(false);
                            }

                            lock (existing)
                            {
                                existing.DryRunLogged = true;
                            }
                        }
                    }
                    else
                    {
                        _logger.LogInformation(
                            "Stopping session '{SessionId}' (user='{UserName}', item='{ItemName}', device='{DeviceName}', client='{Client}', media='{MediaType}', method='{PlayMethod}') paused for {ElapsedSeconds}s (limit {LimitSeconds}s).",
                            session.Id,
                            userName,
                            itemName,
                            deviceName,
                            client,
                            mediaTypeLabel,
                            playMethodLabel,
                            elapsedSeconds,
                            effectiveLimit);

                        var stopped = await TryStopSessionAsync(session.Id, cancellationToken).ConfigureAwait(false);
                        if (stopped)
                        {
                            stoppedSessions.Add(session.Id);
                            _trackedSessions.TryRemove(session.Id, out _);

                            _logger.LogInformation(
                                "Stopped session '{SessionId}' cleanly. Tracker cleared.",
                                session.Id);

                            if (config.EnableStopMessage)
                            {
                                var header = TemplateFormatter.Format(config.StopMessageHeader, context);
                                var text = TemplateFormatter.Format(config.StopMessageText, context);
                                await TrySendMessageCommandAsync(session.Id, header, text, config.StopMessageTimeoutMs, cancellationToken).ConfigureAwait(false);
                            }

                            if (!isQuietHours)
                            {
                                var title = BuildNotificationTitle(config, context);
                                var message = BuildNotificationMessage(config, context);
                                await _notificationService.NotifyAllAsync(config, title, message, context, cancellationToken).ConfigureAwait(false);
                            }
                            else if (verbose)
                            {
                                _logger.LogInformation("Notification quiet hours active. Suppressed admin notification for session '{SessionId}'.", session.Id);
                            }
                        }
                        // On failure, retain the tracker so the next poll retries.
                    }
                }
                else
                {
                    if (config.EnableWarningMessage
                        && !warningSent
                        && config.WarningLeadSeconds > 0
                        && remainingSeconds > 0
                        && remainingSeconds <= config.WarningLeadSeconds)
                    {
                        if (dryRun)
                        {
                            _logger.LogInformation(
                                "[DRY RUN] Would send warning message to session '{SessionId}' ({RemainingSeconds}s remaining).",
                                session.Id,
                                remainingSeconds);
                        }
                        else
                        {
                            var header = TemplateFormatter.Format(config.WarningMessageHeader, context);
                            var text = TemplateFormatter.Format(config.WarningMessageText, context);
                            _logger.LogInformation(
                                "Sending pre-stop warning message to session '{SessionId}' ({RemainingSeconds}s remaining).",
                                session.Id,
                                remainingSeconds);
                            await TrySendMessageCommandAsync(session.Id, header, text, config.WarningMessageTimeoutMs, cancellationToken).ConfigureAwait(false);
                        }

                        lock (existing)
                        {
                            existing.WarningSent = true;
                        }
                    }

                    if (verbose)
                    {
                        _logger.LogInformation(
                            "Session '{SessionId}' (user='{UserName}', item='{ItemName}', device='{DeviceName}', media='{MediaType}') still paused: {ElapsedSeconds}s / {LimitSeconds}s.",
                            session.Id,
                            userName,
                            itemName,
                            deviceName,
                            mediaTypeLabel,
                            elapsedSeconds,
                            effectiveLimit);
                    }
                }
            }
            else
            {
                if (existing is not null && existing.ItemId != itemId)
                {
                    _logger.LogInformation(
                        "Paused session '{SessionId}' switched item (user='{UserName}', item='{ItemName}', device='{DeviceName}', client='{Client}'). Resetting pause timer ({LimitSeconds}s).",
                        session.Id,
                        userName,
                        itemName,
                        deviceName,
                        client,
                        effectiveLimit);
                }
                else
                {
                    _logger.LogInformation(
                        "Detected paused session '{SessionId}' (user='{UserName}', item='{ItemName}', device='{DeviceName}', client='{Client}', media='{MediaType}', method='{PlayMethod}'). Tracking pause timeout ({LimitSeconds}s).",
                        session.Id,
                        userName,
                        itemName,
                        deviceName,
                        client,
                        mediaTypeLabel,
                        playMethodLabel,
                        effectiveLimit);
                }

                _trackedSessions[session.Id] = new PausedSessionState
                {
                    ItemId = itemId,
                    PausedSinceUtc = now,
                    UserName = userName,
                    ItemName = itemName,
                    DeviceName = deviceName,
                    Client = client,
                    MediaType = mediaTypeLabel,
                    PlayMethod = playMethodLabel,
                    EffectiveLimitSeconds = effectiveLimit
                };
            }
        }

        // Clean up any tracked sessions that resumed, ended, disappeared, or no longer match filters.
        foreach (var trackedSessionId in _trackedSessions.Keys)
        {
            if (!seenSessions.Contains(trackedSessionId) && !stoppedSessions.Contains(trackedSessionId))
            {
                if (_trackedSessions.TryRemove(trackedSessionId, out _))
                {
                    _logger.LogInformation(
                        "Session '{SessionId}' is no longer paused or eligible. Clearing tracker.",
                        trackedSessionId);
                }
            }
        }
    }

    private string BuildNotificationTitle(PluginConfiguration config, TemplateContext context)
    {
        var template = string.IsNullOrWhiteSpace(config.NotificationTitleTemplate)
            ? "{server} Jellyfin Stop"
            : config.NotificationTitleTemplate;
        return TemplateFormatter.Format(template, context);
    }

    private static string BuildNotificationMessage(PluginConfiguration config, TemplateContext context)
    {
        var template = string.IsNullOrWhiteSpace(config.NotificationMessageTemplate)
            ? "Stopped '{item}' for {user} on {device} ({client}) after pausing for {elapsed_min}m ({elapsed}s)."
            : config.NotificationMessageTemplate;
        return TemplateFormatter.Format(template, context);
    }

    private static bool IsEnforcementActive(PluginConfiguration config, TimeSpan localTimeOfDay)
    {
        if (!config.EnableSchedule)
        {
            return true;
        }

        var inWindow = TemplateFormatter.IsWithinTimeWindow(localTimeOfDay, config.ScheduleStartTime, config.ScheduleEndTime);
        return config.ScheduleMode == ScheduleMode.EnforceOnlyDuringWindow ? inWindow : !inWindow;
    }

    private static bool IsNotificationQuietHours(PluginConfiguration config, TimeSpan localTimeOfDay)
    {
        if (!config.EnableNotificationQuietHours)
        {
            return false;
        }

        return TemplateFormatter.IsWithinTimeWindow(localTimeOfDay, config.NotificationQuietStart, config.NotificationQuietEnd);
    }

    private static bool IsLiveTvItem(BaseItemDto item)
    {
        return item.Type == BaseItemKind.LiveTvChannel || item.Type == BaseItemKind.LiveTvProgram;
    }

    private static bool ShouldMonitorMediaItem(PluginConfiguration config, BaseItemDto item, bool isLiveTv)
    {
        if (isLiveTv)
        {
            return config.MonitorLiveTv;
        }

        if (item.Type == BaseItemKind.Movie)
        {
            return config.MonitorMovies;
        }

        if (item.Type == BaseItemKind.Episode)
        {
            return config.MonitorEpisodes;
        }

        if (item.MediaType == MediaType.Video)
        {
            return config.MonitorOtherVideos;
        }

        if (item.MediaType == MediaType.Audio)
        {
            return config.MonitorAudio;
        }

        return config.MonitorOtherMedia;
    }

    private static bool MatchesFilter(FilterMode mode, string? rawList, string candidate)
    {
        if (mode == FilterMode.Disabled)
        {
            return true;
        }

        var entries = (rawList ?? string.Empty)
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim())
            .Where(e => e.Length > 0);

        var matched = entries.Any(e => string.Equals(e, candidate.Trim(), StringComparison.OrdinalIgnoreCase));

        return mode == FilterMode.Exclude ? !matched : matched;
    }

    private static int ResolveTimeoutSeconds(
        PluginConfiguration config,
        string userName,
        string client,
        string deviceName,
        bool isLiveTv)
    {
        var overrides = config.TimeoutOverrides;
        if (overrides is not null && overrides.Count > 0)
        {
            // Precedence: Device (most specific) -> Client -> User
            var deviceMatch = FindOverride(overrides, TimeoutOverrideMatchType.Device, deviceName);
            if (deviceMatch is not null)
            {
                return Math.Max(0, deviceMatch.TimeoutSeconds);
            }

            var clientMatch = FindOverride(overrides, TimeoutOverrideMatchType.Client, client);
            if (clientMatch is not null)
            {
                return Math.Max(0, clientMatch.TimeoutSeconds);
            }

            var userMatch = FindOverride(overrides, TimeoutOverrideMatchType.User, userName);
            if (userMatch is not null)
            {
                return Math.Max(0, userMatch.TimeoutSeconds);
            }
        }

        if (isLiveTv && config.LiveTvPauseLimitSeconds > 0)
        {
            return config.LiveTvPauseLimitSeconds;
        }

        return Math.Max(0, config.PauseLimitSeconds);
    }

    private static TimeoutOverride? FindOverride(
        List<TimeoutOverride> overrides,
        TimeoutOverrideMatchType matchType,
        string candidate)
    {
        var trimmed = candidate.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        return overrides.FirstOrDefault(o =>
            o.MatchType == matchType
            && !string.IsNullOrWhiteSpace(o.MatchValue)
            && string.Equals(o.MatchValue.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<bool> TryStopSessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        try
        {
            await _sessionManager.SendPlaystateCommand(
                null,
                sessionId,
                new PlaystateRequest
                {
                    Command = PlaystateCommand.Stop
                },
                cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to stop session '{SessionId}'.", sessionId);
            return false;
        }
    }

    private async Task TrySendMessageCommandAsync(
        string sessionId,
        string header,
        string text,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            await _sessionManager.SendMessageCommand(
                null,
                sessionId,
                new MessageCommand
                {
                    Header = string.IsNullOrWhiteSpace(header) ? "Pause Timeout" : header,
                    Text = text,
                    TimeoutMs = Math.Max(1000, timeoutMs)
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send on-screen message to session '{SessionId}'.", sessionId);
        }
    }

    private void OnPlaybackStopped(object? sender, PlaybackStopEventArgs e)
    {
        var sessionId = e.Session?.Id;
        if (!string.IsNullOrEmpty(sessionId) && _trackedSessions.TryRemove(sessionId, out _))
        {
            _logger.LogInformation(
                "Session '{SessionId}' playback stopped. Clearing tracker.",
                sessionId);
        }
    }

    private void OnSessionEnded(object? sender, SessionEventArgs e)
    {
        var sessionId = e.SessionInfo?.Id;
        if (!string.IsNullOrEmpty(sessionId) && _trackedSessions.TryRemove(sessionId, out _))
        {
            _logger.LogInformation(
                "Session '{SessionId}' ended. Clearing tracker.",
                sessionId);
        }
    }

    private static string SanitizeLogValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Unknown";
        }

        return WhitespaceRegex().Replace(value, " ").Trim();
    }

    [GeneratedRegex(@"[\r\n\t]+")]
    private static partial Regex WhitespaceRegex();
}
