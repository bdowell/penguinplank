using System.Globalization;
using PenguinPlank.Web.Markets;

namespace PenguinPlank.Web.Emphasis;

/// <summary>Says how soon an Event starts, for the Upcoming badge (requirements 5.3 and 5.4).</summary>
public static class UpcomingEventText
{
    /// <summary>The number of days ahead that still counts as upcoming.</summary>
    public const int UpcomingWindowDays = 7;

    /// <summary>Returns the upcoming text, counting calendar days in the Event's timezone.</summary>
    /// <param name="start">The Event start.</param>
    /// <param name="timezone">The Event timezone id; an unknown or missing id falls back to UTC.</param>
    /// <param name="status">The Event status label.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>
    /// <c>Today</c>, <c>Tomorrow</c> or <c>In N days</c>; <see langword="null"/> for a closed or canceled Event, an
    /// Event on an earlier date, or one more than <see cref="UpcomingWindowDays"/> days away.
    /// </returns>
    public static string? For(DateTimeOffset start, string? timezone, string? status, DateTimeOffset now)
    {
        if (IsFinal(status))
        {
            return null;
        }

        TimeZoneInfo zone = ResolveZone(timezone);
        DateOnly startDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime);
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        int days = startDate.DayNumber - today.DayNumber;
        return days switch
        {
            < 0 or > UpcomingWindowDays => null,
            0 => "Today",
            1 => "Tomorrow",
            _ => string.Create(CultureInfo.InvariantCulture, $"In {days} days"),
        };
    }

    private static bool IsFinal(string? status)
    {
        string trimmed = status?.Trim() ?? string.Empty;
        return string.Equals(trimmed, EventStatusActions.Closed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, EventStatusActions.Canceled, StringComparison.OrdinalIgnoreCase);
    }

    private static TimeZoneInfo ResolveZone(string? timezone)
    {
        if (string.IsNullOrWhiteSpace(timezone))
        {
            return TimeZoneInfo.Utc;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timezone.Trim());
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}
