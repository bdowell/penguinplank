namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>A proposed match between an unmapped file record and an existing variant with the same SKU.</summary>
/// <param name="ProductId">The product of the suggested variant.</param>
/// <param name="VariantId">The suggested existing variant.</param>
/// <param name="Sku">The shared SKU.</param>
/// <param name="ProductName">The suggested product's current name, shown to help the Owner decide.</param>
public sealed record SkuSuggestion(Guid ProductId, Guid VariantId, string Sku, string ProductName);
