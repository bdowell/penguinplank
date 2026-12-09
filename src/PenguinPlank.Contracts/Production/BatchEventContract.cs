namespace PenguinPlank.Contracts.Production;

/// <summary>The Event a stock batch is prepared for.</summary>
public sealed record BatchEventContract
{
    /// <summary>Gets the Event.</summary>
    public Guid EventId { get; init; }

    /// <summary>Gets the Event name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the Event's start date in its own timezone.</summary>
    public DateOnly Date { get; init; }
}

/// <summary>The body of <c>PUT /api/v1/production-batches/{id}/plan</c>: the Event and production deadline of a batch.</summary>
public sealed record UpdateBatchPlanContract
{
    /// <summary>Gets the Event a stock batch is prepared for, or <see langword="null"/> to remove the link.</summary>
    public Guid? EventId { get; init; }

    /// <summary>Gets the production deadline, or <see langword="null"/> to use the linked Event's date.</summary>
    public DateOnly? TargetDate { get; init; }
}
