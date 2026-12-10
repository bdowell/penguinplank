using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Production;

/// <summary>The filter, sort, and paging intent for listing production batches (requirement 3.9).</summary>
public sealed record ProductionBatchQuery
{
    /// <summary>Only batches with this status label, or <see langword="null"/> for any status.</summary>
    public string? Status { get; init; }

    /// <summary>Only batches with this priority, or <see langword="null"/> for any priority.</summary>
    public int? Priority { get; init; }

    /// <summary>Only batches whose target date falls in this range.</summary>
    public TargetDateRange TargetDates { get; init; } = TargetDateRange.Unbounded;

    /// <summary>Only batches with at least one line or sublot of this variant, or <see langword="null"/> for any.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>Only batches made for this stored order, or <see langword="null"/> for any.</summary>
    public Guid? SourceOrderId { get; init; }

    /// <summary>Only batches made for an order that are still in progress (not completed or canceled).</summary>
    public bool InProgressForOrders { get; init; }

    /// <summary>Only batches that are still in production (not completed or canceled).</summary>
    public bool OpenOnly { get; init; }

    /// <summary>The field to sort by. The batch identifier always breaks ties.</summary>
    public ProductionBatchSortField SortField { get; init; } = ProductionBatchSorting.DefaultField;

    /// <summary>Whether to sort in descending order.</summary>
    public bool Descending { get; init; }

    /// <summary>The paging intent. Defaults to the first page at the default size.</summary>
    public PageRequest Page { get; init; } = PageRequest.Default;
}
