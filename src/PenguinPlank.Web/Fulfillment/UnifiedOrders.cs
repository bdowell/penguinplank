using System.Globalization;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Contracts.Wholesale;

namespace PenguinPlank.Web.Fulfillment;

/// <summary>One product line of an order on the Orders screen.</summary>
/// <param name="Title">What the marketplace calls the item.</param>
/// <param name="Sku">The marketplace's SKU, when it gave one.</param>
/// <param name="Quantity">The units ordered.</param>
/// <param name="MatchedLabel">The matched catalog product, or <see langword="null"/> when unmatched.</param>
/// <param name="MatchedSku">The matched product's SKU.</param>
public sealed record UnifiedOrderLine(string Title, string? Sku, int Quantity, string? MatchedLabel, string? MatchedSku)
{
    /// <summary>Gets whether the line is matched to a catalog product.</summary>
    public bool IsMatched => MatchedLabel is not null;
}

/// <summary>An outstanding order from any marketplace, in the one shape the Orders screen shows.</summary>
/// <param name="Marketplace">Shopify, Faire or Etsy.</param>
/// <param name="Id">The order's stored id.</param>
/// <param name="OrderNumber">The marketplace's order number or name.</param>
/// <param name="Recipient">The shipping recipient or retailer, or <see langword="null"/> when unknown. For Shopify orders, the name from the shipping address when available, or billing address as fallback. For Faire orders, the retailer business name.</param>
/// <param name="OrderedOn">The order date.</param>
/// <param name="ShipBy">The ship-by date, or <see langword="null"/> when the marketplace and owner gave none.</param>
/// <param name="Status">The fulfillment status text.</param>
/// <param name="Lines">The product lines.</param>
/// <param name="MarketplaceUrl">The order in the marketplace's own admin, or <see langword="null"/> when no address is known.</param>
/// <param name="PlanningHref">Where the order is matched and planned.</param>
/// <param name="Concerns">What needs the owner's attention, in plain words.</param>
public sealed record UnifiedOrder(
    string Marketplace,
    Guid Id,
    string OrderNumber,
    string? Recipient,
    DateOnly OrderedOn,
    DateOnly? ShipBy,
    string Status,
    IReadOnlyList<UnifiedOrderLine> Lines,
    string? MarketplaceUrl,
    string PlanningHref,
    IReadOnlyList<string> Concerns)
{
    /// <summary>Gets the units ordered.</summary>
    public int ItemCount => Lines.Sum(line => line.Quantity);

    /// <summary>Gets how many lines are not matched to a catalog product.</summary>
    public int UnmatchedLines => Lines.Count(line => !line.IsMatched);

    /// <summary>Gets whether anything needs the owner's attention.</summary>
    public bool NeedsAttention => Concerns.Count > 0;
}

/// <summary>The counts at the top of the Orders screen.</summary>
/// <param name="Open">Outstanding orders.</param>
/// <param name="NeedingAttention">Orders with something to review.</param>
/// <param name="Overdue">Orders whose ship-by date has passed.</param>
/// <param name="DueToday">Orders due today.</param>
public sealed record UnifiedOrderSummary(int Open, int NeedingAttention, int Overdue, int DueToday);

/// <summary>How the Orders screen is ordered.</summary>
public enum UnifiedOrderSort
{
    /// <summary>Soonest ship-by date first; orders with no date last.</summary>
    ShipByAscending,

    /// <summary>Latest order date first.</summary>
    OrderedNewest,

    /// <summary>Earliest order date first.</summary>
    OrderedOldest,
}

/// <summary>Which count a filter chip on the Orders screen selects.</summary>
public enum UnifiedOrderFilter
{
    /// <summary>Every outstanding order.</summary>
    All,

    /// <summary>Orders with something to review.</summary>
    NeedsAttention,

    /// <summary>Orders past their ship-by date.</summary>
    Overdue,

    /// <summary>Orders due today.</summary>
    DueToday,

    /// <summary>Orders with no ship-by date.</summary>
    UnknownShipBy,
}

