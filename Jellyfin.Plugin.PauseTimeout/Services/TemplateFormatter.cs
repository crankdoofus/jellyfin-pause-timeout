using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Jellyfin.Plugin.PauseTimeout.Services;

/// <summary>
/// Context values used to populate message and notification templates.
/// </summary>
public sealed class TemplateContext
{
    public string Server { get; init; } = Environment.MachineName;

    public string User { get; init; } = "Unknown";

    public string Item { get; init; } = "Unknown";

    public string Device { get; init; } = "Unknown";

    public string Client { get; init; } = "Unknown";

    public int ElapsedSeconds { get; init; }

    public int RemainingSeconds { get; init; }

    public int LimitSeconds { get; init; }

    public string MediaType { get; init; } = "Unknown";

    public string PlayMethod { get; init; } = "Unknown";
}

/// <summary>
/// Formats templates and evaluates HH:mm time windows.
/// </summary>
internal static class TemplateFormatter
{
    /// <summary>
    /// Replaces supported placeholders in a template string.
    /// </summary>
    /// <param name="template">Template containing {placeholder} tokens.</param>
    /// <param name="context">Values to substitute.</param>
    /// <param name="jsonEscape">When true, JSON-escapes substituted values.</param>
    /// <returns>The rendered string.</returns>
    public static string Format(string template, TemplateContext context, bool jsonEscape = false)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        string Encode(string? value)
        {
            var raw = value ?? string.Empty;
            return jsonEscape ? JsonEncodedText.Encode(raw).ToString() : raw;
        }

        var elapsedMinutes = context.ElapsedSeconds / 60;
        var replacements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["{server}"] = Encode(context.Server),
            ["{user}"] = Encode(context.User),
            ["{item}"] = Encode(context.Item),
            ["{device}"] = Encode(context.Device),
            ["{client}"] = Encode(context.Client),
            ["{elapsed}"] = context.ElapsedSeconds.ToString(CultureInfo.InvariantCulture),
            ["{elapsed_min}"] = elapsedMinutes.ToString(CultureInfo.InvariantCulture),
            ["{remaining}"] = context.RemainingSeconds.ToString(CultureInfo.InvariantCulture),
            ["{limit}"] = context.LimitSeconds.ToString(CultureInfo.InvariantCulture),
            ["{media_type}"] = Encode(context.MediaType),
            ["{play_method}"] = Encode(context.PlayMethod)
        };

        var result = template;
        foreach (var pair in replacements)
        {
            result = result.Replace(pair.Key, pair.Value, StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    /// <summary>
    /// Determines whether <paramref name="localTimeOfDay"/> falls inside a configured HH:mm window.
    /// Handles overnight wrap-around windows such as 23:00 to 07:00.
    /// </summary>
    public static bool IsWithinTimeWindow(TimeSpan localTimeOfDay, string? startText, string? endText)
    {
        if (!TryParseHourMinute(startText, out var start) || !TryParseHourMinute(endText, out var end))
        {
            return false;
        }

        if (start == end)
        {
            return true;
        }

        if (start < end)
        {
            return localTimeOfDay >= start && localTimeOfDay < end;
        }

        // Overnight window (e.g. 23:00 -> 07:00)
        return localTimeOfDay >= start || localTimeOfDay < end;
    }

    private static bool TryParseHourMinute(string? text, out TimeSpan result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return TimeSpan.TryParseExact(
            text.Trim(),
            [@"hh\:mm", @"h\:mm"],
            CultureInfo.InvariantCulture,
            out result)
            && result >= TimeSpan.Zero
            && result < TimeSpan.FromDays(1);
    }
}
