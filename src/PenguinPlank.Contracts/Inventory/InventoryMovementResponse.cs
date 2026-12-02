namespace PenguinPlank.Contracts.Inventory;

/// <summary>The transport shape for one append-only ledger movement with its lines.</summary>
public sealed record InventoryMovementResponse
{
    /// <summary>The movement's stable identifier.</summary>
    public required Guid MovementId { get; init; }

    /// <summary>The movement kind as a stable string (Receipt, Transfer, Sale, Return, Damage, Donation, Correction).</summary>
    public required string MovementType { get; init; }

    /// <summary>When the movement occurred, with offset.</summary>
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

    /// <summary>The movement's lines.</summary>
    public required IReadOnlyList<InventoryMovementLineResponse> Lines { get; init; }
}
