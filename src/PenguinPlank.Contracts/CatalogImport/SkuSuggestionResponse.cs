namespace PenguinPlank.Contracts.CatalogImport;

/// <summary>
/// A suggested match between an unmapped import row and exactly one existing variant with the same
/// SKU, awaiting an accept or decline decision (requirements 6.2, 7.7).
/// </summary>
public sealed record SkuSuggestionResponse
{
    /// <summary>The existing variant the SKU matched.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The existing variant's product.</summary>
    public required Guid ProductId { get; init; }

    /// <summary>The existing variant's SKU.</summary>
    public required string Sku { get; init; }

    /// <summary>The decision state as a stable string ("Pending", "Accepted", or "Declined").</summary>
    public required string Decision { get; init; }
}