/// <summary>Builds the unified order list from each marketplace's orders, and searches, filters, sorts and counts it.</summary>
public static class UnifiedOrders
{
    private const string ShopifyMarketplace = "Shopify";

    /// <summary>Converts the open Shopify orders. A Shopify order linked to a Faire order is shown once, as the Faire order.</summary>
    /// <param name="snapshot">The Shopify snapshot, or <see langword="null"/> when it is not loaded.</param>
    /// <returns>The open orders.</returns>
    public static IReadOnlyList<UnifiedOrder> FromShopify(ShopifyOrdersResponse? snapshot)
    {
        if (snapshot is null)
        {
            return [];
        }

        return
        [
            .. snapshot.Orders
                .Where(order => order.Closure == "Open" && order.LinkedFaireOrderId is null)
                .Select(order => new UnifiedOrder(
                    ShopifyMarketplace,
                    order.Id,
                    order.Name,
                    order.CustomerName,
                    DateOnly.FromDateTime(order.OrderedAtUtc.ToLocalTime().DateTime),
                    order.ShopifyShipBy ?? order.PlanningShipBy,
                    ShopifyText.Status(order.FulfillmentStatus),
                    [.. order.Lines.Select(line => new UnifiedOrderLine(
                        string.IsNullOrWhiteSpace(line.VariantTitle) ? line.Title : line.Title + " - " + line.VariantTitle,
                        line.Sku,
                        line.CurrentQuantity,
                        line.VariantId is null ? null : line.VariantLabel ?? "Matched product",
                        line.MatchedSku))],
                    OrderUrl(snapshot.AdminOrdersUrl, order.ShopifyOrderId),
                    "order-planning/shopify/" + order.Id.ToString("D", CultureInfo.InvariantCulture),
                    ShopifyConcerns(order))),
        ];
    }

    /// <summary>Converts the orders imported from Faire or Etsy that have not shipped. Excluded orders are filtered out.</summary>
    /// <param name="orders">The imported orders, or <see langword="null"/> when they are not loaded.</param>
    /// <returns>The open orders.</returns>
    public static IReadOnlyList<UnifiedOrder> FromImported(IReadOnlyList<FaireOrderResponse>? orders)
    {
        if (orders is null)
        {
            return [];
        }

        return
        [
            .. orders
                .Where(order => order.ShippedAtUtc is null && !order.IsExcluded)
                .Select(order =>
                {
                    UnifiedOrderLine[] lines =
                    [
                        .. order.Lines.Select(line => new UnifiedOrderLine(
                            line.Description, line.Sku, line.Quantity, line.VariantId is null ? null : line.VariantLabel ?? line.ProductDescription ?? "Matched product", line.MatchedSku)),
                    ];
                    string[] concerns = lines.Any(line => !line.IsMatched) ? ["Some products are not matched to your catalog."] : [];
                    return new UnifiedOrder(
                        order.Source,
                        order.Id,
                        order.OrderNumber,
                        string.IsNullOrWhiteSpace(order.RetailerName) ? null : order.RetailerName,
                        order.OrderDate,
                        order.ShipDate,
                        "Not shipped",
                        lines,
                        null,
                        "order-planning/faire/" + order.Id.ToString("D", CultureInfo.InvariantCulture),
                        concerns);
                }),
        ];
    }

    /// <summary>Counts the orders.</summary>
    /// <param name="orders">The outstanding orders.</param>
    /// <param name="today">Today's date in the owner's time zone.</param>
    /// <returns>The counts.</returns>
    public static UnifiedOrderSummary Summarize(IReadOnlyList<UnifiedOrder> orders, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(orders);
        return new UnifiedOrderSummary(
            orders.Count,
            orders.Count(order => order.NeedsAttention),
            orders.Count(order => IsOverdue(order, today)),
            orders.Count(order => order.ShipBy == today));
    }

