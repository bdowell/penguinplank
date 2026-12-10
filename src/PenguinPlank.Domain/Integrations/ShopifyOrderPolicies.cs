using System.Globalization;
namespace PenguinPlank.Domain.Integrations;

/// <summary>Shopify's counts of one variant at the workshop's Shopify location; any count may be unknown.</summary>
/// <param name="Available">The available count, which leaves out units reserved for orders.</param>
/// <param name="Committed">The units reserved for unfulfilled orders.</param>
/// <param name="OnHand">The units Shopify counts on hand.</param>
public sealed record WorkshopStockCounts(int? Available, int? Committed, int? OnHand);

/// <summary>The unfulfilled units of one variant that one open Shopify order needs at the workshop.</summary>
/// <param name="OrderKey">The order the reservation is credited to: the Shopify order, or the Faire order it is linked to.</param>
/// <param name="VariantId">The catalog variant.</param>
/// <param name="Units">The unfulfilled units assigned to the workshop.</param>
/// <param name="ShipBy">The order's deadline, if it has one.</param>
/// <param name="OrderedAtUtc">When it was placed; older orders come first among equal deadlines.</param>
/// <param name="Tiebreak">A stable tiebreak, such as the order name.</param>
public sealed record ReservationDemand(string OrderKey, Guid VariantId, int Units, DateOnly? ShipBy, DateTimeOffset OrderedAtUtc, string Tiebreak);

/// <summary>How a variant's reserved units were allocated.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="OnHand">Shopify's on-hand count, if known.</param>
/// <param name="Committed">Shopify's committed count, if known.</param>
/// <param name="Available">Shopify's available count, if known.</param>
/// <param name="Supported">The reserved units that are physically on hand, or <see langword="null"/> when unknown.</param>
/// <param name="Demand">The unfulfilled units open Shopify orders need at the workshop.</param>
/// <param name="Notes">Why fewer reserved units were allocated than orders need, or what is uncertain.</param>
public sealed record VariantReservation(Guid VariantId, int? OnHand, int? Committed, int? Available, int? Supported, int Demand, IReadOnlyList<string> Notes);

/// <summary>The reserved units credited to each order, and the explanation per variant.</summary>
/// <param name="Units">Reserved units per order key and variant; absent means none.</param>
/// <param name="Variants">The explanation per variant.</param>
public sealed record ReservationPlan(IReadOnlyDictionary<(string OrderKey, Guid VariantId), int> Units, IReadOnlyDictionary<Guid, VariantReservation> Variants);

/// <summary>
/// Allocates the units Shopify reserves for its open orders at the workshop, counting only reserved units that are
/// physically on hand. Shopify's available count already leaves reserved units out, so these units are never also in the
/// pool that Faire and Etsy orders draw from, and no physical unit is allocated twice.
/// </summary>
/// <remarks>
/// Shopify reports reservations per location and variant, not per order. The policy therefore assumes every open order
/// whose remaining work is assigned to the workshop holds a reservation for its unfulfilled units, and gives the physically
/// supported reserved units to those orders by deadline, then age. When orders need more than Shopify reserves, or Shopify
/// reserves more than is on hand, the later orders get fewer reserved units and the shortfall is explained.
/// </remarks>
public static class ShopifyReservationPolicy
{
    /// <summary>
    /// Gets the reserved units on hand: Shopify's committed count, but never more than the on-hand units left after the
    /// available units. That is the committed count while available is zero or more, and the on-hand count when oversold.
    /// </summary>
    /// <param name="counts">The variant's counts.</param>
    /// <returns>The supported reserved units, or <see langword="null"/> when a count is unknown.</returns>
    public static int? Supported(WorkshopStockCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        if (counts.Committed is not int committed || counts.OnHand is not int onHand || counts.Available is not int available)
        {
            return null;
        }

        return Math.Max(0, Math.Min(committed, onHand - Math.Max(0, available)));
    }

