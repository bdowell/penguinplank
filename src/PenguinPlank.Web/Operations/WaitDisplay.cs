using System.Globalization;

namespace PenguinPlank.Web.Operations;

/// <summary>The wait state of a batch line at an instant.</summary>
/// <param name="IsWaiting">Whether the wait period is still running.</param>
/// <param name="Text">The text to show the user.</param>
public sealed record WaitStatus(bool IsWaiting, string Text);

/// <summary>Describes a line's wait period and the time remaining.</summary>
public static class WaitDisplay
{
    /// <summary>Describes the wait of a line.</summary>
    /// <param name="waitUntilUtc">The instant the wait ends, or <see langword="null"/> when none applies.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>The wait state.</returns>
    public static WaitStatus Describe(DateTimeOffset? waitUntilUtc, DateTimeOffset now)
    {
        if (waitUntilUtc is not DateTimeOffset until || until <= now)
        {
            return new WaitStatus(IsWaiting: false, waitUntilUtc is null ? "No wait period." : "Wait period finished.");
        }

        return new WaitStatus(IsWaiting: true, $"Waiting, {FormatRemaining(until - now)} remaining.");
    }

    /// <summary>Formats a positive duration using its two largest units.</summary>
    /// <param name="remaining">The remaining time.</param>
    /// <returns>The text, such as <c>1 d 3 h</c> or <c>2 h 15 min</c>.</returns>
    public static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining < TimeSpan.FromMinutes(1))
        {
            return "less than 1 min";
        }

        int days = remaining.Days;
        int hours = remaining.Hours;
        int minutes = remaining.Minutes;
        if (days > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{days} d {hours} h");
        }

        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours} h {minutes} min")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes} min");
    }
}
