using System.Globalization;

namespace PenguinPlank.Application.Integrations.Webhooks;

/// <summary>Pure replay-window check for a signed callback timestamp.</summary>
public static class WebhookReplayWindow
{
    /// <summary>
    /// Determines whether a timestamp header value (decimal Unix seconds) lies inside the window.
    /// </summary>
    /// <param name="timestamp">The raw header value; null, blank, signed, or non-decimal text is outside.</param>
    /// <param name="now">The current instant from the injected clock.</param>
    /// <param name="options">The validated window.</param>
    /// <returns><see langword="true"/> when the timestamp is neither too old nor too far in the future.</returns>
    public static bool IsWithin(string? timestamp, System.DateTimeOffset now, WebhookReplayOptions options)
    {
        System.ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrEmpty(timestamp)
            || !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long issuedAt))
        {
            return false;
        }

        long ageSeconds = now.ToUnixTimeSeconds() - issuedAt;
        long maximumAgeSeconds = (long)options.MaximumAge.TotalSeconds;
        long maximumFutureSeconds = (long)options.MaximumFutureSkew.TotalSeconds;

        return ageSeconds <= maximumAgeSeconds && ageSeconds >= -maximumFutureSeconds;
    }
}
