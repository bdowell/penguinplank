using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;
namespace PenguinPlank.Application.Fulfillment;

/// <summary>One line of a Shopify order as Shopify reports it.</summary>
/// <param name="ShopifyVariantId">The Shopify variant global id, or <see langword="null"/> for a custom item.</param>
/// <param name="UnfulfilledQuantity">The units not yet fulfilled.</param>
/// <param name="CurrentQuantity">The units ordered, excluding refunded and removed units.</param>
public sealed record ShopifyOrderLineRead(string? ShopifyVariantId, int UnfulfilledQuantity, int CurrentQuantity);

/// <summary>A Shopify order found by its name or id.</summary>
/// <param name="Id">The Shopify order global id.</param>
/// <param name="Name">The order name, for example "#1042".</param>
/// <param name="IsCancelled">Whether the order was cancelled, which releases its committed stock.</param>
/// <param name="UpdatedAtUtc">When Shopify last changed the order.</param>
/// <param name="Lines">Its line items.</param>
public sealed record ShopifyOrderRead(string Id, string Name, bool IsCancelled, DateTimeOffset UpdatedAtUtc, IReadOnlyList<ShopifyOrderLineRead> Lines);

/// <summary>Reads Shopify orders. It never changes them.</summary>
public interface IShopifyOrderReader
{
    /// <summary>Finds the orders that may match a reference: an order name such as "#1042", or a Shopify order global id.</summary>
    /// <param name="store">The Shopify store.</param>
    /// <param name="search">The search <see cref="ShopifyCommitmentPolicy.ToSearch"/> built from the reference.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The candidate orders, possibly none, or a failure naming why Shopify could not be read.</returns>
    Task<Result<IReadOnlyList<ShopifyOrderRead>>> FindAsync(ShopifyStore store, ShopifyOrderSearch search, CancellationToken cancellationToken);
}

/// <summary>A Shopify order search: by global id, or by order name.</summary>
/// <param name="Query">The Shopify search query.</param>
/// <param name="OrderId">The order global id when the reference is one.</param>
/// <param name="OrderName">The order name without a leading '#' when the reference is a name.</param>
public sealed record ShopifyOrderSearch(string Query, string? OrderId, string? OrderName);

/// <summary>Why the stock Shopify committed to a linked order could not be counted.</summary>
public enum CommitmentUnknownReason
{
    /// <summary>The commitment is known.</summary>
    None = 0,

    /// <summary>The workshop has no usable Shopify connection to read orders from.</summary>
    ShopifyUnavailable = 1,

    /// <summary>Shopify could not be read, for example because the app lacks the read_orders permission.</summary>
    ReadFailed = 2,

    /// <summary>Shopify has no order with the linked reference.</summary>
    OrderNotFound = 3,

    /// <summary>More than one Shopify order matches the linked reference.</summary>
    OrderAmbiguous = 4,

    /// <summary>The reference cannot be searched for, for example because it contains spaces or quotes.</summary>
    ReferenceNotSearchable = 5,

    /// <summary>The Shopify order changed after the last Shopify sync, so the synced available count may still include its units.</summary>
    ChangedSinceSync = 6,

    /// <summary>No Shopify count is stored for an ordered variant at the workshop, so its committed units cannot be checked.</summary>
    NoInventoryRecord = 8,
}

/// <summary>A Faire order linked to a Shopify order.</summary>
/// <param name="FaireOrderId">The Faire order.</param>
/// <param name="ShopifyOrderReference">The linked Shopify order name or id.</param>
/// <param name="ShipDate">The ship-by date, which decides which order Shopify's committed units are counted for first.</param>
/// <param name="OrderNumber">The Faire order number, which breaks ties.</param>
public sealed record LinkedFaireOrder(Guid FaireOrderId, string ShopifyOrderReference, DateOnly ShipDate = default, string OrderNumber = "");

/// <summary>The last synced Shopify count of a variant at the workshop's Shopify location.</summary>
/// <param name="Available">The available quantity, which may be negative when Shopify oversold.</param>
/// <param name="SyncedAtUtc">When Shopify reported it.</param>
/// <param name="Committed">The units Shopify holds for unfulfilled orders at the location, or <see langword="null"/> when not synced.</param>
/// <param name="OnHand">The units Shopify counts on hand at the location, or <see langword="null"/> when not synced.</param>
public sealed record WorkshopVariantCount(int Available, DateTimeOffset SyncedAtUtc, int? Committed = null, int? OnHand = null);

