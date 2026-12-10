namespace PenguinPlank.Web.Fulfillment;

/// <summary>Where an order came from.</summary>
public enum OrderChannel
{
    /// <summary>A Faire wholesale order imported from its packing slip.</summary>
    Faire = 0,

    /// <summary>A Shopify order.</summary>
    Shopify = 1,

    /// <summary>An Etsy order.</summary>
    Etsy = 2,

    /// <summary>Items added to planning by hand.</summary>
    Manual = 3,
}

/// <summary>What is known about a variant's Shopify quantity.</summary>
/// <param name="Available">The quantity Shopify reported available, or <see langword="null"/> when it cannot be verified.</param>
/// <param name="UnknownReason">The reason code when the quantity is unknown.</param>
/// <param name="SyncedAtUtc">When Shopify reported it.</param>
public sealed record StockLookup(int? Available, string? UnknownReason, DateTimeOffset? SyncedAtUtc);

/// <summary>One line of demand in an order.</summary>
/// <param name="Position">The line's position in its order.</param>
/// <param name="LineId">The stored line, or <see langword="null"/> for a manual item.</param>
/// <param name="VariantId">The matched catalog variant, or <see langword="null"/> when unmatched.</param>
/// <param name="Title">The readable product name and wood, or the variant label.</param>
/// <param name="VariantName">The variant's own name, for example "Cherry / 8\" x 12\"".</param>
/// <param name="MatchedSku">The matched variant's SKU.</param>
/// <param name="SourceSku">The SKU printed on the source order.</param>
/// <param name="Description">The description printed on the source order.</param>
/// <param name="Quantity">The units ordered.</param>
/// <param name="MatchVerified">Whether the owner confirmed a match whose SKU differs from the source SKU.</param>
/// <param name="SkuVariantId">The catalog variant whose SKU equals the source SKU, when one exists.</param>
/// <param name="SkuVariantLabel">That variant's label.</param>
/// <param name="ETag">The stored line's version, for match changes.</param>
public sealed record PlanLine(
    int Position,
    Guid? LineId,
    Guid? VariantId,
    string Title,
    string? VariantName,
    string? MatchedSku,
    string? SourceSku,
    string Description,
    int Quantity,
    bool MatchVerified = false,
    Guid? SkuVariantId = null,
    string? SkuVariantLabel = null,
    string? ETag = null)
{
    /// <summary>Gets a value indicating whether the source SKU differs from the matched variant's SKU.</summary>
    public bool SkuDiffers =>
        VariantId is not null
        && !string.IsNullOrWhiteSpace(SourceSku)
        && !string.Equals(SourceSku.Trim(), MatchedSku?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets a value indicating whether the match must be checked before its lumber is counted.</summary>
    public bool MatchNeedsCheck => SkuDiffers && !MatchVerified;
}

/// <summary>An open order to plan.</summary>
/// <param name="Key">A stable key, unique across channels.</param>
/// <param name="OrderId">The stored order, or <see langword="null"/> for manual items.</param>
/// <param name="Channel">Where the order came from.</param>
/// <param name="Number">The order number shown to the user.</param>
/// <param name="ShipBy">The ship-by date, or <see langword="null"/> when there is none.</param>
/// <param name="ShopifyOrderReference">The Shopify order it was entered as, when linked.</param>
/// <param name="NeedsShopifyLink">Whether it was marked as entered in Shopify but has no saved link yet.</param>
/// <param name="Lines">Its lines.</param>
/// <param name="ETag">The stored order's version, for link and status changes.</param>
/// <param name="RetailerName">The retailer that placed the order, when known.</param>
public sealed record PlanOrder(
    string Key,
    Guid? OrderId,
    OrderChannel Channel,
    string Number,
    DateOnly? ShipBy,
    string? ShopifyOrderReference,
    bool NeedsShopifyLink,
    IReadOnlyList<PlanLine> Lines,
    string? ETag = null,
    string? RetailerName = null)
{
    /// <summary>Gets a value indicating whether the order is linked to a Shopify order.</summary>
    public bool IsLinkedToShopify => !string.IsNullOrWhiteSpace(ShopifyOrderReference);
}

/// <summary>Why a line's units could not be split into pull and make.</summary>
public enum AllocationState
{
    /// <summary>The line is split into pull and make.</summary>
    Allocated = 0,

    /// <summary>The variant's Shopify quantity is unknown.</summary>
    StockUnknown = 1,

    /// <summary>The order was marked as entered in Shopify but has no link to the Shopify order.</summary>
    NeedsShopifyLink = 3,

    /// <summary>The line is not matched to a catalog variant.</summary>
    Unmatched = 4,
}

/// <summary>A line's share of the finished stock.</summary>
/// <param name="Order">The order.</param>
/// <param name="Line">The line.</param>
/// <param name="State">Whether it could be split.</param>
/// <param name="Available">The variant's Shopify available quantity, shared by every line of the variant.</param>
/// <param name="Pull">The units to pull from stock, taken only from <paramref name="Available"/>.</param>
/// <param name="Make">The units to make.</param>
/// <param name="UnknownReason">The stock reason code when the quantity is unknown.</param>
public sealed record LineAllocation(
    PlanOrder Order,
    PlanLine Line,
    AllocationState State,
    int? Available,
    int Pull,
    int Make,
    string? UnknownReason)
{
    /// <summary>Gets the units that could not be split.</summary>
    public int Unresolved => State == AllocationState.Allocated ? 0 : Line.Quantity;
}

/// <summary>Every open order's share of the finished stock.</summary>
/// <param name="Lines">The allocated lines, in allocation order.</param>
/// <param name="Stock">The Shopify quantities the plan used.</param>
public sealed record AllocatedPlan(IReadOnlyList<LineAllocation> Lines, IReadOnlyDictionary<Guid, StockLookup> Stock);

/// <summary>
/// Allocates Shopify's available finished stock once across every open order, earliest ship-by date first. Pull comes only
/// from Shopify's available count, so the units pulled for a variant across all orders never exceed it; an order linked to a
/// Shopify order draws from it like any other order. Views and filters read this one allocation, so a single order always
/// shows its share of the full plan.
/// </summary>
public static class OrderAllocator
{
    /// <summary>Allocates the stock.</summary>
    /// <param name="orders">Every open order, regardless of what is displayed.</param>
    /// <param name="stock">The Shopify available quantity of each variant.</param>
    /// <returns>Each line's pull and make split, or why it has none.</returns>
    /// <exception cref="OverflowException">The quantities are too large to add up.</exception>
    public static AllocatedPlan Allocate(IReadOnlyList<PlanOrder> orders, IReadOnlyDictionary<Guid, StockLookup> stock)
    {
        ArgumentNullException.ThrowIfNull(orders);
        ArgumentNullException.ThrowIfNull(stock);
        _ = checked(orders.SelectMany(order => order.Lines).Sum(line => line.Quantity));
        var pool = new Dictionary<Guid, int>();
        List<LineAllocation> allocations = [];

        // Earliest ship-by first; a line with no date (a manual item) last. Channel, order number, order key and line
        // position break ties, so the same inputs always allocate the same way.
        foreach ((PlanOrder order, PlanLine line) in orders
            .SelectMany(order => order.Lines.Select(line => (Order: order, Line: line)))
            .OrderBy(item => item.Order.ShipBy is null)
            .ThenBy(item => item.Order.ShipBy)
            .ThenBy(item => item.Order.Channel)
            .ThenBy(item => item.Order.Number, StringComparer.Ordinal)
            .ThenBy(item => item.Order.Key, StringComparer.Ordinal)
            .ThenBy(item => item.Line.Position))
        {
            allocations.Add(AllocateLine(order, line, stock, pool));
        }

        return new AllocatedPlan(allocations, stock);
    }

    private static LineAllocation AllocateLine(PlanOrder order, PlanLine line, IReadOnlyDictionary<Guid, StockLookup> stock, Dictionary<Guid, int> pool)
    {
        if (line.VariantId is not Guid variantId)
        {
            return new LineAllocation(order, line, AllocationState.Unmatched, null, 0, 0, null);
        }

        StockLookup? lookup = stock.GetValueOrDefault(variantId);
        int? available = lookup?.Available;
        string? reason = lookup is null ? "ReadFailed" : lookup.UnknownReason;
        if (order.NeedsShopifyLink && !order.IsLinkedToShopify)
        {
            return new LineAllocation(order, line, AllocationState.NeedsShopifyLink, available, 0, 0, reason);
        }

        if (available is null)
        {
            return new LineAllocation(order, line, AllocationState.StockUnknown, null, 0, 0, reason);
        }

        int remaining = pool.TryGetValue(variantId, out int left) ? left : Math.Max(0, available.Value);
        int pull = Math.Min(line.Quantity, remaining);
        pool[variantId] = remaining - pull;
        return new LineAllocation(order, line, AllocationState.Allocated, available, pull, line.Quantity - pull, null);
    }
}
