namespace PenguinPlank.Application.Inventory;

/// <summary>Which kind of code a Lookup_Query matched.</summary>
public enum LookupMatchKind
{
    /// <summary>A ProductVariant SKU.</summary>
    Sku = 0,

    /// <summary>A ProductVariant barcode.</summary>
    Barcode = 1,

    /// <summary>A ProductPiece piece code.</summary>
    PieceCode = 2,
}

/// <summary>On-hand quantity at one Location.</summary>
/// <param name="LocationId">The Location identifier.</param>
/// <param name="LocationName">The Location display name.</param>
/// <param name="Quantity">The whole on-hand quantity.</param>
public sealed record LookupLocationQuantity(Guid LocationId, string LocationName, int Quantity);

/// <summary>
/// The staff-safe read model of a matched item. It carries no cost fields (requirement 15.2).
/// </summary>
public sealed record LookupResult
{
    /// <summary>How the query matched.</summary>
    public required LookupMatchKind MatchKind { get; init; }

    /// <summary>The matched variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The variant SKU.</summary>
    public required string Sku { get; init; }

    /// <summary>The variant barcode, when it has one.</summary>
    public string? Barcode { get; init; }

    /// <summary>The variant display name, when it has one.</summary>
    public string? VariantName { get; init; }

    /// <summary>The matched piece, when the query matched a piece code.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The matched piece code, when the query matched a piece code.</summary>
    public string? PieceCode { get; init; }

    /// <summary>
    /// <see langword="true"/> when the matched record is archived (requirement 11.6). A piece match counts as
    /// archived when either the piece or its variant is archived.
    /// </summary>
    public required bool IsArchived { get; init; }

    /// <summary>The on-hand quantity by Location. A piece is on hand (1) at its current Location unless it is sold.</summary>
    public required IReadOnlyList<LookupLocationQuantity> OnHand { get; init; }
}