/// <summary>What is needed to read the commitments of linked orders.</summary>
/// <param name="Store">The workshop's Shopify store, or <see langword="null"/> when none can be used.</param>
/// <param name="StoreProblem">Why no store can be used.</param>
/// <param name="Orders">The requested Faire orders that are linked to a Shopify order.</param>
/// <param name="VariantsByShopifyId">The local variant of each linked Shopify variant id.</param>
/// <param name="WorkshopCounts">The last synced count of each linked local variant at the workshop.</param>
public sealed record ShopifyCommitmentContext(
    ShopifyStore? Store,
    string? StoreProblem,
    IReadOnlyList<LinkedFaireOrder> Orders,
    IReadOnlyDictionary<string, Guid> VariantsByShopifyId,
    IReadOnlyDictionary<Guid, WorkshopVariantCount> WorkshopCounts);

/// <summary>Loads what is needed to read the commitments of linked Faire orders.</summary>
public interface IShopifyCommitmentContextStore
{
    /// <summary>Loads the linked orders, the workshop's Shopify store, the variant links and the synced counts.</summary>
    /// <param name="faireOrderIds">The Faire orders to read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The context.</returns>
    Task<ShopifyCommitmentContext> LoadAsync(IReadOnlyCollection<Guid> faireOrderIds, CancellationToken cancellationToken);
}

/// <summary>The stock Shopify committed to one linked Faire order, or why it is unknown.</summary>
/// <param name="FaireOrderId">The Faire order.</param>
/// <param name="Reason">Why the commitment is unknown, or <see cref="CommitmentUnknownReason.None"/>.</param>
/// <param name="Detail">A message to show when it is unknown.</param>
/// <param name="Units">The committed units per local variant when known; absent means none.</param>
/// <param name="CountedFrom">When the workshop count each counted variant was checked against was synced.</param>
public sealed record OrderCommitment(
    Guid FaireOrderId,
    CommitmentUnknownReason Reason,
    string? Detail,
    IReadOnlyDictionary<Guid, int> Units,
    IReadOnlyDictionary<Guid, DateTimeOffset>? CountedFrom = null)
{
    /// <summary>Gets a value indicating whether the commitment is known.</summary>
    public bool IsVerified => Reason == CommitmentUnknownReason.None;

    /// <summary>Creates an unknown commitment.</summary>
    /// <param name="faireOrderId">The Faire order.</param>
    /// <param name="reason">Why it is unknown.</param>
    /// <param name="detail">The message to show.</param>
    /// <returns>The commitment.</returns>
    public static OrderCommitment Unknown(Guid faireOrderId, CommitmentUnknownReason reason, string detail) =>
        new(faireOrderId, reason, detail, new Dictionary<Guid, int>());
}

/// <summary>Decides what a linked Shopify order commits, from the order Shopify returned and the last synced counts.</summary>
public static class ShopifyCommitmentPolicy
{
    private const string OrderIdPrefix = "gid://shopify/Order/";

