using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PenguinPlank.Web.Operations;

/// <summary>Formats an Event start instant in the Event's own time zone.</summary>
public static class EventTimeFormatter
{
    private const string Pattern = "ddd d MMM yyyy, HH:mm";

    /// <summary>Formats an instant for display.</summary>
    /// <param name="instant">The instant.</param>
    /// <param name="timezoneId">The IANA time zone id, or <see langword="null"/>.</param>
    /// <returns>The local time text; UTC is used and named when the zone is missing or unknown.</returns>
    public static string Format(DateTimeOffset instant, string? timezoneId)
    {
        if (!string.IsNullOrWhiteSpace(timezoneId) && TryFindZone(timezoneId, out TimeZoneInfo? zone))
        {
            DateTimeOffset local = TimeZoneInfo.ConvertTime(instant, zone);
            return string.Create(CultureInfo.InvariantCulture, $"{local.ToString(Pattern, CultureInfo.InvariantCulture)} ({timezoneId})");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{instant.UtcDateTime.ToString(Pattern, CultureInfo.InvariantCulture)} (UTC)");
    }

    private static bool TryFindZone(string timezoneId, [NotNullWhen(true)] out TimeZoneInfo? zone)
    {
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timezoneId);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            zone = null;
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            zone = null;
            return false;
        }
    }
}
