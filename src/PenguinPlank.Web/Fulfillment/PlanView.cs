namespace PenguinPlank.Web.Fulfillment;

/// <summary>The display filters of the combined view. They never change the allocation.</summary>
/// <param name="Channels">The channels to show; empty shows every channel.</param>
/// <param name="ShipByOnOrBefore">Shows only orders that ship by this date; null shows every date. Undated items always show.</param>
/// <param name="ShipOnOrAfter">Shows only orders that ship on or after this date; null shows every date. Undated items always show.</param>
public sealed record PlanFilter(IReadOnlySet<OrderChannel> Channels, DateOnly? ShipByOnOrBefore, DateOnly? ShipOnOrAfter = null)
{
    /// <summary>Gets the filter that shows everything.</summary>
    public static PlanFilter None { get; } = new(new HashSet<OrderChannel>(), null);

    /// <summary>Gets a value indicating whether the filter hides anything.</summary>
    public bool IsActive => Channels.Count > 0 || ShipByOnOrBefore is not null || ShipOnOrAfter is not null;

    /// <summary>Checks whether an order is shown.</summary>
    /// <param name="order">The order.</param>
    /// <returns>Whether it passes the filter.</returns>
    public bool Shows(PlanOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return (Channels.Count == 0 || Channels.Contains(order.Channel))
            && (ShipByOnOrBefore is not DateOnly limit || order.ShipBy is not DateOnly shipBy || shipBy <= limit)
            && (ShipOnOrAfter is not DateOnly from || order.ShipBy is not DateOnly shipDate || shipDate >= from);
    }
}

/// <summary>The headline counts of a view.</summary>
/// <param name="Ordered">The units ordered.</param>
/// <param name="Pull">The units ready to pull from finished stock.</param>
/// <param name="Make">The units still to make.</param>
/// <param name="StockUnknown">Units whose Shopify quantity is unknown.</param>
/// <param name="NeedsShopifyLink">Units on orders marked as entered in Shopify without a link.</param>
/// <param name="Unmatched">Units not matched to a catalog variant.</param>
/// <param name="MatchCheck">Units to make whose matched SKU differs from the source SKU and is not confirmed.</param>
/// <param name="Reserved">The units ready to pull from stock Shopify reserves for the orders, counted apart from <paramref name="Pull"/>.</param>
public sealed record PlanSummary(int Ordered, int Pull, int Make, int StockUnknown, int NeedsShopifyLink, int Unmatched, int MatchCheck, int Reserved = 0)
{
    /// <summary>Gets every unit that is neither pull nor make.</summary>
    public int Unresolved => StockUnknown + NeedsShopifyLink + Unmatched;
}

/// <summary>One product variant in a view, with the order lines behind it.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="Title">The product name and wood.</param>
/// <param name="VariantName">The variant's own name.</param>
/// <param name="Sku">The variant's SKU.</param>
/// <param name="Ordered">The units ordered.</param>
/// <param name="Pull">The units to pull.</param>
/// <param name="Make">The units to make.</param>
/// <param name="Unresolved">The units that could not be split.</param>
/// <param name="ShipBy">The earliest ship-by date of its lines.</param>
/// <param name="Available">The variant's Shopify available quantity, or <see langword="null"/> when unknown.</param>
/// <param name="Lines">The order lines, in allocation order.</param>
/// <param name="Reserved">The units to pull from stock Shopify reserves for the orders.</param>
public sealed record PlanVariantGroup(
    Guid VariantId,
    string Title,
    string? VariantName,
    string? Sku,
    int Ordered,
    int Pull,
    int Make,
    int Unresolved,
    DateOnly? ShipBy,
    int? Available,
    IReadOnlyList<LineAllocation> Lines,
    int Reserved = 0)
{
    /// <summary>Gets a value indicating whether a line's source SKU differs from the matched SKU.</summary>
    public bool HasSkuDifference => Lines.Any(line => line.Line.SkuDiffers);
}

/// <summary>A product to make and the units the lumber estimate covers.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="Title">Its name.</param>
/// <param name="Quantity">The confirmed units to make.</param>
public sealed record MakeItem(Guid VariantId, string Title, int Quantity);

