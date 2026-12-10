namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The request body for creating a production batch. The required <c>Idempotency-Key</c> travels as an HTTP
/// header, not in the body.
/// </summary>
public sealed record CreateBatchContract
{
    /// <summary>The workflow template the batch follows.</summary>
    public Guid? WorkflowId { get; init; }

    /// <summary>The target completion date (<c>yyyy-MM-dd</c>).</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>
    /// The planned start date (<c>yyyy-MM-dd</c>) the target date is compared with. Defaults to today in the
    /// business timezone.
    /// </summary>
    public DateOnly? PlannedStartDate { get; init; }

    /// <summary>The priority. A higher number runs sooner.</summary>
    public int? Priority { get; init; }

    /// <summary>The batch lines. At least one is required.</summary>
    public IReadOnlyList<BatchLineContract?>? Lines { get; init; }

    /// <summary>
    /// The optional workflow stages this batch leaves out. Omit it, or send an empty list, to include every stage.
    /// A required stage cannot be skipped.
    /// </summary>
    public IReadOnlyList<Guid>? SkippedStageIds { get; init; }

    /// <summary>The customer order the batch is made for, or omitted for stock work.</summary>
    public BatchSourceOrderContract? SourceOrder { get; init; }

    /// <summary>Gets the Event a stock batch is prepared for. Without a target date, the Event's date is used.</summary>
    public Guid? EventId { get; init; }
}

/// <summary>The customer order a batch is made for.</summary>
public sealed record BatchSourceOrderContract
{
    /// <summary>The sales channel: "Faire", "Shopify" or "Etsy".</summary>
    public string Channel { get; init; } = string.Empty;

    /// <summary>The stored order, when the channel's orders are stored in the app.</summary>
    public Guid? OrderId { get; init; }

    /// <summary>The order number.</summary>
    public string OrderNumber { get; init; } = string.Empty;
}
