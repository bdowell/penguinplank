namespace PenguinPlank.Contracts.Markets;

/// <summary>
/// A printable, phone-friendly Packing_List for an Event with products, consumables and equipment as separate lists.
/// It carries no fee, cost, margin or profit field, so Staff and Owner receive the same shape.
/// </summary>
public sealed record PackingListResponse
{
    /// <summary>The Event the list belongs to.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event name.</summary>
    public required string EventName { get; init; }

    /// <summary>The product lines.</summary>
    public required IReadOnlyList<PackingListLineResponse> Products { get; init; }

    /// <summary>The consumable lines.</summary>
    public required IReadOnlyList<PackingListLineResponse> Consumables { get; init; }

    /// <summary>The reusable equipment lines.</summary>
    public required IReadOnlyList<PackingListLineResponse> Equipment { get; init; }

    /// <summary>The number of product lines with a shortage.</summary>
    public required int ShortageCount { get; init; }

    /// <summary>The number of equipment lines not yet checked.</summary>
    public required int MissingEquipmentCount { get; init; }

    /// <summary>The number of product lines packed below their planned quantity.</summary>
    public required int UnfinishedProductCount { get; init; }
}

/// <summary>One line of a Packing_List.</summary>
public sealed record PackingListLineResponse
{
    /// <summary>The packing item identifier.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>The item kind: <c>Product</c>, <c>Consumable</c> or <c>Equipment</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>The referenced product variant or equipment id; absent for a Consumable.</summary>
    public Guid? ReferenceId { get; init; }

    /// <summary>The name to show, if known.</summary>
    public string? Label { get; init; }

    /// <summary>The packing instructions, if any.</summary>
    public string? Instructions { get; init; }

    /// <summary>The planned whole-unit quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The allocated whole-unit quantity, zero for lines without stock.</summary>
    public required int AllocatedQuantity { get; init; }

    /// <summary>The packed whole-unit quantity.</summary>
    public required int PackedQuantity { get; init; }

    /// <summary>Whether the line is checked off.</summary>
    public required bool IsChecked { get; init; }

    /// <summary>The product shortage, zero when none.</summary>
    public required int ShortageQuantity { get; init; }

    /// <summary>Whether an equipment line is unchecked.</summary>
    public required bool IsMissingEquipment { get; init; }

    /// <summary>Whether a product line is packed below its planned quantity.</summary>
    public required bool IsUnfinishedProduct { get; init; }
}
