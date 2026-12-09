namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The transport shape of a production batch in a list. It carries no cost, margin, or fee field, so Staff can
/// read it.
/// </summary>
public record ProductionBatchResponse
{
    /// <summary>The batch identifier.</summary>
    public Guid BatchId { get; init; }

    /// <summary>The workflow template the batch follows.</summary>
    public Guid WorkflowId { get; init; }

    /// <summary>The batch status label.</summary>
    public string? Status { get; init; }

    /// <summary>The batch priority. A higher number runs sooner.</summary>
    public int Priority { get; init; }

    /// <summary>The local target completion date, or <see langword="null"/> when none is recorded.</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>The planned quantity across all lines.</summary>
    public int PlannedQuantity { get; init; }

    /// <summary>The accepted quantity across all lines. It is zero until the batch completes.</summary>
    public int CompletedQuantity { get; init; }

    /// <summary>The instant the batch was created.</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The batch's concurrency token.</summary>
    public string ETag { get; init; } = string.Empty;

    /// <summary>The variant the batch makes (its first line's variant).</summary>
    public Guid VariantId { get; init; }

    /// <summary>The customer order the batch was made for, or <see langword="null"/> for stock work.</summary>
    public BatchSourceOrderContract? SourceOrder { get; init; }

    /// <summary>Gets the Event this stock batch is prepared for, or <see langword="null"/> when not linked.</summary>
    public BatchEventContract? Event { get; init; }

    /// <summary>Gets whether <see cref="TargetDate"/> is the linked Event's date because no production deadline was entered.</summary>
    public bool TargetDateFromEvent { get; init; }
}
