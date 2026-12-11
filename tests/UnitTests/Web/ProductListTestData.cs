using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Small builders for the Products page helper tests.</summary>
internal static class ProductListTestData
{
    private static readonly DateTimeOffset s_created = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static ProductResponse Product(
        string name,
        string? category = null,
        string publicationState = "Draft",
        bool isActive = true) => new()
        {
            ProductId = Guid.NewGuid(),
            Name = name,
            Category = category,
            PublicationState = publicationState,
            IsActive = isActive,
            ETag = "etag",
            CreatedAt = s_created,
            UpdatedAt = s_created,
        };

    public static VariantResponse Variant(
        Guid productId,
        decimal? retailPrice = null,
        string currency = "USD",
        bool isActive = true,
        string? name = null,
        IReadOnlyList<WoodComponentContract>? wood = null) => new()
        {
            VariantId = Guid.NewGuid(),
            ProductId = productId,
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            Name = name,
            TrackingMode = "Quantity",
            UnitOfMeasure = "each",
            RetailPrice = retailPrice,
            Currency = currency,
            WoodComposition = wood ?? [],
            IsActive = isActive,
            ETag = "etag",
        };
}
