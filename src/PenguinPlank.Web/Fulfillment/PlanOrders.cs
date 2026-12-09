using PenguinPlank.Contracts.Wholesale;

namespace PenguinPlank.Web.Fulfillment;

/// <summary>Whether an order source feeds the plan today.</summary>
/// <param name="Channel">The channel.</param>
/// <param name="IsAvailable">Whether its orders are planned today.</param>
/// <param name="Detail">How orders arrive, or what is missing.</param>
public sealed record OrderSourceStatus(OrderChannel Channel, bool IsAvailable, string Detail);

/// <summary>
/// The order sources the plan supports. A new source adds its orders as <see cref="PlanOrder"/> values with its own
/// <see cref="OrderChannel"/>; the allocation, views and lumber list need no change.
/// </summary>
public static class OrderSources
{
    /// <summary>Gets the key of the manual items, which plan as one undated order.</summary>
    public const string ManualKey = "manual";

    private const string VariantNameSeparator = " — ";

    /// <summary>Describes each source.</summary>
    /// <returns>Faire, Shopify and Etsy, with what works today.</returns>
    public static IReadOnlyList<OrderSourceStatus> Describe() =>
    [
        new(OrderChannel.Faire, true, "Imported from Faire packing slips."),
        new(OrderChannel.Shopify, false, "Shopify orders are not read yet: the Shopify connection reads products, inventory and locations only. Link a Faire order to its Shopify order by number."),
        new(OrderChannel.Etsy, false, "No Etsy connection yet."),
    ];

    /// <summary>Gets the plan key of a Faire order.</summary>
    /// <param name="orderId">The stored order.</param>
    /// <returns>The key.</returns>
    public static string FaireKey(Guid orderId) => "faire:" + orderId.ToString("N");

    /// <summary>Converts an open Faire order.</summary>
    /// <param name="order">The order.</param>
    /// <param name="markedInShopify">Whether the session's legacy "already entered in Shopify" tick is set for it.</param>
    /// <returns>The plan order.</returns>
    public static PlanOrder FromFaire(FaireOrderResponse order, bool markedInShopify)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new PlanOrder(
            FaireKey(order.Id),
            order.Id,
            OrderChannel.Faire,
            order.OrderNumber,
            order.ShipDate,
            order.ShopifyOrderReference,
            markedInShopify && string.IsNullOrWhiteSpace(order.ShopifyOrderReference),
            [
                .. order.Lines.Select((line, position) => new PlanLine(
                    position,
                    line.Id,
                    line.VariantId,
                    line.ProductDescription ?? line.VariantLabel ?? line.Description,
                    VariantName(line.VariantLabel, line.MatchedSku),
                    line.MatchedSku,
                    line.Sku,
                    line.Description,
                    line.Quantity,
                    line.MatchVerified,
                    line.SkuVariantId,
                    line.SkuVariantLabel,
                    line.ETag)),
            ],
            order.ETag,
            order.RetailerName);
    }

    /// <summary>Converts the manual items into one undated order, planned after every dated order.</summary>
    /// <param name="items">The items.</param>
    /// <returns>The plan order, or <see langword="null"/> when there are none.</returns>
    public static PlanOrder? FromManual(IReadOnlyList<ManualPlanItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        ManualPlanItem[] positive = [.. items.Where(item => item.Quantity > 0)];
        return positive.Length == 0
            ? null
            : new PlanOrder(
                ManualKey,
                null,
                OrderChannel.Manual,
                "Manual items",
                null,
                null,
                false,
                [.. positive.Select((item, position) => new PlanLine(position, null, item.VariantId, item.Label, null, null, null, item.Label, item.Quantity))]);
    }

    // "SKU — Name" labels carry the variant name after the SKU.
    private static string? VariantName(string? label, string? sku)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        int index = label.IndexOf(VariantNameSeparator, StringComparison.Ordinal);
        return index >= 0 && (sku is null || label.StartsWith(sku, StringComparison.OrdinalIgnoreCase)) ? label[(index + VariantNameSeparator.Length)..] : null;
    }
}
