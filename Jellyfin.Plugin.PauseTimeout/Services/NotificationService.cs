using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.PauseTimeout.Configuration;
using Jellyfin.Plugin.PauseTimeout.Models;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PauseTimeout.Services;

/// <summary>
/// Sends pause-timeout notifications through all configured channels.
/// </summary>
public sealed class NotificationService
{
    private static readonly HashSet<string> ValidNtfyPriorities = new(StringComparer.OrdinalIgnoreCase)
    {
        "min",
        "low",// ... existing code ...
public async Task<IActionResult> PauseMedia(int itemId, CancellationToken cancellationToken = default)
{
    // Your implementation here
}
// ... rest of the file ...
        "default",
        "high",
        "max"
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<NotificationService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationService"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="logger">The logger instance.</param>
    public NotificationService(IHttpClientFactory httpClientFactory, ILogger<NotificationService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>
    /// Sends a notification to all enabled channels and returns per-channel results.
    /// </summary>
    public async Task<List<NotificationChannelResult>> NotifyAllAsync(
        PluginConfiguration config,
        string title,
        string message,
        TemplateContext context,
        CancellationToken cancellationToken)
    {
        var timeout = TimeSpan.FromSeconds(Math.Max(1, config.HttpTimeoutSeconds));
        var results = new List<NotificationChannelResult>();

        await TryRunChannelAsync(results, () => SendNtfyAsync(config, title, message, timeout, cancellationToken)).ConfigureAwait(false);
        await TryRunChannelAsync(results, () => SendTelegramAsync(config, title, message, timeout, cancellationToken)).ConfigureAwait(false);
        await TryRunChannelAsync(results, () => SendWebhookAsync(config, title, message, context, timeout, cancellationToken)).ConfigureAwait(false);
        await TryRunChannelAsync(results, () => SendDiscordAsync(config, title, message, context, timeout, cancellationToken)).ConfigureAwait(false);
        await TryRunChannelAsync(results, () => SendGotifyAsync(config, title, message, timeout, cancellationToken)).ConfigureAwait(false);
        await TryRunChannelAsync(results, () => SendPushoverAsync(config, title, message, timeout, cancellationToken)).ConfigureAwait(false);

        return results;
    }

    private static async Task TryRunChannelAsync(
        List<NotificationChannelResult> results,
        Func<Task<NotificationChannelResult?>> action)
    {
        var result = await action().ConfigureAwait(false);
        if (result is not null)
        {
            results.Add(result);
        }
    }

    private async Task<NotificationChannelResult?> SendNtfyAsync(
        PluginConfiguration config,
        string title,
        string message,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var url = config.NtfyUrl?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            return null;
        }

        if (!IsValidHttpUrl(url, out var ntfyUri))
        {
            _logger.LogWarning("Invalid ntfy URL configured. Skipping ntfy notification.");
            return Fail("ntfy", "Invalid HTTP/HTTPS URL.");
        }

        var priority = config.NtfyPriority?.Trim();
        if (string.IsNullOrEmpty(priority) || !ValidNtfyPriorities.Contains(priority))
        {
            priority = "default";
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            using var request = new HttpRequestMessage(HttpMethod.Post, ntfyUri)
            {
                Content = new StringContent(message, Encoding.UTF8, "text/plain")
            };
            request.Headers.TryAddWithoutValidation("Title", SanitizeHeaderValue(title));
            request.Headers.TryAddWithoutValidation("Priority", priority.ToLowerInvariant());

            var tags = config.NtfyTags?.Trim();
            if (!string.IsNullOrEmpty(tags))
            {
                request.Headers.TryAddWithoutValidation("Tags", SanitizeHeaderValue(tags));
            }

            switch (config.NtfyAuthMode)
            {
                case NtfyAuthMode.Bearer when !string.IsNullOrWhiteSpace(config.NtfyToken):
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.NtfyToken.Trim());
                    break;
                case NtfyAuthMode.Basic when !string.IsNullOrEmpty(config.NtfyUsername):
                    var credentials = Convert.ToBase64String(
                        Encoding.UTF8.GetBytes($"{config.NtfyUsername}:{config.NtfyPassword ?? string.Empty}"));
                    request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
                    break;
            }

            ApplyCustomHeaders(request, config.NtfyCustomHeaders);

            var client = _httpClientFactory.CreateClient(NamedClient.Default);
            using var response = await client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                _logger.LogWarning("Failed to send ntfy notification (HTTP {StatusCode}).", status);
                return Fail("ntfy", $"HTTP {status}");
            }

            return Ok("ntfy");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send ntfy notification.");
            return Fail("ntfy", "Request failed (see Jellyfin logs).");
        }
    }

    private async Task<NotificationChannelResult?> SendTelegramAsync(
        PluginConfiguration config,
        string title,
        string message,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var botToken = config.TelegramBotToken?.Trim();
        var chatId = config.TelegramChatId?.Trim();
        if (string.IsNullOrEmpty(botToken) || string.IsNullOrEmpty(chatId))
        {
            return null;
        }

        if (botToken.AsSpan().IndexOfAny('/', '?', '#', ' ', '\t', '\r', '\n') >= 0)
        {
            _logger.LogWarning("Invalid Telegram bot token format. Skipping Telegram notification.");
            return Fail("Telegram", "Invalid bot token format.");
        }

        var safeTitle = WebUtility.HtmlEncode(title);
        var safeMessage = WebUtility.HtmlEncode(message);
        var formattedMessage = $"<b>{safeTitle}</b>\n{safeMessage}";

        var formData = new List<KeyValuePair<string, string>>
        {
            new("chat_id", chatId),
            new("text", formattedMessage),
            new("parse_mode", "HTML")
        };

        var topicId = config.TelegramTopicId?.Trim();
        if (!string.IsNullOrEmpty(topicId))
        {
            formData.Add(new("message_thread_id", topicId));
        }

        var endpoint = $"https://api.telegram.org/bot{botToken}/sendMessage";

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new FormUrlEncodedContent(formData)
            };

            var client = _httpClientFactory.CreateClient(NamedClient.Default);
            using var response = await client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                // Avoid logging the endpoint URL because it contains the bot token.
                _logger.LogWarning("Failed to send Telegram notification (HTTP {StatusCode}).", status);
                return Fail("Telegram", $"HTTP {status}");
            }

            return Ok("Telegram");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Avoid logging exception details that might include the request URI containing the bot token.
            _logger.LogWarning("Failed to send Telegram notification.");
            return Fail("Telegram", "Request failed.");
        }
    }

    private async Task<NotificationChannelResult?> SendWebhookAsync(
        PluginConfiguration config,
        string title,
        string message,
        TemplateContext context,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var url = config.WebhookUrl?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            return null;
        }

        if (!IsValidHttpUrl(url, out var webhookUri))
        {
            _logger.LogWarning("Invalid webhook URL configured. Skipping webhook notification.");
            return Fail("Webhook", "Invalid HTTP/HTTPS URL.");
        }

        var method = string.Equals(config.WebhookMethod?.Trim(), "PUT", StringComparison.OrdinalIgnoreCase)
            ? HttpMethod.Put
            : HttpMethod.Post;

        var contentType = string.IsNullOrWhiteSpace(config.WebhookContentType)
            ? "application/json"
            : config.WebhookContentType.Trim();

        var isJson = contentType.Contains("json", StringComparison.OrdinalIgnoreCase);

        string body;
        if (!string.IsNullOrWhiteSpace(config.WebhookBodyTemplate))
        {
            body = TemplateFormatter.Format(config.WebhookBodyTemplate, context, jsonEscape: isJson);
        }
        else
        {
            body = JsonSerializer.Serialize(new
            {
                title,
                message,
                server = context.Server,
                user = context.User,
                item = context.Item,
                device = context.Device,
                client = context.Client,
                mediaType = context.MediaType,
                playMethod = context.PlayMethod,
                elapsedSeconds = context.ElapsedSeconds,
                limitSeconds = context.LimitSeconds,
                remainingSeconds = context.RemainingSeconds
            });
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            var mediaType = MediaTypeHeaderValue.TryParse(contentType, out var parsed)
                ? parsed.MediaType ?? "application/json"
                : "application/json";

            using var request = new HttpRequestMessage(method, webhookUri)
            {
                Content = new StringContent(body, Encoding.UTF8, mediaType)
            };
            ApplyCustomHeaders(request, config.WebhookHeaders);

            var client = _httpClientFactory.CreateClient(NamedClient.Default);
            using var response = await client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                _logger.LogWarning("Failed to send webhook notification (HTTP {StatusCode}).", status);
                return Fail("Webhook", $"HTTP {status}");
            }

            return Ok("Webhook");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            _logger.LogWarning("Failed to send webhook notification.");
            return Fail("Webhook", "Request failed.");
        }
    }

    private async Task<NotificationChannelResult?> SendDiscordAsync(
        PluginConfiguration config,
        string title,
        string message,
        TemplateContext context,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var url = config.DiscordWebhookUrl?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            return null;
        }

        if (!IsValidHttpUrl(url, out var discordUri))
        {
            _logger.LogWarning("Invalid Discord webhook URL configured. Skipping Discord notification.");
            return Fail("Discord", "Invalid HTTP/HTTPS URL.");
        }

        var payload = JsonSerializer.Serialize(new
        {
            embeds = new[]
            {
                new
                {
                    title,
                    description = message,
                    color = 15105570,
                    fields = new[]
                    {
                        new { name = "User", value = context.User, inline = true },
                        new { name = "Device", value = $"{context.Device} ({context.Client})", inline = true },
                        new { name = "Paused", value = $"{context.ElapsedSeconds}s / {context.LimitSeconds}s", inline = true }
                    },
                    timestamp = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
                }
            }
        });

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            using var request = new HttpRequestMessage(HttpMethod.Post, discordUri)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };

            var client = _httpClientFactory.CreateClient(NamedClient.Default);
            using var response = await client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                _logger.LogWarning("Failed to send Discord notification (HTTP {StatusCode}).", status);
                return Fail("Discord", $"HTTP {status}");
            }

            return Ok("Discord");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Avoid logging webhook URL which includes the secret token path.
            _logger.LogWarning("Failed to send Discord notification.");
            return Fail("Discord", "Request failed.");
        }
    }

    private async Task<NotificationChannelResult?> SendGotifyAsync(
        PluginConfiguration config,
        string title,
        string message,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var baseUrl = config.GotifyUrl?.Trim().TrimEnd('/');
        var token = config.GotifyToken?.Trim();
        if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(token))
        {
            return null;
        }

        if (!IsValidHttpUrl($"{baseUrl}/message", out var gotifyUri))
        {
            _logger.LogWarning("Invalid Gotify URL configured. Skipping Gotify notification.");
            return Fail("Gotify", "Invalid HTTP/HTTPS URL.");
        }

        var payload = JsonSerializer.Serialize(new
        {
            title,
            message,
            priority = Math.Clamp(config.GotifyPriority, 0, 10)
        });

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            using var request = new HttpRequestMessage(HttpMethod.Post, gotifyUri)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            request.Headers.TryAddWithoutValidation("X-Gotify-Key", SanitizeHeaderValue(token));

            var client = _httpClientFactory.CreateClient(NamedClient.Default);
            using var response = await client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                _logger.LogWarning("Failed to send Gotify notification (HTTP {StatusCode}).", status);
                return Fail("Gotify", $"HTTP {status}");
            }

            return Ok("Gotify");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            _logger.LogWarning("Failed to send Gotify notification.");
            return Fail("Gotify", "Request failed.");
        }
    }

    private async Task<NotificationChannelResult?> SendPushoverAsync(
        PluginConfiguration config,
        string title,
        string message,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var appToken = config.PushoverAppToken?.Trim();
        var userKey = config.PushoverUserKey?.Trim();
        if (string.IsNullOrEmpty(appToken) || string.IsNullOrEmpty(userKey))
        {
            return null;
        }

        var formData = new List<KeyValuePair<string, string>>
        {
            new("token", appToken),
            new("user", userKey),
            new("title", title),
            new("message", message),
            new("priority", Math.Clamp(config.PushoverPriority, -2, 2).ToString(CultureInfo.InvariantCulture))
        };

        var device = config.PushoverDevice?.Trim();
        if (!string.IsNullOrEmpty(device))
        {
            formData.Add(new("device", device));
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.pushover.net/1/messages.json")
            {
                Content = new FormUrlEncodedContent(formData)
            };

            var client = _httpClientFactory.CreateClient(NamedClient.Default);
            using var response = await client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                _logger.LogWarning("Failed to send Pushover notification (HTTP {StatusCode}).", status);
                return Fail("Pushover", $"HTTP {status}");
            }

            return Ok("Pushover");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            _logger.LogWarning("Failed to send Pushover notification.");
            return Fail("Pushover", "Request failed.");
        }
    }

    private static bool IsValidHttpUrl(string url, out Uri uri)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out uri!)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static void ApplyCustomHeaders(HttpRequestMessage request, string? rawHeaders)
    {
        if (string.IsNullOrWhiteSpace(rawHeaders))
        {
            return;
        }

        var lines = rawHeaders.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var separatorIndex = rawLine.IndexOf(':', StringComparison.Ordinal);
            if (separatorIndex <= 0)
            {
                continue;
            }

            var headerName = rawLine[..separatorIndex].Trim();
            var headerValue = SanitizeHeaderValue(rawLine[(separatorIndex + 1)..]);
            if (string.IsNullOrEmpty(headerName))
            {
                continue;
            }

            // Skip Content-Type here since it belongs on HttpContent.
            if (string.Equals(headerName, "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            request.Headers.TryAddWithoutValidation(headerName, headerValue);
        }
    }

    private static string SanitizeHeaderValue(string value)
    {
        return value
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
    }

    private static NotificationChannelResult Ok(string channel) => new()
    {
        Channel = channel,
        Success = true
    };

    private static NotificationChannelResult Fail(string channel, string error) => new()
    {
        Channel = channel,
        Success = false,
        Error = error
    };
}