    /// <summary>Allocates the supported reserved units of each variant to the open Shopify orders that need them.</summary>
    /// <param name="stock">The workshop counts per variant.</param>
    /// <param name="demands">Every open Shopify order's unfulfilled units at the workshop, including orders not planned here.</param>
    /// <returns>The reserved units per order and variant, and the explanation per variant.</returns>
    public static ReservationPlan Allocate(IReadOnlyDictionary<Guid, WorkshopStockCounts> stock, IEnumerable<ReservationDemand> demands)
    {
        ArgumentNullException.ThrowIfNull(stock);
        ArgumentNullException.ThrowIfNull(demands);
        var units = new Dictionary<(string, Guid), int>();
        var variants = new Dictionary<Guid, VariantReservation>();
        foreach (IGrouping<Guid, ReservationDemand> group in demands.Where(demand => demand.Units > 0).GroupBy(demand => demand.VariantId))
        {
            WorkshopStockCounts counts = stock.GetValueOrDefault(group.Key) ?? new WorkshopStockCounts(null, null, null);
            int demand = (int)Math.Min(int.MaxValue, group.Sum(item => (long)item.Units));
            int? supported = Supported(counts);
            var notes = new List<string>();
            if (supported is not int left)
            {
                notes.Add("Shopify's reserved and on-hand counts for this product are not synced, so no reserved stock is counted. Refresh Shopify.");
                variants[group.Key] = new VariantReservation(group.Key, counts.OnHand, counts.Committed, counts.Available, null, demand, notes);
                continue;
            }

            int committed = counts.Committed ?? 0;
            if (supported < committed)
            {
                notes.Add(Text($"Shopify reserves {committed} but only {supported} are on hand; the rest cannot be pulled."));
            }

            if (demand > supported)
            {
                notes.Add(Text($"Open Shopify orders here need {demand} but {supported} reserved {(supported == 1 ? "unit is" : "units are")} on hand; they go to the earliest orders first."));
            }
            else if (committed > demand)
            {
                notes.Add(Text($"{committed - demand} reserved {(committed - demand == 1 ? "unit belongs" : "units belong")} to orders not read here, such as draft orders, and stay unavailable."));
            }

            foreach (ReservationDemand item in group
                .OrderBy(item => item.ShipBy is null)
                .ThenBy(item => item.ShipBy)
                .ThenBy(item => item.OrderedAtUtc)
                .ThenBy(item => item.Tiebreak, StringComparer.Ordinal)
                .ThenBy(item => item.OrderKey, StringComparer.Ordinal))
            {
                int given = Math.Min(item.Units, left);
                left -= given;
                if (given > 0)
                {
                    units[(item.OrderKey, item.VariantId)] = units.GetValueOrDefault((item.OrderKey, item.VariantId)) + given;
                }
            }

            variants[group.Key] = new VariantReservation(group.Key, counts.OnHand, counts.Committed, counts.Available, supported, demand, notes);
        }

        return new ReservationPlan(units, variants);
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Decides what about an open Shopify order needs the owner's review.</summary>
public static class ShopifyOrderReviewPolicy
{
    private static readonly string[] s_pendingPayment = ["PENDING", "AUTHORIZED", "PARTIALLY_PAID", "EXPIRED"];

    /// <summary>Gets whether Shopify reports the order's payment as not yet complete.</summary>
    /// <param name="financialStatus">Shopify's payment status.</param>
    /// <returns>Whether payment needs review.</returns>
    public static bool IsPaymentPending(string? financialStatus) =>
        financialStatus is not null && s_pendingPayment.Contains(financialStatus, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Finds the Faire order an unlinked Shopify order may duplicate: one whose number is the Shopify order's name, or, when
    /// its tags or sales channel mention Faire, a Faire order with no Shopify link yet.
    /// </summary>
    /// <param name="name">The Shopify order name.</param>
    /// <param name="tags">Its tags.</param>
    /// <param name="sourceName">Its sales channel or app.</param>
    /// <param name="faireOrderNumbers">The imported Faire order numbers.</param>
    /// <returns>Whether it looks like a Faire order, and the matching Faire order number when one is found.</returns>
    public static (bool Suspected, string? FaireOrderNumber) FindFaireDuplicate(string name, string? tags, string? sourceName, IReadOnlyCollection<string> faireOrderNumbers)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(faireOrderNumbers);
        string bare = name.Trim().TrimStart('#');
        string? byName = faireOrderNumbers.FirstOrDefault(number => string.Equals(number.Trim().TrimStart('#'), bare, StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
        {
            return (true, byName);
        }

        bool mentionsFaire = (tags ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Any(tag => tag.Contains("faire", StringComparison.OrdinalIgnoreCase))
            || (sourceName?.Contains("faire", StringComparison.OrdinalIgnoreCase) ?? false);
        return (mentionsFaire, null);
    }

    /// <summary>Describes how Shopify changes affect batches already made for the order.</summary>
    /// <param name="closure">Whether the order is still open.</param>
    /// <param name="remainingByVariant">Its unfulfilled units at the workshop per variant.</param>
    /// <param name="inProductionByVariant">Units in open batches made for the order, per variant.</param>
    /// <returns>One message per affected product, empty when nothing needs review.</returns>
    public static IReadOnlyList<(Guid VariantId, string Message)> ProductionImpact(
        ShopifyOrderClosure closure, IReadOnlyDictionary<Guid, int> remainingByVariant, IReadOnlyDictionary<Guid, int> inProductionByVariant)
    {
        ArgumentNullException.ThrowIfNull(remainingByVariant);
        ArgumentNullException.ThrowIfNull(inProductionByVariant);
        var messages = new List<(Guid, string)>();
        foreach ((Guid variantId, int inProduction) in inProductionByVariant.Where(item => item.Value > 0))
        {
            int remaining = closure == ShopifyOrderClosure.Open ? remainingByVariant.GetValueOrDefault(variantId) : 0;
            if (closure == ShopifyOrderClosure.Cancelled)
            {
                messages.Add((variantId, string.Create(CultureInfo.InvariantCulture, $"Cancelled in Shopify, but {inProduction} {(inProduction == 1 ? "unit is" : "units are")} in production for it.")));
            }
            else if (remaining < inProduction && closure == ShopifyOrderClosure.Open)
            {
                messages.Add((variantId, string.Create(CultureInfo.InvariantCulture, $"Shopify now needs {remaining}, but {inProduction} {(inProduction == 1 ? "unit is" : "units are")} in production for it.")));
            }
        }

        return messages;
    }
}
