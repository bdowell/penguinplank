using System.Globalization;

namespace PenguinPlank.Web.Operations;

/// <summary>Wording shared by the production queue and its details panel.</summary>
public static class ProductionQueueText
{
    /// <summary>Describes work due before the next market, naming the market and its date when known.</summary>
    /// <param name="nextEvent">The next market, or <see langword="null"/> when unknown.</param>
    /// <returns>For example "Due before Spring Market, Sat 14 Mar".</returns>
    public static string BeforeMarket(NextEventInfo? nextEvent) =>
        nextEvent is null
            ? "Due before the next market"
            : $"Due before {nextEvent.Name}, {nextEvent.StartInstant.ToString("ddd d MMM", CultureInfo.CurrentCulture)}";

    /// <summary>Formats a target date for the queue.</summary>
    /// <param name="target">The target date, or <see langword="null"/>.</param>
    /// <returns>For example "Fri 20 Feb", or "No date".</returns>
    public static string Target(DateOnly? target) =>
        target is DateOnly date ? date.ToString("ddd d MMM", CultureInfo.CurrentCulture) : "No date";

    /// <summary>Formats a unit count with its label.</summary>
    /// <param name="units">The units.</param>
    /// <returns>For example "1 unit" or "6 units".</returns>
    public static string Units(int units) => units == 1 ? "1 unit" : string.Create(CultureInfo.CurrentCulture, $"{units} units");
}
