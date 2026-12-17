using PenguinPlank.Contracts.Fulfillment;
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
        new(OrderChannel.Shopify, true, "Read from Shopify with Refresh Shopify (read-only). A Shopify order linked to a Faire order is planned once, through the Faire order."),
        new(OrderChannel.Etsy, true, "Imported from Etsy packing slips. Etsy orders are not entered in Shopify."),
        new(OrderChannel.Willaphant, true, "Imported from Willaphant packing slips."),
    ];

    /// <summary>Gets the plan key of a Faire order.</summary>
    /// <param name="orderId">The stored order.</param>
    /// <returns>The key.</returns>
    public static string FaireKey(Guid orderId) => "faire:" + orderId.ToString("N");

    /// <summary>Gets the plan key of a Shopify order.</summary>
    /// <param name="orderId">The local Shopify order.</param>
    /// <returns>The key.</returns>
    public static string ShopifyKey(Guid orderId) => "shopify:" + orderId.ToString("N");

    /// <summary>
    /// Converts a Shopify order the server plans as Shopify demand: only its unfulfilled units assigned to the workshop are
    /// planned. Its deadline is Shopify's fulfill-by date, else the owner's planning date; it is never taken from the order date.
    /// </summary>
    /// <param name="order">The order.</param>
    /// <returns>The plan order.</returns>
    public static PlanOrder FromShopify(ShopifyOrderResponse order)
    {
        ArgumentNullException.ThrowIfNull(order);
        ShopifyOrderLineResponse[] lines = [.. order.Lines.Where(line => line.RemainingAtWorkshop > 0)];
        return new PlanOrder(
            ShopifyKey(order.Id),
            order.Id,
            OrderChannel.Shopify,
            order.Name,
            order.ShopifyShipBy ?? order.PlanningShipBy,
            null,
            false,
            [
                .. lines.Select((line, position) => new PlanLine(
                    position,
                    line.Id,
                    line.VariantId,
                    line.VariantLabel ?? line.Title,
                    null,
                    line.MatchedSku,
                    line.Sku,
                    string.IsNullOrWhiteSpace(line.VariantTitle) ? line.Title : $"{line.Title} – {line.VariantTitle}",
                    line.RemainingAtWorkshop,
                    true,
                    null,
                    null,
                    line.ETag)),
            ],
            order.ETag,
            null,
            order.OrderedAtUtc,
            new ShopifyOrderInfo(
                order.FulfillmentStatus,
                order.FinancialStatus,
                order.IsPaymentPending,
                order.HoldReason,
                order.Location,
                order.ShopifyShipBy,
                order.PlanningShipBy,
                order.SuspectedDuplicate,
                order.Lines.Sum(line => line.RemainingElsewhere),
                order.ProductionNotes));
    }

    /// <summary>Gets the reserved units the server credited to each plan order and variant.</summary>
    /// <param name="snapshot">The Shopify order snapshot.</param>
    /// <returns>Reserved units per plan key and variant.</returns>
    public static IReadOnlyDictionary<(string OrderKey, Guid VariantId), int> Reservations(ShopifyOrdersResponse? snapshot)
    {
        var units = new Dictionary<(string, Guid), int>();
        foreach (ShopifyReservationResponse item in snapshot?.Reservations ?? [])
        {
            string? key = item.Channel switch
            {
                "Shopify" => ShopifyKey(item.OrderId),
                "Faire" => FaireKey(item.OrderId),
                _ => null,
            };
            if (key is not null && item.Units > 0)
            {
                units[(key, item.VariantId)] = units.GetValueOrDefault((key, item.VariantId)) + item.Units;
            }
        }

        return units;
    }

    /// <summary>Converts an open imported order: a Faire order, an Etsy order, or a Willaphant order.</summary>
    /// <param name="order">The order.</param>
    /// <param name="markedInShopify">Whether the session's legacy "already entered in Shopify" tick is set for it.</param>
    /// <returns>The plan order.</returns>
    public static PlanOrder FromFaire(FaireOrderResponse order, bool markedInShopify)
    {
        ArgumentNullException.ThrowIfNull(order);
        bool isEtsy = IsEtsy(order);
        bool isWillaphant = string.Equals(order.Source, "Willaphant", StringComparison.OrdinalIgnoreCase);
        string? shopifyOrder = (isEtsy || isWillaphant) ? null : order.ShopifyOrderReference;
        OrderChannel channel = isEtsy ? OrderChannel.Etsy : isWillaphant ? OrderChannel.Willaphant : OrderChannel.Faire;
        return new PlanOrder(
            FaireKey(order.Id),
            order.Id,
            channel,
            order.OrderNumber,
            order.ShipDate,
            shopifyOrder,
            !isEtsy && !isWillaphant && markedInShopify && string.IsNullOrWhiteSpace(shopifyOrder),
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

    /// <summary>Checks whether an imported order came from Etsy.</summary>
    /// <param name="order">The order.</param>
    /// <returns>Whether its source is Etsy.</returns>
    public static bool IsEtsy(FaireOrderResponse order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return string.Equals(order.Source, "Etsy", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gets the channel name of an imported order, for labels such as "Etsy order 4271113729".</summary>
    /// <param name="order">The order.</param>
    /// <returns>"Etsy", "Faire", or "Willaphant".</returns>
    public static string ChannelName(FaireOrderResponse order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.Source switch
        {
            "Etsy" => "Etsy",
            "Willaphant" => "Willaphant",
            _ => "Faire"
        };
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
