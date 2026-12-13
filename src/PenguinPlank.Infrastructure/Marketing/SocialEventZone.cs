using PenguinPlank.Domain.Common;

namespace PenguinPlank.Infrastructure.Marketing;

/// <summary>Resolves the time zone an event's times are shown in.</summary>
internal static class SocialEventZone
{
    /// <summary>
    /// Finds the event's own zone, then the business zone, then UTC.
    /// </summary>
    /// <param name="timezoneId">The event's stored IANA zone id, if any.</param>
    /// <param name="resolvedId">The id of the zone actually used.</param>
    /// <returns>The zone.</returns>
    public static TimeZoneInfo Resolve(string? timezoneId, out string resolvedId)
    {
        foreach (string? candidate in new[] { timezoneId?.Trim(), LocalDateConverter.BusinessTimeZoneId })
        {
            if (string.IsNullOrEmpty(candidate))
            {
                continue;
            }

            try
            {
                TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(candidate);
                resolvedId = candidate;
                return zone;
            }
            catch (TimeZoneNotFoundException)
            {
                // Try the next fallback.
            }
            catch (InvalidTimeZoneException)
            {
                // A damaged zone entry is treated like a missing one.
            }
        }

        resolvedId = TimeZoneInfo.Utc.Id;
        return TimeZoneInfo.Utc;
    }
}
