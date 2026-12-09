namespace PenguinPlank.Application.Dashboard;

/// <summary>
/// The Phase B operational dashboard: next markets, production deadlines, blocked stages, shortages, and missing
/// packing items (requirements 13.1 to 13.5, 13.10).
/// </summary>
/// <remarks>
/// No panel carries a fee, cost, margin, or profit field, so Staff and Owner receive the same shape (requirement 15.2).
/// Listing, wholesale, contribution, and costing panels are not part of Phase B.
/// </remarks>
public sealed record DashboardView
{
    /// <summary>The instant the dashboard was evaluated at.</summary>
    public required DateTimeOffset GeneratedAtUtc { get; init; }

    /// <summary>The business timezone in which target dates, ship dates and weeks are local calendar dates.</summary>
    public string BusinessTimeZone { get; init; } = string.Empty;

    /// <summary>Today's date in the business timezone when the dashboard was built.</summary>
    public DateOnly BusinessToday { get; init; }

    /// <summary>The next upcoming Events, ordered by start time.</summary>
    public required IReadOnlyList<DashboardEventView> NextEvents { get; init; }

    /// <summary>Open production batches ordered by target date, with overdue and due-before-next-event marks.</summary>
    public required IReadOnlyList<DashboardBatchView> ProductionDeadlines { get; init; }

    /// <summary>Open lines held at a stage by a wait period, with remaining quantity and next action.</summary>
    public required IReadOnlyList<DashboardBlockedStageView> BlockedStages { get; init; }

    /// <summary>Product packing lines of upcoming Events that cannot be fully packed from available stock.</summary>
    public required IReadOnlyList<DashboardShortageView> Shortages { get; init; }

    /// <summary>Unchecked Equipment packing lines of upcoming Events.</summary>
    public required IReadOnlyList<DashboardPackingItemView> MissingEquipment { get; init; }

    /// <summary>Unchecked Consumable packing lines of upcoming Events.</summary>
    public required IReadOnlyList<DashboardPackingItemView> UnpackedConsumables { get; init; }
}

/// <summary>An upcoming Event on the dashboard.</summary>
public sealed record DashboardEventView
{
    /// <summary>The Event id, the record that resolves a packing issue.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event name.</summary>
    public required string Name { get; init; }

    /// <summary>The venue, or <see langword="null"/>.</summary>
    public string? Venue { get; init; }

    /// <summary>The IANA timezone the Event's local times are interpreted in, or <see langword="null"/>.</summary>
    public string? Timezone { get; init; }

    /// <summary>The Event start instant.</summary>
    public required DateTimeOffset StartInstant { get; init; }

    /// <summary>When the Event ends.</summary>
    public DateTimeOffset? EndInstant { get; init; }

    /// <summary>The Event's street address, when recorded.</summary>
    public string? Address { get; init; }

    /// <summary>The Event status name, or <see langword="null"/>.</summary>
    public string? Status { get; init; }
}

/// <summary>An open production batch on the dashboard's deadline panel.</summary>
public sealed record DashboardBatchView
{
    /// <summary>The batch id, the record that resolves an overdue batch.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The batch status label, or <see langword="null"/>.</summary>
    public string? Status { get; init; }

    /// <summary>The batch priority. A higher number runs sooner.</summary>
    public required int Priority { get; init; }

    /// <summary>The local target date, or <see langword="null"/> when none is recorded.</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>The planned quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The quantity not yet completed (never negative).</summary>
    public required int RemainingQuantity { get; init; }

    /// <summary>Whether the target date's local day has ended.</summary>
    public required bool IsOverdue { get; init; }

    /// <summary>Whether the target date is earlier than the next upcoming Event's start.</summary>
    public required bool IsDueBeforeNextEvent { get; init; }
}

/// <summary>A production line held at a stage by a wait period.</summary>
public sealed record DashboardBlockedStageView
{
    /// <summary>The owning batch id, the record that resolves the block.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The line id.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The blocking stage name, or <see langword="null"/> when the stage is no longer in the workflow.</summary>
    public string? StageName { get; init; }

    /// <summary>The whole quantity still to be produced on the line.</summary>
    public required int RemainingQuantity { get; init; }

    /// <summary>The instant the wait ends.</summary>
    public required DateTimeOffset WaitUntilUtc { get; init; }

    /// <summary>The stage the line advances to once the wait ends, or <see langword="null"/> when it is at the last stage.</summary>
    public string? NextStageName { get; init; }
}

/// <summary>A product packing line short of stock.</summary>
public sealed record DashboardShortageView
{
    /// <summary>The Event id, the record that resolves the shortage.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event name.</summary>
    public required string EventName { get; init; }

    /// <summary>The packing line id.</summary>
    public required Guid PackingItemId { get; init; }

    /// <summary>The product variant name or SKU, or <see langword="null"/>.</summary>
    public string? Label { get; init; }

    /// <summary>The planned quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The packed quantity.</summary>
    public required int PackedQuantity { get; init; }

    /// <summary>The positive shortage: planned less packed less eligible available stock.</summary>
    public required int ShortageQuantity { get; init; }
}

/// <summary>An unchecked Equipment or Consumable packing line.</summary>
public sealed record DashboardPackingItemView
{
    /// <summary>The Event id, the record that resolves the item.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event name.</summary>
    public required string EventName { get; init; }

    /// <summary>The packing line id.</summary>
    public required Guid PackingItemId { get; init; }

    /// <summary>The Equipment or Consumable name, or <see langword="null"/>.</summary>
    public string? Label { get; init; }

    /// <summary>The planned quantity.</summary>
    public required int PlannedQuantity { get; init; }
}
