namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The read model for one <c>InventoryBalance</c>: the on-hand quantity of a variant at a Location.
/// </summary>
/// <remarks>
/// Cost fields are populated only when the requesting actor is an Owner; for Staff the reader
/// leaves them <see langword="null"/> (requirement 15.2). <see cref="ETagToken"/> exposes the
/// row version (requirement 2.11).
/// </remarks>
public sealed record InventoryBalanceView
{
    /// <summary>The balance's stable identifier.</summary>
    public required Guid BalanceId { get; init; }

    /// <summary>The variant held.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The Location holding the stock.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The on-hand whole quantity. Never negative.</summary>
    public required int Quantity { get; init; }

    /// <summary>The carried unit cost. Owner only.</summary>
    public decimal? UnitCost { get; init; }

    /// <summary>The carried total cost. Owner only.</summary>
    public decimal? TotalCost { get; init; }

    /// <summary>The opaque concurrency token derived from the row version.</summary>
    public required string ETagToken { get; init; }
}
