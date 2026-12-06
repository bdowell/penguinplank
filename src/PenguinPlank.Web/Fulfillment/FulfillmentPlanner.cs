namespace PenguinPlank.Web.Fulfillment;

/// <summary>One quantity someone wants shipped: a line from a Faire order or a manually added item.</summary>
/// <param name="OrderLabel">The order number, or a label such as "Manual" for hand-entered items.</param>
/// <param name="ShipDate">The order's ship-by date, or <see langword="null"/> for a manual item. Earlier dates are served first.</param>
/// <param name="Position">The line's position within its order, which settles ties between lines on the same date.</param>
/// <param name="VariantId">The matched catalog variant, or <see langword="null"/> when the line is not matched.</param>
/// <param name="VariantLabel">The catalog name of the matched variant, when matched.</param>
/// <param name="Sku">The SKU printed on the line or the matched variant, when known.</param>
/// <param name="Description">The line description from the packing slip.</param>
/// <param name="Quantity">The units ordered.</param>
/// <param name="AlreadyInShopify">
/// Whether the user flagged the order as already entered in Shopify. Shopify's available quantity then already excludes it,
/// so the line cannot be planned until it is reconciled against the Shopify order.
/// </param>
public sealed record DemandLine(
    string OrderLabel,
    DateOnly? ShipDate,
    int Position,
    Guid? VariantId,
    string? VariantLabel,
    string? Sku,
    string Description,
    int Quantity,
    bool AlreadyInShopify = false);

/// <summary>What is known about a variant's Shopify quantity.</summary>
/// <param name="Available">The quantity Shopify reported, or <see langword="null"/> when it cannot be verified.</param>
/// <param name="UnknownReason">The reason code when the quantity is unknown.</param>
/// <param name="SyncedAtUtc">When Shopify reported the quantity.</param>
public sealed record StockLookup(int? Available, string? UnknownReason, DateTimeOffset? SyncedAtUtc);

/// <summary>Whether a line's pull and make split could be decided.</summary>
public enum StockState
{
    /// <summary>The quantity came from Shopify, including a verified zero.</summary>
    Verified,

    /// <summary>The quantity is missing or unavailable, so the split cannot be decided.</summary>
    Unknown,

    /// <summary>The order is flagged as already in Shopify, so its stock must be reconciled against the Shopify order first.</summary>
    NeedsReconcile,
}

/// <summary>The row filters of the fulfillment table.</summary>
public enum PlanFilter
{
    /// <summary>Every row.</summary>
    All,

    /// <summary>Rows with something to make, including partly covered rows.</summary>
    ToMake,

    /// <summary>Rows with something to pull, including partly covered rows.</summary>
    ReadyToPull,
}

/// <summary>One matched order line against the stock allocated to it.</summary>
/// <param name="VariantId">The matched variant.</param>
/// <param name="Label">The catalog name.</param>
/// <param name="Sku">The SKU, when known.</param>
/// <param name="OrderLabel">The order the line belongs to.</param>
/// <param name="ShipDate">The order's ship-by date.</param>
/// <param name="Ordered">The units ordered on this line.</param>
/// <param name="State">Whether the split could be decided.</param>
/// <param name="Available">The variant's Shopify quantity, shared by every line of the variant, or <see langword="null"/> when unknown.</param>
/// <param name="Pull">The units to pull from stock, or <see langword="null"/> when undecided.</param>
/// <param name="Make">The units to make, or <see langword="null"/> when undecided.</param>
/// <param name="UnknownReason">The reason code when the quantity is unknown.</param>
/// <param name="Position">The line's position in its order, so two lines of one variant in one order stay distinct.</param>
public sealed record PlanRow(
    Guid VariantId,
    string Label,
    string? Sku,
    string OrderLabel,
    DateOnly? ShipDate,
    int Ordered,
    StockState State,
    int? Available,
    int? Pull,
    int? Make,
    string? UnknownReason,
    int Position = 0);

/// <summary>An order line that is not matched to a catalog variant, so its demand cannot be reconciled.</summary>
/// <param name="OrderLabel">The order it belongs to.</param>
/// <param name="Description">The line description.</param>
/// <param name="Sku">The SKU printed on the line.</param>
/// <param name="Quantity">The units ordered.</param>
public sealed record UnmatchedLine(string OrderLabel, string Description, string? Sku, int Quantity);

/// <summary>The reconciled plan for the selected orders.</summary>
public sealed record FulfillmentPlan
{
    /// <summary>Gets the matched lines, shortages first.</summary>
    public required IReadOnlyList<PlanRow> Rows { get; init; }

    /// <summary>Gets the lines that are not matched to a variant.</summary>
    public required IReadOnlyList<UnmatchedLine> Unmatched { get; init; }

    /// <summary>Gets every unit ordered, including units that cannot be reconciled.</summary>
    public int OrderedUnits => Rows.Sum(row => row.Ordered) + Unmatched.Sum(line => line.Quantity);

    /// <summary>Gets the units covered by verified stock.</summary>
    public int PullUnits => Rows.Sum(row => row.Pull ?? 0);

    /// <summary>Gets the units that verified stock cannot cover.</summary>
    public int MakeUnits => Rows.Sum(row => row.Make ?? 0);

