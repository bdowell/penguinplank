using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Web.Catalog;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.Web.Stock;

/// <summary>One variant's workshop balance as shown on the Inventory page (requirements 2.1, 3.1 and 3.2).</summary>
/// <param name="Balance">The balance read from the server.</param>
/// <param name="ProductName">
/// The trimmed product name; the SKU when the product name is not known; <see cref="BalanceRows.UnknownItem"/> when the
/// variant itself is not known.
/// </param>
/// <param name="VariantName">
/// The variant name, or <see cref="VariantNameText.DefaultName"/> when it is blank; empty when the variant is not known.
/// </param>
/// <param name="Sku">The SKU, or the variant identifier text when the variant is not known.</param>
/// <param name="Wood">The wood pills.</param>
/// <param name="Shopify">The Shopify count as shown in the "In Shopify" column.</param>
/// <param name="ShopifyCount">The Shopify count when it was read and is known; otherwise <see langword="null"/>.</param>
/// <param name="Difference">
/// The absolute difference between <paramref name="ShopifyCount"/> and the local quantity when the count is known and
/// differs; otherwise <see langword="null"/>.
/// </param>
public sealed record BalanceRowModel(
    InventoryBalanceResponse Balance,
    string ProductName,
    string VariantName,
    string Sku,
    WoodBadgeSet Wood,
    VariantStockView Shopify,
    int? ShopifyCount,
    int? Difference);
