namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The catalog facts about one existing variant that the planner needs.</summary>
/// <param name="VariantId">The variant id.</param>
/// <param name="ProductId">The owning product id.</param>
/// <param name="Sku">The SKU.</param>
/// <param name="Barcode">The barcode, or <see langword="null"/>.</param>
/// <param name="RetailPrice">The retail price in USD, or <see langword="null"/>.</param>
/// <param name="IsArchived">Whether the variant is archived.</param>
public sealed record ExistingVariantFact(
    Guid VariantId,
    Guid ProductId,
    string Sku,
    string? Barcode,
    decimal? RetailPrice,
    bool IsArchived);
