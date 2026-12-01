using PenguinPlank.Domain.Catalog;

namespace UnitTests.CatalogImport.Support;

/// <summary>A product variant in the <see cref="InMemoryImportCatalog"/>, including the fields the import must never change.</summary>
public sealed record ModelVariant(
    Guid VariantId,
    Guid ProductId,
    string Sku,
    string? Barcode,
    decimal? RetailPrice,
    string? Name,
    TrackingMode TrackingMode,
    string UnitOfMeasure,
    decimal? WholesalePrice,
    bool IsArchived);
