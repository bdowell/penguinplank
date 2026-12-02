using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The read model for one append-only <c>InventoryMovement</c> with its lines.
/// </summary>
public sealed record InventoryMovementView
{
    /// <summary>The movement's stable identifier.</summary>
    public required Guid MovementId { get; init; }

    /// <summary>The kind of movement.</summary>
    public required MovementType MovementType { get; init; }

    /// <summary>When the movement occurred.</summary>
    public required DateTimeOffset MovementDate { get; init; }

    /// <summary>The actor who recorded the movement, when known.</summary>
    public Guid? ActorId { get; init; }

    /// <summary>The recorded reason or note, when any.</summary>
    public string? Reason { get; init; }

    /// <summary>The related sale, for Sale and Return movements.</summary>
    public Guid? RelatedSaleId { get; init; }

    /// <summary>The source Location, when the movement removes stock.</summary>
    public Guid? SourceLocationId { get; init; }

    /// <summary>The destination Location, when the movement adds stock.</summary>
    public Guid? DestinationLocationId { get; init; }

    /// <summary>The movement's lines, in stable order.</summary>
    public required IReadOnlyList<InventoryMovementLineView> Lines { get; init; }
}
