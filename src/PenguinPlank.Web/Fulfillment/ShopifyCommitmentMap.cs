using PenguinPlank.Contracts.Fulfillment;
namespace PenguinPlank.Web.Fulfillment;

/// <summary>Turns the server's commitment read into the allocator's <see cref="ShopifyCommitments"/>.</summary>
public static class ShopifyCommitmentMap
{
    /// <summary>Builds the commitments. A verified order's units count toward it; an unverified order keeps its reason.</summary>
    /// <param name="orders">The commitments the server read, one per linked Faire order.</param>
    /// <returns>The commitments keyed by plan order key.</returns>
    public static ShopifyCommitments Build(IEnumerable<ShopifyOrderCommitmentResponse> orders)
    {
        ArgumentNullException.ThrowIfNull(orders);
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

            verified.Add(key);
            foreach (ShopifyCommittedUnitsResponse unit in order.Units)
            {
                if (unit.Quantity > 0)
                {
                    units[(key, unit.VariantId)] = checked(units.GetValueOrDefault((key, unit.VariantId)) + unit.Quantity);
                }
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
}
