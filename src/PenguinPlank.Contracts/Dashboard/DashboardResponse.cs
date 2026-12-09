namespace PenguinPlank.Contracts.Dashboard;

/// <summary>
/// The response to <c>GET /api/v1/dashboard</c>. No panel carries a fee, cost, margin, or profit field, so Staff and
/// Owner receive the same shape.
/// </summary>
public sealed record DashboardResponse
{
    /// <summary>The instant the dashboard was evaluated at.</summary>
    public required DateTimeOffset GeneratedAtUtc { get; init; }

    /// <summary>Gets the business timezone (IANA id) in which target dates, ship dates and weeks are local calendar dates.</summary>
    public string BusinessTimeZone { get; init; } = string.Empty;

    /// <summary>Gets today's date in the business timezone.</summary>
    public DateOnly BusinessToday { get; init; }

    /// <summary>The next upcoming Events, ordered by start time.</summary>
    public required IReadOnlyList<DashboardEventResponse> NextEvents { get; init; }

    /// <summary>Open production batches ordered by target date.</summary>
    public required IReadOnlyList<DashboardBatchResponse> ProductionDeadlines { get; init; }

    /// <summary>Open lines held at a stage by a wait period.</summary>
    public required IReadOnlyList<DashboardBlockedStageResponse> BlockedStages { get; init; }

    /// <summary>Product packing lines of upcoming Events that are short of stock.</summary>
    public required IReadOnlyList<DashboardShortageResponse> Shortages { get; init; }

    /// <summary>Unchecked Equipment packing lines of upcoming Events.</summary>
    public required IReadOnlyList<DashboardPackingItemResponse> MissingEquipment { get; init; }

    /// <summary>Unchecked Consumable packing lines of upcoming Events.</summary>
    public required IReadOnlyList<DashboardPackingItemResponse> UnpackedConsumables { get; init; }
}

/// <summary>An upcoming Event on the dashboard.</summary>
public sealed record DashboardEventResponse
{
    /// <summary>The Event id.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event name.</summary>
    public required string Name { get; init; }

    /// <summary>The venue, if any.</summary>
    public string? Venue { get; init; }

    /// <summary>The IANA timezone of the Event's local times, if any.</summary>
    public string? Timezone { get; init; }

    /// <summary>The Event start instant.</summary>
    public required DateTimeOffset StartInstant { get; init; }

    /// <summary>Gets when the Event ends, or <see langword="null"/> when unknown.</summary>
    public DateTimeOffset? EndInstant { get; init; }

    /// <summary>Gets the Event's street address, when recorded.</summary>
    public string? Address { get; init; }

    /// <summary>The Event status name, if any.</summary>
    public string? Status { get; init; }

    /// <summary>The API path of the Event.</summary>
    public required string Link { get; init; }
}

/// <summary>An open production batch on the dashboard.</summary>
public sealed record DashboardBatchResponse
{
    /// <summary>The batch id.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The batch status label, if any.</summary>
    public string? Status { get; init; }

    /// <summary>The batch priority. A higher number runs sooner.</summary>
    public required int Priority { get; init; }

    /// <summary>The local target date, if any.</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>The planned quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The quantity not yet completed.</summary>
    public required int RemainingQuantity { get; init; }

    /// <summary>Whether the target date's local day has ended.</summary>
    public required bool IsOverdue { get; init; }

    /// <summary>Whether the target date is earlier than the next upcoming Event's start.</summary>
    public required bool IsDueBeforeNextEvent { get; init; }

    /// <summary>The API path of the batch that resolves an overdue or due-soon item.</summary>
    public required string Link { get; init; }
}

/// <summary>A production line held at a stage by a wait period.</summary>
public sealed record DashboardBlockedStageResponse
{
    /// <summary>The owning batch id.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The line id.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The blocking stage name, if known.</summary>
    public string? StageName { get; init; }

    /// <summary>The whole quantity still to be produced on the line.</summary>
    public required int RemainingQuantity { get; init; }

    /// <summary>The instant the wait ends.</summary>
    public required DateTimeOffset WaitUntilUtc { get; init; }

    /// <summary>The stage the line advances to once the wait ends, or null when it is at the last stage.</summary>
    public string? NextStageName { get; init; }

    /// <summary>The next action: advance to the named stage, or complete the batch.</summary>
    public required string NextAction { get; init; }

    /// <summary>The API path of the batch.</summary>
    public required string Link { get; init; }
}

/// <summary>A product packing line short of stock.</summary>
public sealed record DashboardShortageResponse
{
    /// <summary>The Event id.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event name.</summary>
    public required string EventName { get; init; }

    /// <summary>The packing line id.</summary>
    public required Guid PackingItemId { get; init; }

    /// <summary>The product variant name or SKU, if known.</summary>
    public string? Label { get; init; }

    /// <summary>The planned quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The packed quantity.</summary>
    public required int PackedQuantity { get; init; }

    /// <summary>The positive shortage.</summary>
    public required int ShortageQuantity { get; init; }

    /// <summary>The API path of the Event's packing items.</summary>
    public required string Link { get; init; }
}

/// <summary>An unchecked Equipment or Consumable packing line.</summary>
public sealed record DashboardPackingItemResponse
{
    /// <summary>The Event id.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event name.</summary>
    public required string EventName { get; init; }

    /// <summary>The packing line id.</summary>
    public required Guid PackingItemId { get; init; }

    /// <summary>The Equipment or Consumable name, if known.</summary>
    public string? Label { get; init; }

    /// <summary>The planned quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The API path of the Event's packing items.</summary>
    public required string Link { get; init; }
}
