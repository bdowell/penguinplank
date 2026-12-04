namespace PenguinPlank.Contracts.Inventory;

/// <summary>The quantity available at the Workshop for an unallocated order.</summary>
public sealed record AvailableStockResponse
{
    /// <summary>The variant checked.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The Workshop quantity excluding quarantine and active Event allocations.</summary>
    public required int AvailableQuantity { get; init; }
}
