using PenguinPlank.Contracts.Fulfillment;
namespace PenguinPlank.Web.Fulfillment;

/// <summary>Turns the server's commitment read into the allocator's <see cref="ShopifyCommitments"/>.</summary>
public static class ShopifyCommitmentMap
{
    /// <summary>The problem shown when the commitment and the available count come from different Shopify syncs.</summary>
    public const string SnapshotMismatch = "Inventory changed while the plan was read. Refresh inventory to count this order's committed stock.";

    /// <summary>
    /// Builds the commitments. A verified order's units count toward it, but only when every counted variant was checked
    /// against the same Shopify sync as the available count the plan uses; otherwise the order is unknown, so committed
    /// and available units from different snapshots are never added together.
    /// </summary>
    /// <param name="orders">The commitments the server read, one per linked Faire order.</param>
    /// <param name="stock">The Shopify available counts the plan allocates.</param>
    /// <returns>The commitments keyed by plan order key.</returns>
    public static ShopifyCommitments Build(IEnumerable<ShopifyOrderCommitmentResponse> orders, IReadOnlyDictionary<Guid, StockLookup> stock)
    {
        ArgumentNullException.ThrowIfNull(orders);
        ArgumentNullException.ThrowIfNull(stock);
        var verified = new HashSet<string>(StringComparer.Ordinal);
        var units = new Dictionary<(string, Guid), int>();
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ShopifyOrderCommitmentResponse order in orders)
        {
            string key = OrderSources.FaireKey(order.FaireOrderId);
            if (!order.IsVerified)
            {
                if (!string.IsNullOrWhiteSpace(order.Detail))
                {
                    problems[key] = order.Detail;
                }

                continue;
            }

            ShopifyCommittedUnitsResponse[] counted = [.. order.Units.Where(unit => unit.Quantity > 0)];
            if (counted.Any(unit => !SameSnapshot(unit, stock)))
            {
                problems[key] = SnapshotMismatch;
                continue;
            }

            verified.Add(key);
            foreach (ShopifyCommittedUnitsResponse unit in counted)
            {
                units[(key, unit.VariantId)] = checked(units.GetValueOrDefault((key, unit.VariantId)) + unit.Quantity);
            }
        }

        return new ShopifyCommitments(verified, units, problems);
    }

    /// <summary>Builds commitments that are unknown for every order, with one reason.</summary>
    /// <param name="orderKeys">The linked orders.</param>
    /// <param name="problem">Why none could be read.</param>
    /// <returns>The commitments.</returns>
    public static ShopifyCommitments Unknown(IEnumerable<string> orderKeys, string problem)
    {
        ArgumentNullException.ThrowIfNull(orderKeys);
        return new ShopifyCommitments(
            new HashSet<string>(),
            new Dictionary<(string, Guid), int>(),
            orderKeys.Distinct(StringComparer.Ordinal).ToDictionary(key => key, _ => problem, StringComparer.Ordinal));
    }

    private static bool SameSnapshot(ShopifyCommittedUnitsResponse unit, IReadOnlyDictionary<Guid, StockLookup> stock) =>
        unit.CountedFromSyncAtUtc is DateTimeOffset counted
        && stock.TryGetValue(unit.VariantId, out StockLookup? lookup)
        && lookup.SyncedAtUtc == counted;
}
