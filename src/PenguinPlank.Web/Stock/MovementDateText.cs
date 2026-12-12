using System.Globalization;
using PenguinPlank.Web.Markets;

namespace PenguinPlank.Web.Stock;

/// <summary>Formats a movement date in the business time zone for the Movements view (requirement 4.3).</summary>
public static class MovementDateText
{
    /// <summary>Formats an instant as, for example, "Fri 12 Dec 2025, 2:44 PM" in the current culture.</summary>
    /// <param name="instant">The movement date.</param>
    /// <param name="timeZoneId">The time zone; the business time zone (<see cref="TimezoneOptions.DefaultTimezoneId"/>) when omitted.</param>
    /// <returns>
    /// The local date and time with the year, since the history can span years; the UTC time followed by " UTC" when the
    /// zone is not known to the runtime.
    /// </returns>
    public static string Format(DateTimeOffset instant, string timeZoneId = TimezoneOptions.DefaultTimezoneId)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        if (TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo? zone))
        {
            return Text(TimeZoneInfo.ConvertTime(instant, zone), culture);
        }

        return Text(instant.ToUniversalTime(), culture) + " UTC";
    }

    private static string Text(DateTimeOffset local, CultureInfo culture) =>
        local.ToString("ddd d MMM yyyy, ", culture) + local.ToString("t", culture);
}
