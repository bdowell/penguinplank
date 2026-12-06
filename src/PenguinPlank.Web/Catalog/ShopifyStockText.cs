using System.Globalization;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Fulfillment;

namespace PenguinPlank.Web.Catalog;

/// <summary>Words the Shopify count of a variant, or of a product's variants, for the catalog screens.</summary>
public static class ShopifyStockText
{
    /// <summary>Shown when a count is not known.</summary>
    public const string Unknown = "Unknown";

    /// <summary>The explanation shown when the counts could not be read at all.</summary>
    public const string ReadFailedExplanation = "The Shopify counts could not be read.";

    /// <summary>Words one variant's count.</summary>
    /// <param name="item">The variant's stock, or <see langword="null"/> when it could not be read.</param>
    /// <returns>The count, or <see cref="Unknown"/>.</returns>
    public static string Count(FulfillmentStockItemResponse? item) =>
        item?.AvailableQuantity is int quantity ? quantity.ToString("N0", CultureInfo.CurrentCulture) : Unknown;

    /// <summary>Explains why a variant's count is unknown.</summary>
    /// <param name="item">The variant's stock, or <see langword="null"/> when it could not be read.</param>
    /// <returns>The reason, or <see langword="null"/> when the count is known.</returns>
    public static string? Explanation(FulfillmentStockItemResponse? item)
    {
        if (item is null)
        {
            return ReadFailedExplanation;
        }

        return item.AvailableQuantity is null ? PlanText.UnknownReason(item.UnknownReason) : null;
    }

    /// <summary>Totals the known counts of a product's variants.</summary>
    /// <param name="items">The stock of each variant that could be read.</param>
    /// <returns>The units counted and how many variants have no known count.</returns>
    public static (long Units, int UnknownVariants) Total(IEnumerable<FulfillmentStockItemResponse?> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        long units = 0;
        int unknown = 0;
        foreach (FulfillmentStockItemResponse? item in items)
        {
            if (item?.AvailableQuantity is int quantity)
            {
                units += Math.Max(0, quantity);
            }
            else
            {
                unknown++;
            }
        }

        return (units, unknown);
    }

    /// <summary>Words when Shopify last reported a count.</summary>
    /// <param name="item">The variant's stock.</param>
    /// <returns>A short "as of" phrase, or <see langword="null"/> when there is no sync time.</returns>
    public static string? AsOf(FulfillmentStockItemResponse? item) =>
        item?.SyncedAtUtc is { } synced ? "as of " + PlanText.SyncTime(synced) : null;
}
