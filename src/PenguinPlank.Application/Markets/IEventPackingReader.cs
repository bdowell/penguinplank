using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>Reads an Event's packing plan as Application read models.</summary>
public interface IEventPackingReader
{
    /// <summary>
    /// Lists the packing items of an Event ordered by kind (products, then consumables, then equipment), then
    /// label, then identifier.
    /// </summary>
    /// <param name="eventId">The Event identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The items, empty when the plan has none, or <see langword="null"/> when the Event does not exist.</returns>
    Task<IReadOnlyList<EventPackingItemView>?> ListAsync(Guid eventId, CancellationToken cancellationToken);
}

/// <summary>One line of an Event packing plan as read by a client.</summary>
public sealed record EventPackingItemView
{
    /// <summary>The packing item identifier.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>The item kind.</summary>
    public required PackingItemKind Kind { get; init; }

    /// <summary>The referenced ProductVariant or EventEquipment, or <see langword="null"/> for a Consumable.</summary>
    public Guid? ReferenceId { get; init; }

    /// <summary>
    /// What to show for the item: the Consumable's name, the variant's name or SKU, or the equipment name.
    /// <see langword="null"/> when the referenced record no longer exists.
    /// </summary>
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

    /// <summary>The quoted strong ETag of the row version.</summary>
    public required string ETagToken { get; init; }
}