    /// <summary>Gets whether an order's ship-by date has passed.</summary>
    /// <param name="order">The order.</param>
    /// <param name="today">Today's date in the owner's time zone.</param>
    /// <returns><see langword="true"/> when it has a ship-by date before today.</returns>
    public static bool IsOverdue(UnifiedOrder order, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.ShipBy is DateOnly shipBy && shipBy < today;
    }

    /// <summary>Applies the marketplace, count filter and search, then the sort.</summary>
    /// <param name="orders">The outstanding orders.</param>
    /// <param name="marketplace">The marketplace to show only, or <see langword="null"/> for all.</param>
    /// <param name="filter">The count filter.</param>
    /// <param name="search">Text matched against recipient, order number, product title and SKU; blank matches every order.</param>
    /// <param name="sort">The order.</param>
    /// <param name="today">Today's date in the owner's time zone.</param>
    /// <returns>The orders to show.</returns>
    public static IReadOnlyList<UnifiedOrder> Query(
        IReadOnlyList<UnifiedOrder> orders, string? marketplace, UnifiedOrderFilter filter, string? search, UnifiedOrderSort sort, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(orders);
        string term = (search ?? string.Empty).Trim();
        IEnumerable<UnifiedOrder> shown = orders
            .Where(order => marketplace is null || string.Equals(order.Marketplace, marketplace, StringComparison.Ordinal))
            .Where(order => filter switch
            {
                UnifiedOrderFilter.NeedsAttention => order.NeedsAttention,
                UnifiedOrderFilter.Overdue => IsOverdue(order, today),
                UnifiedOrderFilter.DueToday => order.ShipBy == today,
                UnifiedOrderFilter.UnknownShipBy => order.ShipBy is null,
                _ => true,
            })
            .Where(order => term.Length == 0 || Matches(order, term));

        return
        [
            .. sort switch
            {
                UnifiedOrderSort.OrderedNewest => shown.OrderByDescending(order => order.OrderedOn).ThenBy(order => order.OrderNumber, StringComparer.Ordinal),
                UnifiedOrderSort.OrderedOldest => shown.OrderBy(order => order.OrderedOn).ThenBy(order => order.OrderNumber, StringComparer.Ordinal),
                _ => shown.OrderBy(order => order.ShipBy is null).ThenBy(order => order.ShipBy).ThenBy(order => order.OrderedOn).ThenBy(order => order.OrderNumber, StringComparer.Ordinal),
            },
        ];
    }

    private static bool Matches(UnifiedOrder order, string term) =>
        Contains(order.OrderNumber, term)
        || Contains(order.Recipient, term)
        || order.Lines.Any(line => Contains(line.Title, term) || Contains(line.Sku, term) || Contains(line.MatchedLabel, term) || Contains(line.MatchedSku, term));

    private static bool Contains(string? text, string term) => text?.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true;

    private static string[] ShopifyConcerns(ShopifyOrderResponse order)
    {
        var concerns = new List<string>();
        if (order.Lines.Any(line => line.VariantId is null))
        {
            concerns.Add("Some products are not matched to your catalog.");
        }

        if (order.IsPaymentPending)
        {
            concerns.Add("Payment is not complete.");
        }

        if (order.HoldReason is not null)
        {
            concerns.Add("On hold: " + order.HoldReason + ".");
        }

        if (order.SuspectedDuplicate && order.DuplicateDecision != "Separate")
        {
            concerns.Add("May duplicate a Faire order.");
        }

        if (order.ShopifyShipBy is null && order.PlanningShipBy is null)
        {
            concerns.Add("No ship-by date.");
        }

        return [.. concerns];
    }

    // An order's address is the store's admin orders address plus the numeric id at the end of its global id.
    private static string? OrderUrl(string? adminOrdersUrl, string shopifyOrderId)
    {
        int slash = shopifyOrderId.LastIndexOf('/');
        string number = slash >= 0 ? shopifyOrderId[(slash + 1)..] : shopifyOrderId;
        return adminOrdersUrl is not null && number.Length > 0 && number.All(char.IsAsciiDigit) ? adminOrdersUrl + "/" + number : null;
    }
}