    /// <summary>Gets the units waiting on a stock check or on reconciling against a Shopify order.</summary>
    public int StockUnresolvedUnits => Rows.Where(row => row.State != StockState.Verified).Sum(row => row.Ordered);

    /// <summary>Gets the units whose split is undecided: unmatched lines, unknown stock and flagged orders.</summary>
    public int UnresolvedUnits => Unmatched.Sum(line => line.Quantity) + StockUnresolvedUnits;

    /// <summary>Gets the number of lines with unknown stock.</summary>
    public int UnknownStockRows => Rows.Count(row => row.State == StockState.Unknown);

    /// <summary>Gets a value indicating whether every unit is reconciled.</summary>
    public bool IsComplete => UnresolvedUnits == 0;

    /// <summary>Applies a table filter. A partly covered row appears under both To make and Ready to pull.</summary>
    /// <param name="filter">The filter.</param>
    /// <returns>The matching rows in their current order.</returns>
    public IReadOnlyList<PlanRow> Filter(PlanFilter filter) => filter switch
    {
        PlanFilter.ToMake => [.. Rows.Where(row => row.Make > 0)],
        PlanFilter.ReadyToPull => [.. Rows.Where(row => row.Pull > 0)],
        _ => Rows,
    };
}

/// <summary>Builds the fulfillment plan from demand and Shopify stock. Pure: no I/O, clock or UI state.</summary>
public static class FulfillmentPlanner
{
    /// <summary>
    /// Allocates each variant's Shopify quantity to its lines in ship-by order, so a unit is counted once. For a verified
    /// quantity, a line's Pull = min(ordered, stock still unallocated) and Make = ordered - Pull. A variant without a verified
    /// quantity gets neither. A line from an order flagged as already in Shopify gets neither, and takes no stock, because
    /// Shopify's quantity already excludes it.
    /// </summary>
    /// <param name="demand">Every selected order line and manual item.</param>
    /// <param name="stock">The Shopify quantity by variant. A missing key means the quantity could not be read.</param>
    /// <returns>The plan, shortages first and then by ship date.</returns>
    /// <exception cref="OverflowException">Thrown when a total does not fit in an integer.</exception>
    public static FulfillmentPlan Build(IEnumerable<DemandLine> demand, IReadOnlyDictionary<Guid, StockLookup> stock)
    {
        ArgumentNullException.ThrowIfNull(demand);
        ArgumentNullException.ThrowIfNull(stock);
        List<DemandLine> lines = [.. demand.Where(line => line.Quantity > 0)];
        List<UnmatchedLine> unmatched =
        [
            .. lines.Where(line => line.VariantId is null)
                .Select(line => new UnmatchedLine(line.OrderLabel, line.Description, line.Sku, line.Quantity)),
        ];
        List<PlanRow> rows = [];
        foreach (IGrouping<Guid, DemandLine> group in lines.Where(line => line.VariantId is not null).GroupBy(line => line.VariantId!.Value))
        {
            StockLookup? lookup = stock.GetValueOrDefault(group.Key);
            int? available = lookup?.Available;
            string? reason = lookup is null ? "ReadFailed" : lookup.UnknownReason;
            string label = group.Select(line => line.VariantLabel).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? group.First().Description;
            string? sku = group.Select(line => line.Sku).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            int remaining = Math.Max(0, available ?? 0);
            _ = checked(group.Sum(line => line.Quantity));

            // Earlier ship dates are served first; lines without a date (manual items) come last.
            foreach (DemandLine line in group
                .OrderBy(line => line.ShipDate is null)
                .ThenBy(line => line.ShipDate)
                .ThenBy(line => line.OrderLabel, StringComparer.Ordinal)
                .ThenBy(line => line.Position))
            {
                if (line.AlreadyInShopify)
                {
                    rows.Add(new PlanRow(group.Key, label, LineSku(line, sku), line.OrderLabel, line.ShipDate, line.Quantity, StockState.NeedsReconcile, available, null, null, reason, line.Position));
                    continue;
                }

                if (available is null)
                {
                    rows.Add(new PlanRow(group.Key, label, LineSku(line, sku), line.OrderLabel, line.ShipDate, line.Quantity, StockState.Unknown, null, null, null, reason, line.Position));
                    continue;
                }

                int pull = Math.Min(line.Quantity, remaining);
                remaining -= pull;
                rows.Add(new PlanRow(group.Key, label, LineSku(line, sku), line.OrderLabel, line.ShipDate, line.Quantity, StockState.Verified, available, pull, line.Quantity - pull, null, line.Position));
            }
        }

        return new FulfillmentPlan
        {
            Rows =
            [
                .. rows
                    .OrderByDescending(row => row.Make ?? 0)
                    .ThenByDescending(row => row.State != StockState.Verified)
                    .ThenBy(row => row.ShipDate is null)
                    .ThenBy(row => row.ShipDate)
                    .ThenBy(row => row.Label, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(row => row.OrderLabel, StringComparer.Ordinal)
                    .ThenBy(row => row.VariantId)
                    .ThenBy(row => row.Position),
            ],
            Unmatched = unmatched,
        };
    }

    // Each row shows the SKU printed on its own order line, so two lines matched to one variant can be told apart.
    private static string? LineSku(DemandLine line, string? variantSku) =>
        string.IsNullOrWhiteSpace(line.Sku) ? variantSku : line.Sku;
}
