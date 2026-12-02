using System.Globalization;

namespace PenguinPlank.Web.Operations;

/// <summary>Builds the browser routes that resolve dashboard and workshop items.</summary>
/// <remarks>
/// Dashboard responses carry API addresses in their <c>Link</c> fields. The browser must open the matching
/// page rather than the JSON endpoint, so routes are built from the record ids (requirement B5 13.9).
/// </remarks>
public static class OperationsRoutes
{
    /// <summary>The browser route of the workshop board.</summary>
    public const string Workshop = "workshop";

    /// <summary>Builds the route that opens the workshop board focused on a batch.</summary>
    /// <param name="batchId">The batch id.</param>
    /// <returns>The relative route.</returns>
    public static string Batch(Guid batchId) =>
        string.Create(CultureInfo.InvariantCulture, $"{Workshop}?batch={batchId:D}");

    /// <summary>Builds the route of an Event.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <returns>The relative route.</returns>
    public static string Event(Guid eventId) =>
        string.Create(CultureInfo.InvariantCulture, $"events/{eventId:D}");

    /// <summary>Builds the route of an Event's packing checklist.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <returns>The relative route.</returns>
    public static string Packing(Guid eventId) =>
        string.Create(CultureInfo.InvariantCulture, $"events/{eventId:D}/packing");

    /// <summary>Builds the route of an Event's ending count, variance resolution, and close view.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <returns>The relative route.</returns>
    public static string Reconciliation(Guid eventId) =>
        string.Create(CultureInfo.InvariantCulture, $"events/{eventId:D}/reconciliation");
}
