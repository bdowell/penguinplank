using PenguinPlank.Contracts.Fulfillment;

namespace PenguinPlank.Web.Catalog;

/// <summary>Words the Shopify count of one variant for the Variants page (requirements 3.1, 3.2 and 3.3).</summary>
public static class VariantStockText
{
    /// <summary>The note shown under a reported count of zero.</summary>
    public const string OutOfStock = "Out of stock";

    /// <summary>Words one variant's Shopify count.</summary>
    /// <param name="item">The variant's stock, or <see langword="null"/> when it was not returned.</param>
    /// <param name="stockRead">
    /// Whether the counts were read. When <see langword="false"/> the page states once that the counts could not be read,
    /// so the row shows <see cref="ShopifyStockText.Unknown"/> with no note.
    /// </param>
    /// <returns>
    /// The number for a count above zero; "0" with the muted note <see cref="OutOfStock"/> for zero; otherwise the text and
    /// reason from <see cref="ShopifyStockText"/>.
    /// </returns>
    public static VariantStockView For(FulfillmentStockItemResponse? item, bool stockRead)
    {
        if (!stockRead)
        {
            return new VariantStockView(ShopifyStockText.Unknown, null, false);
        }

        if (item?.AvailableQuantity == 0)
        {
            return new VariantStockView(ShopifyStockText.Count(item), OutOfStock, true);
        }

        return new VariantStockView(ShopifyStockText.Count(item), ShopifyStockText.Explanation(item), false);
    }
}
