using System.Text.Json.Serialization;

namespace PenguinPlank.Contracts.Inventory;

/// <summary>The transport shape for one line of a ledger movement. Cost is Owner only.</summary>
public sealed record InventoryMovementLineResponse
{
    /// <summary>The line's stable identifier.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The variant moved.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The piece moved, for serialized variants.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The positive whole quantity moved.</summary>
    public required int Quantity { get; init; }

    /// <summary>The cost carried on this line. Owner only; the property is omitted from Staff JSON.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CarriedCost { get; init; }
}
