namespace PenguinPlank.Contracts.Markets;

/// <summary>
/// The request body for allocating stock to an Event with <c>POST /api/v1/events/{id}/allocations</c>. The request
/// needs an <c>Idempotency-Key</c> header, which does not travel in the body.
/// </summary>
public sealed record CreateAllocationContract
{
    /// <summary>The product variant to allocate. Required.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>The serialized piece to allocate. Optional; when given, the quantity must be 1.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The positive whole-unit quantity to allocate. Required.</summary>
    public int? Quantity { get; init; }
}

/// <summary>The response to a created allocation.</summary>
public sealed record AllocationCreatedResponse
{
    /// <summary>The new allocation identifier.</summary>
    public required Guid Id { get; init; }
}

/// <summary>One allocation in a response.</summary>
public sealed record AllocationResponse
{
    /// <summary>The allocation identifier.</summary>
    public required Guid AllocationId { get; init; }

    /// <summary>The allocated variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The allocated piece, if any.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The allocated whole-unit quantity.</summary>
    public required int AllocatedQuantity { get; init; }

    /// <summary>The quantity already packed against the allocation.</summary>
    public required int FulfilledQuantity { get; init; }

    /// <summary>The allocation state: <c>Reserved</c>, <c>Fulfilled</c> or <c>Released</c>.</summary>
    public required string State { get; init; }

    /// <summary>The quoted strong ETag of the allocation's current version, sent as <c>If-Match</c> on a release.</summary>
    public required string ETag { get; init; }
}

/// <summary>The planned, allocated and packed quantities of one variant for an Event, with its shortage.</summary>
public sealed record EventAllocationVariantResponse
{
    /// <summary>The variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The variant's name or SKU.</summary>
    public string? Label { get; init; }

    /// <summary>The quantity the packing plan calls for.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The quantity held by non-released allocations.</summary>
    public required int AllocatedQuantity { get; init; }

    /// <summary>The quantity already packed.</summary>
    public required int PackedQuantity { get; init; }

    /// <summary>The quantity the plan still lacks against available stock.</summary>
    public required int ShortageQuantity { get; init; }
}

/// <summary>An Event's allocations with the per-variant summary.</summary>
public sealed record EventAllocationsResponse
{
    /// <summary>The Event the allocations belong to.</summary>
    public required Guid EventId { get; init; }

    /// <summary>One summary per planned or allocated variant.</summary>
    public required IReadOnlyList<EventAllocationVariantResponse> Variants { get; init; }

    /// <summary>Every allocation of the Event, including released ones.</summary>
    public required IReadOnlyList<AllocationResponse> Allocations { get; init; }
}
