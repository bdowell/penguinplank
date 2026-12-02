using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Application.Markets;

/// <summary>Reads an Event's allocations as Application read models.</summary>
public interface IEventAllocationReader
{
    /// <summary>
    /// Lists an Event's allocations and, for each variant, the planned, allocated and packed quantities and the
    /// shortage against the packing plan.
    /// </summary>
    /// <param name="eventId">The Event identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The view, or <see langword="null"/> when the Event does not exist.</returns>
    Task<EventAllocationsView?> ListAsync(Guid eventId, CancellationToken cancellationToken);
}

/// <summary>An Event's allocations with the per-variant summary.</summary>
public sealed record EventAllocationsView
{
    /// <summary>The Event the allocations belong to.</summary>
    public required Guid EventId { get; init; }

    /// <summary>One summary per planned or allocated variant.</summary>
    public required IReadOnlyList<EventAllocationVariantView> Variants { get; init; }

    /// <summary>Every allocation of the Event, including released ones.</summary>
    public required IReadOnlyList<AllocationView> Allocations { get; init; }
}

/// <summary>The planned, allocated and packed quantities of one variant with its shortage.</summary>
public sealed record EventAllocationVariantView
{
    /// <summary>The variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The variant's name or SKU, or <see langword="null"/> when the variant no longer exists.</summary>
    public string? Label { get; init; }

    /// <summary>The planned quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The quantity held by non-released allocations.</summary>
    public required int AllocatedQuantity { get; init; }

    /// <summary>The packed quantity.</summary>
    public required int PackedQuantity { get; init; }

    /// <summary>The shortage against the packing plan.</summary>
    public required int ShortageQuantity { get; init; }
}

/// <summary>One allocation as read by a client.</summary>
public sealed record AllocationView
{
    /// <summary>The allocation identifier.</summary>
    public required Guid AllocationId { get; init; }

    /// <summary>The allocated variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The allocated piece, if any.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The allocated quantity.</summary>
    public required int AllocatedQuantity { get; init; }

    /// <summary>The quantity already packed against the allocation.</summary>
    public required int FulfilledQuantity { get; init; }

    /// <summary>The allocation state.</summary>
    public required AllocationState State { get; init; }

    /// <summary>The quoted strong ETag of the row version.</summary>
    public required string ETagToken { get; init; }
}
