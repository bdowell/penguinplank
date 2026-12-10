namespace PenguinPlank.Application.ShopifySync;

/// <summary>Everything one read-only Shopify fetch returned.</summary>
/// <param name="Products">The products with their variants.</param>
/// <param name="Locations">The Shopify locations.</param>
/// <param name="Levels">The available quantity of each inventory item at each location.</param>
public sealed record ShopifyCatalogSnapshot(
    IReadOnlyList<ShopifyProduct> Products,
    IReadOnlyList<ShopifyLocation> Locations,
    IReadOnlyList<ShopifyInventoryLevel> Levels);

/// <summary>A Shopify product.</summary>
/// <param name="Id">The Shopify product global id.</param>
/// <param name="Handle">The product handle.</param>
/// <param name="Title">The product title.</param>
/// <param name="DescriptionHtml">The HTML description.</param>
/// <param name="ProductType">The product type.</param>
/// <param name="Status">The status: ACTIVE, ARCHIVED, DRAFT, or UNLISTED.</param>
/// <param name="OptionNames">The option names, in position order.</param>
/// <param name="Variants">The variants.</param>
public sealed record ShopifyProduct(
    string Id,
    string Handle,
    string Title,
    string? DescriptionHtml,
    string? ProductType,
    string? Status,
    IReadOnlyList<string> OptionNames,
    IReadOnlyList<ShopifyVariant> Variants);

/// <summary>A Shopify variant.</summary>
/// <param name="Id">The Shopify variant global id.</param>
/// <param name="Sku">The SKU, or absent.</param>
/// <param name="Barcode">The barcode, or absent.</param>
/// <param name="Price">The price as Shopify formats it, or absent.</param>
/// <param name="OptionValues">The selected option values, in option position order.</param>
/// <param name="InventoryItemId">The Shopify inventory item global id, or absent.</param>
public sealed record ShopifyVariant(
    string Id,
    string? Sku,
    string? Barcode,
    string? Price,
    IReadOnlyList<string> OptionValues,
    string? InventoryItemId);

/// <summary>A Shopify location.</summary>
/// <param name="Id">The Shopify location global id.</param>
/// <param name="Name">The location name.</param>
public sealed record ShopifyLocation(string Id, string Name);

/// <summary>The available quantity of one inventory item at one location.</summary>
/// <param name="InventoryItemId">The Shopify inventory item global id.</param>
/// <param name="LocationId">The Shopify location global id.</param>
/// <param name="Available">The available quantity.</param>
/// <param name="Committed">The units Shopify holds for unfulfilled orders at the location, or <see langword="null"/> when not read.</param>
/// <param name="OnHand">The units Shopify counts on hand at the location, or <see langword="null"/> when not read.</param>
public sealed record ShopifyInventoryLevel(string InventoryItemId, string LocationId, int Available, int? Committed = null, int? OnHand = null);