    /// <summary>
    /// Builds the Shopify search for a reference. An order global id searches by id; a name searches with and without the
    /// leading '#'. A name may contain only letters, digits, '-', '_' and '.', so it can never change the search.
    /// </summary>
    /// <param name="reference">The linked reference.</param>
    /// <returns>The search, or <see langword="null"/> when the reference cannot be searched for.</returns>
    public static ShopifyOrderSearch? ToSearch(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        string trimmed = reference.Trim();
        if (trimmed.StartsWith(OrderIdPrefix, StringComparison.Ordinal))
        {
            string number = trimmed[OrderIdPrefix.Length..];
            return number.Length > 0 && number.All(char.IsAsciiDigit) ? new ShopifyOrderSearch("id:" + number, trimmed, null) : null;
        }

        string name = trimmed.TrimStart('#');
        if (name.Length == 0 || !name.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'))
        {
            return null;
        }

        return new ShopifyOrderSearch($"name:{name} OR name:#{name}", null, name);
    }

    /// <summary>
    /// Counts the units Shopify committed to the order: each mapped variant's unfulfilled units, at most its current
    /// quantity. A cancelled order commits nothing. The count is trusted only when every committed variant has a synced
    /// workshop count taken after the order last changed, since otherwise the synced available count and the commitment
    /// could count the same units twice, and when Shopify's committed and on-hand counts were synced, which
    /// <see cref="LimitToShopifyCommitted"/> needs. The units returned are what the order still claims; they are not proof
    /// that Shopify set that stock aside.
    /// </summary>
    /// <param name="order">The linked Faire order.</param>
    /// <param name="search">The search that was run.</param>
    /// <param name="found">The orders Shopify returned.</param>
    /// <param name="variantsByShopifyId">The local variant of each linked Shopify variant id.</param>
    /// <param name="workshopCounts">The last synced count of each local variant at the workshop.</param>
    /// <returns>The commitment, or why it is unknown.</returns>
    public static OrderCommitment Resolve(
        LinkedFaireOrder order,
        ShopifyOrderSearch search,
        IReadOnlyList<ShopifyOrderRead> found,
        IReadOnlyDictionary<string, Guid> variantsByShopifyId,
        IReadOnlyDictionary<Guid, WorkshopVariantCount> workshopCounts)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(variantsByShopifyId);
        ArgumentNullException.ThrowIfNull(workshopCounts);
        string reference = order.ShopifyOrderReference;
        ShopifyOrderRead[] matches = [.. found.Where(candidate => Matches(candidate, search))];
        if (matches.Length == 0)
        {
            return OrderCommitment.Unknown(order.FaireOrderId, CommitmentUnknownReason.OrderNotFound,
                $"Shopify has no order {reference}. Check the link. Orders older than 60 days also need the read_all_orders permission.");
        }

        if (matches.Length > 1)
        {
            return OrderCommitment.Unknown(order.FaireOrderId, CommitmentUnknownReason.OrderAmbiguous,
                $"More than one Shopify order matches {reference}. Link the order by its exact name.");
        }

        ShopifyOrderRead shopifyOrder = matches[0];
        var units = new Dictionary<Guid, int>();
        if (!shopifyOrder.IsCancelled)
        {
            foreach (ShopifyOrderLineRead line in shopifyOrder.Lines)
            {
                int committed = Math.Max(0, Math.Min(line.UnfulfilledQuantity, line.CurrentQuantity));
                if (committed > 0 && line.ShopifyVariantId is string shopifyId && variantsByShopifyId.TryGetValue(shopifyId, out Guid variantId))
                {
                    units[variantId] = checked(units.GetValueOrDefault(variantId) + committed);
                }
            }
        }

        var countedFrom = new Dictionary<Guid, DateTimeOffset>();
        foreach (Guid variantId in units.Keys)
        {
            if (!workshopCounts.TryGetValue(variantId, out WorkshopVariantCount? count))
            {
                return OrderCommitment.Unknown(order.FaireOrderId, CommitmentUnknownReason.NoInventoryRecord,
                    $"Shopify order {shopifyOrder.Name} has a product with no Shopify count at the workshop. Refresh inventory.");
            }

            if (count.Committed is null || count.OnHand is null)
            {
                return OrderCommitment.Unknown(order.FaireOrderId, CommitmentUnknownReason.NoInventoryRecord,
                    "Shopify's committed and on-hand counts have not been synced yet. Refresh inventory to count this order's committed stock.");
            }

            if (shopifyOrder.UpdatedAtUtc > count.SyncedAtUtc)
            {
                return OrderCommitment.Unknown(order.FaireOrderId, CommitmentUnknownReason.ChangedSinceSync,
                    $"Shopify order {shopifyOrder.Name} changed after the last Shopify sync. Refresh inventory to count it.");
            }

            countedFrom[variantId] = count.SyncedAtUtc;
        }

        return new OrderCommitment(order.FaireOrderId, CommitmentUnknownReason.None, null, units, countedFrom);
    }

    /// <summary>
    /// Limits the linked orders' unfulfilled units to what Shopify actually holds for orders at the workshop. An order's
    /// unfulfilled line alone does not prove Shopify set stock aside for it: an order can be created without reserving
    /// inventory, or be assigned to another location. So for each variant, the units counted across every linked order
    /// never exceed the smaller of Shopify's committed and on-hand counts at the workshop, taken from the same sync as the
    /// available count. Orders that ship first are counted first; ties go by order number and id.
    /// </summary>
    /// <param name="commitments">Each linked order with what <see cref="Resolve"/> found for it.</param>
    /// <param name="workshopCounts">The last synced count of each local variant at the workshop.</param>
    /// <returns>The commitments, with each verified order's units limited.</returns>
    public static IReadOnlyList<OrderCommitment> LimitToShopifyCommitted(
        IReadOnlyList<(LinkedFaireOrder Order, OrderCommitment Commitment)> commitments,
        IReadOnlyDictionary<Guid, WorkshopVariantCount> workshopCounts)
    {
        ArgumentNullException.ThrowIfNull(commitments);
        ArgumentNullException.ThrowIfNull(workshopCounts);
        var left = new Dictionary<Guid, int>();
        var limited = new Dictionary<Guid, OrderCommitment>();
        foreach ((LinkedFaireOrder order, OrderCommitment commitment) in commitments
            .Where(item => item.Commitment.IsVerified)
            .OrderBy(item => item.Order.ShipDate)
            .ThenBy(item => item.Order.OrderNumber, StringComparer.Ordinal)
            .ThenBy(item => item.Order.FaireOrderId))
        {
            var units = new Dictionary<Guid, int>();
            foreach ((Guid variantId, int wanted) in commitment.Units.OrderBy(unit => unit.Key))
            {
                if (!left.TryGetValue(variantId, out int remaining))
                {
                    WorkshopVariantCount? count = workshopCounts.GetValueOrDefault(variantId);
                    remaining = Math.Max(0, Math.Min(count?.Committed ?? 0, count?.OnHand ?? 0));
                }

                int counted = Math.Min(wanted, remaining);
                left[variantId] = remaining - counted;
                if (counted > 0)
                {
                    units[variantId] = counted;
                }
            }

            limited[order.FaireOrderId] = commitment with { Units = units };
        }

        return [.. commitments.Select(item => limited.GetValueOrDefault(item.Order.FaireOrderId, item.Commitment))];
    }

