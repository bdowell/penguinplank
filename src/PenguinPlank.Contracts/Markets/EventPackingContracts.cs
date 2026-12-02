namespace PenguinPlank.Contracts.Markets;

/// <summary>
/// The request body for creating an Event's packing plan with <c>POST /api/v1/events/{id}/packing-plan</c>. The
/// request needs an <c>Idempotency-Key</c> header, which does not travel in the body.
/// </summary>
public sealed record CreatePackingPlanContract
{
    /// <summary>The packing template whose items are copied into the plan. Required.</summary>
    public Guid? TemplateId { get; init; }
}

/// <summary>The response to a created packing plan.</summary>
public sealed record PackingPlanCreatedResponse
{
    /// <summary>The Event that received the plan.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The number of packing lines created.</summary>
    public required int ItemCount { get; init; }
}

/// <summary>One line of an Event packing plan in a response.</summary>
public sealed record EventPackingItemResponse
{
    /// <summary>The packing item identifier.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>The item kind: <c>Product</c>, <c>Consumable</c> or <c>Equipment</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>The referenced product variant or equipment id; absent for a Consumable.</summary>
    public Guid? ReferenceId { get; init; }

    /// <summary>The Consumable's name, or the current name of the referenced variant or equipment.</summary>
    public string? Label { get; init; }

    /// <summary>The planned whole-unit quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The packed whole-unit quantity.</summary>
    public required int ActualQuantity { get; init; }

    /// <summary>Whether the line is checked off.</summary>
    public required bool IsChecked { get; init; }

    /// <summary>The allocation the line draws down, if any.</summary>
    public Guid? AllocationId { get; init; }

    /// <summary>The packing instructions copied from the template, if any.</summary>
    public string? Instructions { get; init; }

    /// <summary>The quoted strong ETag of the line's current version.</summary>
    public required string ETag { get; init; }
}

/// <summary>
/// An Event's packing plan with products, consumables and equipment as separate lists. Each line also carries its
/// kind.
/// </summary>
public sealed record EventPackingItemsResponse
{
    /// <summary>The Event the plan belongs to.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The product lines.</summary>
    public required IReadOnlyList<EventPackingItemResponse> Products { get; init; }

    /// <summary>The consumable lines.</summary>
    public required IReadOnlyList<EventPackingItemResponse> Consumables { get; init; }

    /// <summary>The reusable equipment lines.</summary>
    public required IReadOnlyList<EventPackingItemResponse> Equipment { get; init; }
}
