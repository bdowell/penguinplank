namespace PenguinPlank.Web.Fulfillment;

/// <summary>One quantity someone wants shipped: a line from a Faire order or a manually added item.</summary>
/// <param name="OrderLabel">The order number, or a label such as "Manual" for hand-entered items.</param>
/// <param name="VariantId">The matched catalog variant, or <see langword="null"/> when the line is not matched.</param>
/// <param name="VariantLabel">The catalog name of the matched variant, when matched.</param>
/// <param name="Sku">The SKU printed on the line or the matched variant, when known.</param>
/// <param name="Description">The line description from the packing slip.</param>
/// <param name="Quantity">The units ordered.</param>
public sealed record DemandLine(string OrderLabel, Guid? VariantId, string? VariantLabel, string? Sku, string Description, int Quantity);

/// <summary>Whether a variant's finished-goods quantity could be verified.</summary>
public enum StockState
{
    /// <summary>The quantity came from the synced inventory, including a verified zero.</summary>
    Verified,

    /// <summary>The quantity is missing or unavailable, so the pull and make split cannot be decided.</summary>
    Unknown,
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

/// <summary>One variant's total demand against its stock. Partly covered variants stay on one row.</summary>
/// <param name="VariantId">The matched variant.</param>
/// <param name="Label">The catalog name.</param>
/// <param name="Sku">The SKU, when known.</param>
/// <param name="Ordered">The units ordered across the selected orders.</param>
/// <param name="State">Whether the stock is verified.</param>
/// <param name="Available">The verified available quantity, or <see langword="null"/> when unknown.</param>
/// <param name="Pull">The units to pull from stock, or <see langword="null"/> when the stock is unknown.</param>
/// <param name="Make">The units to make, or <see langword="null"/> when the stock is unknown.</param>
public sealed record PlanRow(Guid VariantId, string Label, string? Sku, int Ordered, StockState State, int? Available, int? Pull, int? Make);

/// <summary>An order line that is not matched to a catalog variant, so its demand cannot be reconciled.</summary>
/// <param name="OrderLabel">The order it belongs to.</param>
/// <param name="Description">The line description.</param>
/// <param name="Sku">The SKU printed on the line.</param>
/// <param name="Quantity">The units ordered.</param>
public sealed record UnmatchedLine(string OrderLabel, string Description, string? Sku, int Quantity);

/// <summary>The reconciled plan for the selected orders.</summary>
public sealed record FulfillmentPlan
{
    /// <summary>Gets the variant rows, shortages first.</summary>
    public required IReadOnlyList<PlanRow> Rows { get; init; }

    /// <summary>Gets the lines that are not matched to a variant.</summary>
    public required IReadOnlyList<UnmatchedLine> Unmatched { get; init; }

    /// <summary>Gets every unit ordered, including units that cannot be reconciled.</summary>
    public int OrderedUnits => Rows.Sum(row => row.Ordered) + Unmatched.Sum(line => line.Quantity);

    /// <summary>Gets the units covered by verified stock.</summary>
    public int PullUnits => Rows.Sum(row => row.Pull ?? 0);

    /// <summary>Gets the units that verified stock cannot cover.</summary>
    public int MakeUnits => Rows.Sum(row => row.Make ?? 0);

    /// <summary>Gets the units whose split is undecided: unmatched lines and variants with unknown stock.</summary>
    public int UnresolvedUnits => Unmatched.Sum(line => line.Quantity) + Rows.Where(row => row.State == StockState.Unknown).Sum(row => row.Ordered);

    /// <summary>Gets the number of variants whose stock is unknown.</summary>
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

/// <summary>Builds the fulfillment plan from demand and verified stock. Pure: no I/O, clock or UI state.</summary>
public static class FulfillmentPlanner
{
    /// <summary>
    /// Sums demand by variant across all lines, then compares each total with its stock. For a verified quantity,
    /// Pull = min(ordered, max(0, available)) and Make = ordered - Pull. A variant without a verified quantity gets neither.
    /// </summary>
    /// <param name="demand">Every selected order line and manual item.</param>
    /// <param name="stock">The verified quantity by variant. A missing key or a <see langword="null"/> value means unknown.</param>
    /// <returns>The plan, shortages first and then by name.</returns>
    /// <exception cref="OverflowException">Thrown when a total does not fit in an integer.</exception>
    public static FulfillmentPlan Build(IEnumerable<DemandLine> demand, IReadOnlyDictionary<Guid, int?> stock)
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
            int ordered = checked(group.Sum(line => line.Quantity));
            DemandLine first = group.First();
            string label = group.Select(line => line.VariantLabel).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? first.Description;
            string? sku = group.Select(line => line.Sku).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            int? available = stock.GetValueOrDefault(group.Key);
            if (available is null)
            {
                rows.Add(new PlanRow(group.Key, label, sku, ordered, StockState.Unknown, null, null, null));
                continue;
            }

            int pull = Math.Min(ordered, Math.Max(0, available.Value));
            rows.Add(new PlanRow(group.Key, label, sku, ordered, StockState.Verified, available.Value, pull, ordered - pull));
        }

        return new FulfillmentPlan
        {
            Rows =
            [
                .. rows
                    .OrderByDescending(row => row.Make ?? 0)
                    .ThenByDescending(row => row.State == StockState.Unknown)
                    .ThenBy(row => row.Label, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(row => row.VariantId),
            ],
            Unmatched = unmatched,
        };
    }
}
