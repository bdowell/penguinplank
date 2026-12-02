using System.Text.Json.Serialization;

namespace PenguinPlank.Contracts.Inventory;

/// <summary>
/// The transport shape for one inventory balance. Cost fields are present only for an Owner and are
/// omitted for Staff (requirement 15.2). The <see cref="ETag"/> exposes the row version.
/// </summary>
public sealed record InventoryBalanceResponse
{
    /// <summary>The balance's stable identifier.</summary>
    public required Guid BalanceId { get; init; }

    /// <summary>The variant held.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The Location holding the stock.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The on-hand whole quantity.</summary>
    public required int Quantity { get; init; }

    /// <summary>The carried unit cost. Owner only; the property is omitted from Staff JSON.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UnitCost { get; init; }

    /// <summary>The carried total cost. Owner only; the property is omitted from Staff JSON.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TotalCost { get; init; }

    /// <summary>The opaque concurrency token.</summary>
    public required string ETag { get; init; }
}