    private static bool Matches(ShopifyOrderRead candidate, ShopifyOrderSearch search) =>
        search.OrderId is string id
            ? string.Equals(candidate.Id, id, StringComparison.Ordinal)
            : string.Equals(candidate.Name.Trim().TrimStart('#'), search.OrderName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads the stock Shopify committed to linked Faire orders. It never writes to Shopify or to inventory.</summary>
public sealed class ReadShopifyCommitmentsUseCase
{
    private readonly IShopifyCommitmentContextStore _contextStore;
    private readonly IShopifyOrderReader _orderReader;

    /// <summary>Creates the use case.</summary>
    /// <param name="contextStore">Loads the linked orders, store, links and counts.</param>
    /// <param name="orderReader">Reads Shopify orders.</param>
    public ReadShopifyCommitmentsUseCase(IShopifyCommitmentContextStore contextStore, IShopifyOrderReader orderReader)
    {
        ArgumentNullException.ThrowIfNull(contextStore);
        ArgumentNullException.ThrowIfNull(orderReader);
        _contextStore = contextStore;
        _orderReader = orderReader;
    }

    /// <summary>Reads each linked order's commitment. Orders that are not linked are left out.</summary>
    /// <param name="faireOrderIds">The Faire orders to read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>One commitment per linked order.</returns>
    public async Task<IReadOnlyList<OrderCommitment>> ExecuteAsync(IReadOnlyCollection<Guid> faireOrderIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(faireOrderIds);
        ShopifyCommitmentContext context = await _contextStore.LoadAsync(faireOrderIds, cancellationToken).ConfigureAwait(false);
        if (context.Store is not ShopifyStore store)
        {
            string problem = context.StoreProblem ?? "No Shopify connection can be used to read orders.";
            return [.. context.Orders.Select(order => OrderCommitment.Unknown(order.FaireOrderId, CommitmentUnknownReason.ShopifyUnavailable, problem))];
        }

        var commitments = new List<OrderCommitment>();
        string? readFailure = null;
        foreach (LinkedFaireOrder order in context.Orders)
        {
            // A failed read is almost always the store's (a missing permission or an outage), so it is not repeated per order.
            if (readFailure is not null)
            {
                commitments.Add(OrderCommitment.Unknown(order.FaireOrderId, CommitmentUnknownReason.ReadFailed, readFailure));
                continue;
            }

            if (ShopifyCommitmentPolicy.ToSearch(order.ShopifyOrderReference) is not ShopifyOrderSearch search)
            {
                commitments.Add(OrderCommitment.Unknown(order.FaireOrderId, CommitmentUnknownReason.ReferenceNotSearchable,
                    $"{order.ShopifyOrderReference} is not a Shopify order name or id. Link the order by its Shopify name, for example #1042."));
                continue;
            }

            Result<IReadOnlyList<ShopifyOrderRead>> found = await _orderReader.FindAsync(store, search, cancellationToken).ConfigureAwait(false);
            if (found.IsFailure)
            {
                readFailure = found.Error.Message;
                commitments.Add(OrderCommitment.Unknown(order.FaireOrderId, CommitmentUnknownReason.ReadFailed, readFailure));
                continue;
            }

            commitments.Add(ShopifyCommitmentPolicy.Resolve(order, search, found.Value, context.VariantsByShopifyId, context.WorkshopCounts));
        }

        return ShopifyCommitmentPolicy.LimitToShopifyCommitted([.. context.Orders.Zip(commitments)], context.WorkshopCounts);
    }
}