/// <summary>A view of the plan: the combined open orders or one order.</summary>
/// <param name="Orders">The orders shown.</param>
/// <param name="Summary">The headline counts.</param>
/// <param name="Groups">The products, most to make first.</param>
/// <param name="Unmatched">Lines that need a catalog match.</param>
/// <param name="LumberItems">The confirmed make quantities the lumber list covers.</param>
public sealed record PlanViewModel(
    IReadOnlyList<PlanOrder> Orders,
    PlanSummary Summary,
    IReadOnlyList<PlanVariantGroup> Groups,
    IReadOnlyList<LineAllocation> Unmatched,
    IReadOnlyList<MakeItem> LumberItems)
{
    /// <summary>Gets the shown Shopify orders that have no deadline, oldest first. They plan after every dated order.</summary>
    public IReadOnlyList<PlanOrder> NeedsDeadline =>
        [.. Orders.Where(order => order.Shopify is { NeedsDeadline: true }).OrderBy(order => order.OrderedAtUtc ?? DateTimeOffset.MaxValue).ThenBy(order => order.Number, StringComparer.Ordinal)];
}

/// <summary>Builds a view from the one allocation of every open order.</summary>
public static class PlanViewBuilder
{
    /// <summary>Builds the view.</summary>
    /// <param name="plan">The allocation of every open order.</param>
    /// <param name="orderKey">The single order to show, or <see langword="null"/> for the combined view.</param>
    /// <param name="filter">The display filter; ignored for a single order.</param>
    /// <returns>The view.</returns>
    public static PlanViewModel Build(AllocatedPlan plan, string? orderKey, PlanFilter filter)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(filter);
        List<LineAllocation> lines =
        [
            .. plan.Lines.Where(line => orderKey is null
                ? filter.Shows(line.Order)
                : string.Equals(line.Order.Key, orderKey, StringComparison.Ordinal)),
        ];
        PlanOrder[] orders = [.. lines.Select(line => line.Order).Distinct().OrderBy(order => order.ShipBy is null).ThenBy(order => order.ShipBy).ThenBy(order => order.Number, StringComparer.Ordinal)];
        var summary = new PlanSummary(
            lines.Sum(line => line.Line.Quantity),
            lines.Sum(line => line.Pull),
            lines.Sum(line => line.Make),
            UnitsIn(lines, AllocationState.StockUnknown),
            UnitsIn(lines, AllocationState.NeedsShopifyLink),
            UnitsIn(lines, AllocationState.Unmatched),
            lines.Where(line => line.Line.MatchNeedsCheck).Sum(line => line.Make),
            lines.Sum(line => line.Reserved));
        PlanVariantGroup[] groups =
        [
            .. lines.Where(line => line.Line.VariantId is not null)
                // The Where above keeps only lines with a variant.
                .GroupBy(line => line.Line.VariantId!.Value)
                .Select(group => new PlanVariantGroup(
                    group.Key,
                    group.Select(line => line.Line.Title).FirstOrDefault(title => !string.IsNullOrWhiteSpace(title)) ?? group.First().Line.Description,
                    group.Select(line => line.Line.VariantName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)),
                    group.Select(line => line.Line.MatchedSku).FirstOrDefault(sku => !string.IsNullOrWhiteSpace(sku)),
                    group.Sum(line => line.Line.Quantity),
                    group.Sum(line => line.Pull),
                    group.Sum(line => line.Make),
                    group.Sum(line => line.Unresolved),
                    group.Select(line => line.Order.ShipBy).Where(date => date is not null).Min(),
                    group.First().Available,
                    [.. group],
                    group.Sum(line => line.Reserved)))
                .OrderByDescending(group => group.Make)
                .ThenByDescending(group => group.Unresolved)
                .ThenBy(group => group.ShipBy is null)
                .ThenBy(group => group.ShipBy)
                .ThenBy(group => group.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(group => group.VariantId),
        ];
        MakeItem[] lumber =
        [
            .. lines.Where(line => line.State == AllocationState.Allocated && line.Make > 0 && !line.Line.MatchNeedsCheck)
                // The Where above keeps only lines with a variant.
                .GroupBy(line => line.Line.VariantId!.Value)
                .Select(group => new MakeItem(group.Key, group.First().Line.Title, group.Sum(line => line.Make))),
        ];
        return new PlanViewModel(orders, summary, groups, [.. lines.Where(line => line.State == AllocationState.Unmatched)], lumber);
    }

    private static int UnitsIn(IEnumerable<LineAllocation> lines, AllocationState state) =>
        lines.Where(line => line.State == state).Sum(line => line.Line.Quantity);
}
