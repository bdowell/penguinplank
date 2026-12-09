using System.Globalization;
using PenguinPlank.Application.Dashboard;
using PenguinPlank.Contracts.Dashboard;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the dashboard read model to its response through an explicit field allowlist and attaches the API path of the
/// record that resolves each item (requirement 13.9). The mapper is pure and performs no I/O.
/// </summary>
public static class DashboardContractMapper
{
    /// <summary>Maps a dashboard view to its response.</summary>
    /// <param name="view">The read model.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static DashboardResponse ToResponse(DashboardView view)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        return new DashboardResponse
        {
            GeneratedAtUtc = view.GeneratedAtUtc,
            BusinessTimeZone = view.BusinessTimeZone,
            BusinessToday = view.BusinessToday,
            NextEvents =
            [
                .. view.NextEvents.Select(item => new DashboardEventResponse
                {
                    EventId = item.EventId,
                    Name = item.Name,
                    Venue = item.Venue,
                    Timezone = item.Timezone,
                    StartInstant = item.StartInstant,
                EndInstant = item.EndInstant,
                Address = item.Address,
                    Status = item.Status,
                    Link = EventLink(item.EventId),
                }),
            ],
            ProductionDeadlines =
            [
                .. view.ProductionDeadlines.Select(item => new DashboardBatchResponse
                {
                    BatchId = item.BatchId,
                    Status = item.Status,
                    Priority = item.Priority,
                    TargetDate = item.TargetDate,
                    PlannedQuantity = item.PlannedQuantity,
                    RemainingQuantity = item.RemainingQuantity,
                    IsOverdue = item.IsOverdue,
                    IsDueBeforeNextEvent = item.IsDueBeforeNextEvent,
                    Link = BatchLink(item.BatchId),
                }),
            ],
            BlockedStages =
            [
                .. view.BlockedStages.Select(item => new DashboardBlockedStageResponse
                {
                    BatchId = item.BatchId,
                    LineId = item.LineId,
                    StageName = item.StageName,
                    RemainingQuantity = item.RemainingQuantity,
                    WaitUntilUtc = item.WaitUntilUtc,
                    NextStageName = item.NextStageName,
                    NextAction = DescribeNextAction(item.NextStageName),
                    Link = BatchLink(item.BatchId),
                }),
            ],
            Shortages =
            [
                .. view.Shortages.Select(item => new DashboardShortageResponse
                {
                    EventId = item.EventId,
                    EventName = item.EventName,
                    PackingItemId = item.PackingItemId,
                    Label = item.Label,
                    PlannedQuantity = item.PlannedQuantity,
                    PackedQuantity = item.PackedQuantity,
                    ShortageQuantity = item.ShortageQuantity,
                    Link = PackingLink(item.EventId),
                }),
            ],
            MissingEquipment = [.. view.MissingEquipment.Select(ToPackingItemResponse)],
            UnpackedConsumables = [.. view.UnpackedConsumables.Select(ToPackingItemResponse)],
        };
    }

    /// <summary>Describes what to do with a line once its wait ends.</summary>
    /// <param name="nextStageName">The next stage name, or null when the line is at the last stage.</param>
    /// <returns>The action text.</returns>
    public static string DescribeNextAction(string? nextStageName) =>
        string.IsNullOrWhiteSpace(nextStageName)
            ? "Complete the batch when the wait ends."
            : string.Create(CultureInfo.InvariantCulture, $"Advance to {nextStageName} when the wait ends.");

    private static DashboardPackingItemResponse ToPackingItemResponse(DashboardPackingItemView item) =>
        new()
        {
            EventId = item.EventId,
            EventName = item.EventName,
            PackingItemId = item.PackingItemId,
            Label = item.Label,
            PlannedQuantity = item.PlannedQuantity,
            Link = PackingLink(item.EventId),
        };

    private static string EventLink(Guid eventId) =>
        string.Create(CultureInfo.InvariantCulture, $"{EventEndpoints.RoutePrefix}/{eventId:D}");

    private static string PackingLink(Guid eventId) =>
        string.Create(CultureInfo.InvariantCulture, $"{EventEndpoints.RoutePrefix}/{eventId:D}/packing-items");

    private static string BatchLink(Guid batchId) =>
        string.Create(CultureInfo.InvariantCulture, $"{ProductionBatchEndpoints.RoutePrefix}/{batchId:D}");
}
