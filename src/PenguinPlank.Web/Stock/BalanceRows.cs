using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Web.Catalog;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.Web.Stock;

/// <summary>Builds the Balances rows of the Inventory page (requirements 2.1, 3.1, 3.2 and 3.3).</summary>
public static class BalanceRows
{
    /// <summary>The product text of a balance whose variant is not known to the page.</summary>
    public const string UnknownItem = "Unknown item";

    private static readonly WoodBadgeSet s_noWood = new([], 0);

    /// <summary>Builds one row per balance.</summary>
    /// <param name="balances">The workshop balances.</param>
    /// <param name="variantsById">The variants known to the page, archived included, by identifier.</param>
    /// <param name="productNames">The product names by product identifier.</param>
    /// <param name="species">The wood species names by identifier.</param>
    /// <param name="stockById">The Shopify counts by variant identifier; ignored when <paramref name="stockRead"/> is false.</param>
    /// <param name="stockRead">Whether the Shopify counts were read.</param>
    /// <returns>
    /// The rows sorted by product name, then variant name, then SKU, ignoring case, with rows whose variant is not known
    /// last. A row whose product name is missing or blank uses the SKU as its product text. A row whose variant is not
    /// known shows <see cref="UnknownItem"/>, no variant name, the variant identifier as its SKU and no wood.
    /// </returns>
    public static IReadOnlyList<BalanceRowModel> Build(
        IEnumerable<InventoryBalanceResponse> balances,
        IReadOnlyDictionary<Guid, VariantResponse> variantsById,
        IReadOnlyDictionary<Guid, string> productNames,
        IReadOnlyDictionary<Guid, WoodSpeciesName> species,
        IReadOnlyDictionary<Guid, FulfillmentStockItemResponse> stockById,
        bool stockRead)
    {
        ArgumentNullException.ThrowIfNull(balances);
        ArgumentNullException.ThrowIfNull(variantsById);
        ArgumentNullException.ThrowIfNull(productNames);
        ArgumentNullException.ThrowIfNull(species);
        ArgumentNullException.ThrowIfNull(stockById);
        return balances
            .Select(balance => (Row: BuildRow(balance, variantsById, productNames, species, stockById, stockRead),
                Known: variantsById.ContainsKey(balance.VariantId)))
            .OrderBy(entry => entry.Known ? 0 : 1)
            .ThenBy(entry => entry.Row.ProductName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Row.VariantName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Row.Sku, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Row)
            .ToList();
    }

    /// <summary>Calculates the difference badge number.</summary>
    /// <param name="shopifyCount">The Shopify count, or <see langword="null"/> when it is not known.</param>
    /// <param name="localQuantity">The local workshop quantity.</param>
    /// <returns>The absolute difference when the count is known and differs; otherwise <see langword="null"/>.</returns>
    public static int? DifferenceOf(int? shopifyCount, int localQuantity)
    {
        if (shopifyCount is not int count || count == localQuantity)
        {
            return null;
        }
        long difference = Math.Abs((long)count - localQuantity);
        return (int)Math.Min(difference, int.MaxValue);
    }

    private static BalanceRowModel BuildRow(
        InventoryBalanceResponse balance,
        IReadOnlyDictionary<Guid, VariantResponse> variantsById,
        IReadOnlyDictionary<Guid, string> productNames,
        IReadOnlyDictionary<Guid, WoodSpeciesName> species,
        IReadOnlyDictionary<Guid, FulfillmentStockItemResponse> stockById,
        bool stockRead)
    {
        FulfillmentStockItemResponse? item = stockRead && stockById.TryGetValue(balance.VariantId, out FulfillmentStockItemResponse? found)
            ? found
            : null;
        VariantStockView shopify = VariantStockText.For(item, stockRead);
        int? shopifyCount = item?.AvailableQuantity;
        int? difference = DifferenceOf(shopifyCount, balance.Quantity);
        if (!variantsById.TryGetValue(balance.VariantId, out VariantResponse? variant))
        {
            return new BalanceRowModel(
                balance, UnknownItem, string.Empty, balance.VariantId.ToString("D"), s_noWood, shopify, shopifyCount, difference);
        }
        string productName = productNames.TryGetValue(variant.ProductId, out string? name) && !string.IsNullOrWhiteSpace(name)
            ? name.Trim()
            : variant.Sku;
        WoodBadgeSet wood = WoodBadgeBuilder.Build(variant.WoodComposition, species, variant.Name);
        return new BalanceRowModel(
            balance, productName, VariantNameText.For(variant), variant.Sku, wood, shopify, shopifyCount, difference);
    }
}
