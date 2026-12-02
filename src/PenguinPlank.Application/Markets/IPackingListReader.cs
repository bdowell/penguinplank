using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>Reads the facts an Event's Packing_List is built from.</summary>
public interface IPackingListReader
{
    /// <summary>Reads an Event's packing lines with their labels, allocations and eligible stock.</summary>
    /// <param name="eventId">The Event identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The source facts, or <see langword="null"/> when the Event does not exist.</returns>
    Task<PackingListSource?> GetSourceAsync(Guid eventId, CancellationToken cancellationToken);
}

/// <summary>The stored facts of an Event's packing plan, before grouping and flagging.</summary>
public sealed record PackingListSource
{
    /// <summary>The Event identifier.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event name.</summary>
    public required string EventName { get; init; }

    /// <summary>The packing lines in any order.</summary>
    public required IReadOnlyList<PackingListSourceLine> Lines { get; init; }
}

/// <summary>One packing line with the display facts the grouper does not need.</summary>
public sealed record PackingListSourceLine
{
    /// <summary>The quantities, kind and checklist state the grouper flags.</summary>
    public required PackingListLineInput Input { get; init; }

    /// <summary>The referenced variant or equipment, or <see langword="null"/> for a Consumable.</summary>
    public Guid? ReferenceId { get; init; }

    /// <summary>The name to show, or <see langword="null"/> when the referenced record no longer exists.</summary>
    public string? Label { get; init; }

    /// <summary>The packing instructions, if any.</summary>
    public string? Instructions { get; init; }
}

/// <summary>A Packing_List: the packing plan grouped by kind with attention flags and totals.</summary>
public sealed record PackingListView
{
    /// <summary>The Event identifier.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event name.</summary>
    public required string EventName { get; init; }

    /// <summary>The Product, Consumable and Equipment groups, in that order.</summary>
    public required IReadOnlyList<PackingListGroupView> Groups { get; init; }

    /// <summary>The number of product lines with a shortage.</summary>
    public required int ShortageCount { get; init; }

    /// <summary>The number of Equipment lines not checked.</summary>
    public required int MissingEquipmentCount { get; init; }

    /// <summary>The number of product lines packed below their planned quantity.</summary>
    public required int UnfinishedProductCount { get; init; }
}

/// <summary>The lines of one kind on a Packing_List.</summary>
public sealed record PackingListGroupView
{
    /// <summary>The kind.</summary>
    public required PackingItemKind Kind { get; init; }

    /// <summary>The lines of that kind.</summary>
    public required IReadOnlyList<PackingListLineView> Lines { get; init; }
}

/// <summary>One flagged Packing_List line.</summary>
public sealed record PackingListLineView
{
    /// <summary>The packing line identifier.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>The kind.</summary>
    public required PackingItemKind Kind { get; init; }

    /// <summary>The referenced variant or equipment, or <see langword="null"/> for a Consumable.</summary>
    public Guid? ReferenceId { get; init; }

    /// <summary>The name to show, if known.</summary>
    public string? Label { get; init; }

    /// <summary>The packing instructions, if any.</summary>
    public string? Instructions { get; init; }

    /// <summary>The planned quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The allocated quantity.</summary>
    public required int AllocatedQuantity { get; init; }

    /// <summary>The packed quantity.</summary>
    public required int PackedQuantity { get; init; }

    /// <summary>Whether the line is checked off.</summary>
    public required bool IsChecked { get; init; }

    /// <summary>The product shortage, zero when none.</summary>
    public required int ShortageQuantity { get; init; }

    /// <summary>Whether an Equipment line is unchecked.</summary>
    public required bool IsMissingEquipment { get; init; }

    /// <summary>Whether a product line is packed below its planned quantity.</summary>
    public required bool IsUnfinishedProduct { get; init; }
}
