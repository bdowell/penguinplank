using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
namespace PenguinPlank.Application.ShopifySync;

/// <summary>A line of an open Shopify order as read.</summary>
public sealed record ShopifyFeedLine(string LineItemId, string Title, string? VariantTitle, string? Sku, string? ShopifyVariantId, int CurrentQuantity, int Unfulfilled);

/// <summary>The units of a line a fulfillment order still has to fulfill at a location.</summary>
/// <param name="LineItemId">The order line item.</param>
/// <param name="LocationId">The assigned Shopify location.</param>
/// <param name="Remaining">The units still to fulfill.</param>
/// <param name="Status">The fulfillment order status, for example OPEN or ON_HOLD.</param>
/// <param name="FulfillByUtc">The fulfillment order's explicit deadline, if any.</param>
/// <param name="HoldReason">Why it is on hold, if it is.</param>
public sealed record ShopifyFeedAssignment(string LineItemId, string LocationId, int Remaining, string Status, DateTimeOffset? FulfillByUtc, string? HoldReason);

/// <summary>An order as read from Shopify. <see cref="Assignments"/> is <see langword="null"/> when fulfillment orders could not be read.</summary>
public sealed record ShopifyFeedOrder(
    string Id,
    string Name,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? CancelledAtUtc,
    bool Closed,
    string? FinancialStatus,
    string? FulfillmentStatus,
    string? Tags,
    string? SourceName,
    IReadOnlyList<ShopifyFeedLine> Lines,
    IReadOnlyList<ShopifyFeedAssignment>? Assignments,
    string? CustomerName = null);

/// <summary>Every open order Shopify returned, read completely.</summary>
/// <param name="Orders">The orders.</param>
/// <param name="FulfillmentOrdersRead">Whether fulfillment orders, and so locations, deadlines and holds, could be read.</param>
public sealed record ShopifyOrderFeed(IReadOnlyList<ShopifyFeedOrder> Orders, bool FulfillmentOrdersRead);

/// <summary>The current state of an order that is no longer returned as open.</summary>
public sealed record ShopifyOrderStatus(string Id, bool Found, DateTimeOffset? CancelledAtUtc, bool Closed, string? FulfillmentStatus);

/// <summary>Reads open Shopify orders. It never changes anything in Shopify.</summary>
public interface IShopifyOpenOrderReader
{
    /// <summary>Reads every open order with every line and fulfillment order, following every page.</summary>
    /// <param name="store">The store.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The complete feed, or a failure; a partly read feed is never returned.</returns>
    Task<Result<ShopifyOrderFeed>> ReadOpenOrdersAsync(ShopifyStore store, CancellationToken cancellationToken);

    /// <summary>Reads the current state of orders by id.</summary>
    /// <param name="store">The store.</param>
    /// <param name="orderIds">The order global ids.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>One status per id, or a failure.</returns>
    Task<Result<IReadOnlyList<ShopifyOrderStatus>>> ReadStatusesAsync(ShopifyStore store, IReadOnlyList<string> orderIds, CancellationToken cancellationToken);
}

/// <summary>The connection, store and workshop location Shopify orders are read for.</summary>
public sealed record ShopifyOrderTarget(Guid ConnectionId, ShopifyStore Store, string WorkshopLocationId);

/// <summary>One line of an order, decided for the snapshot.</summary>
public sealed record ShopifyOrderLineSnapshot(ShopifyFeedLine Line, int RemainingAtWorkshop, int RemainingElsewhere);

/// <summary>An open order, decided for the snapshot.</summary>
public sealed record ShopifyOrderSnapshot(ShopifyFeedOrder Order, ShopifyOrderLocation Location, DateTimeOffset? FulfillByUtc, string? HoldReason, IReadOnlyList<ShopifyOrderLineSnapshot> Lines);

/// <summary>Decides what an order read from Shopify means for the workshop.</summary>
public static class ShopifyOrderSnapshotPolicy
{
    private static readonly string[] s_activeStatuses = ["OPEN", "IN_PROGRESS", "ON_HOLD", "SCHEDULED", "INCOMPLETE"];

    /// <summary>
    /// Splits each line's unfulfilled units between the workshop and other locations from its active fulfillment orders, and
    /// takes the earliest fulfill-by date and any holds of the workshop's work. Without fulfillment orders, every
    /// unfulfilled unit is assumed to be the workshop's and the location is unverified.
    /// </summary>
    /// <param name="order">The order.</param>
    /// <param name="workshopLocationId">The workshop's Shopify location.</param>
    /// <returns>The snapshot, or <see langword="null"/> when the order is cancelled, closed or has nothing left to fulfill.</returns>
    public static ShopifyOrderSnapshot? Decide(ShopifyFeedOrder order, string workshopLocationId)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.CancelledAtUtc is not null || order.Closed)
        {
            return null;
        }

        var lines = new List<ShopifyOrderLineSnapshot>();
        if (order.Assignments is null)
        {
            lines.AddRange(order.Lines.Select(line => new ShopifyOrderLineSnapshot(line, Math.Max(0, Math.Min(line.Unfulfilled, line.CurrentQuantity)), 0)));
            return lines.Any(line => line.RemainingAtWorkshop > 0)
                ? new ShopifyOrderSnapshot(order, ShopifyOrderLocation.Unverified, null, null, lines)
                : null;
        }

        ShopifyFeedAssignment[] active = [.. order.Assignments.Where(item => item.Remaining > 0 && s_activeStatuses.Contains(item.Status, StringComparer.OrdinalIgnoreCase))];
        foreach (ShopifyFeedLine line in order.Lines)
        {
            int atWorkshop = active.Where(item => item.LineItemId == line.LineItemId && item.LocationId == workshopLocationId).Sum(item => item.Remaining);
            int elsewhere = active.Where(item => item.LineItemId == line.LineItemId && item.LocationId != workshopLocationId).Sum(item => item.Remaining);
            lines.Add(new ShopifyOrderLineSnapshot(line, atWorkshop, elsewhere));
        }

        int workshopUnits = lines.Sum(line => line.RemainingAtWorkshop);
        int elsewhereUnits = lines.Sum(line => line.RemainingElsewhere);
        if (workshopUnits + elsewhereUnits == 0)
        {
            return null;
        }

        ShopifyFeedAssignment[] workshop = [.. active.Where(item => item.LocationId == workshopLocationId)];
        ShopifyOrderLocation location = workshopUnits == 0 ? ShopifyOrderLocation.Elsewhere : elsewhereUnits == 0 ? ShopifyOrderLocation.Workshop : ShopifyOrderLocation.Mixed;
        DateTimeOffset? fulfillBy = workshop.Where(item => item.FulfillByUtc is not null).Select(item => item.FulfillByUtc).Min();
        string[] holds = [.. workshop.Where(item => string.Equals(item.Status, "ON_HOLD", StringComparison.OrdinalIgnoreCase) || item.HoldReason is not null)
            .Select(item => item.HoldReason ?? "On hold").Distinct(StringComparer.OrdinalIgnoreCase)];
        return new ShopifyOrderSnapshot(order, location, fulfillBy, holds.Length == 0 ? null : string.Join(", ", holds), lines);
    }
}

/// <summary>A line of a planned Shopify order.</summary>
public sealed record ShopifyPlanningLineView(
    Guid Id, string Title, string? VariantTitle, string? Sku, Guid? VariantId, bool IsManualMatch, string? VariantLabel, string? MatchedSku,
    int CurrentQuantity, int RemainingAtWorkshop, int RemainingElsewhere, string ETag);

/// <summary>A Shopify order in the local snapshot, with what needs review.</summary>
public sealed record ShopifyPlanningOrderView(
    Guid Id,
    string ShopifyOrderId,
    string Name,
    DateTimeOffset OrderedAtUtc,
    DateOnly? ShopifyShipBy,
    DateOnly? PlanningShipBy,
    string? FinancialStatus,
    string? FulfillmentStatus,
    ShopifyOrderLocation Location,
    string? HoldReason,
    bool IsPaymentPending,
    Guid? LinkedFaireOrderId,
    string? LinkedFaireOrderNumber,
    bool SuspectedDuplicate,
    string? SuspectedFaireOrderNumber,
    ShopifyDuplicateDecision DuplicateDecision,
    ShopifyOrderClosure Closure,
    bool IsPlanned,
    string ETag,
    IReadOnlyList<ShopifyPlanningLineView> Lines,
    IReadOnlyList<string> ProductionNotes,
    string? CustomerName = null)
{
    /// <summary>Gets the ship-by date the plan uses: Shopify's, else the owner's.</summary>
    public DateOnly? ShipBy => ShopifyShipBy ?? PlanningShipBy;
}

/// <summary>Reserved units credited to an order.</summary>
/// <param name="Channel">"Shopify", or "Faire" for a Faire order linked to the Shopify order.</param>
/// <param name="OrderId">The local order.</param>
/// <param name="VariantId">The variant.</param>
/// <param name="Units">The supported reserved units.</param>
public sealed record ShopifyReservationView(string Channel, Guid OrderId, Guid VariantId, int Units);

/// <summary>The Shopify order snapshot for planning: orders, reserved units and how they were decided, and freshness.</summary>
public sealed record ShopifyPlanningView(
    bool IsConnected,
    string? ConnectionProblem,
    DateTimeOffset? LastSuccessAtUtc,
    DateTimeOffset? LastAttemptAtUtc,
    string? LastError,
    string? LastNote,
    IReadOnlyList<ShopifyPlanningOrderView> Orders,
    IReadOnlyList<ShopifyReservationView> Reservations,
    IReadOnlyList<VariantReservation> Variants,
    string? AdminOrdersUrl = null);

/// <summary>The result of a refresh.</summary>
/// <param name="OpenOrders">Open orders in the snapshot.</param>
/// <param name="Closed">Orders that left planning in this refresh.</param>
/// <param name="Note">A note about the read, for example that locations could not be verified.</param>
public sealed record ShopifyOrderRefreshResult(int OpenOrders, int Closed, string? Note);

/// <summary>The local Shopify order snapshot.</summary>
public interface IShopifyOrderStore
{
    /// <summary>Finds the workshop's Shopify connection, store and location.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The target, or a failure saying why orders cannot be read.</returns>
    Task<Result<ShopifyOrderTarget>> GetTargetAsync(CancellationToken cancellationToken);

    /// <summary>Lists the global ids of orders the snapshot holds as open.</summary>
    /// <param name="connectionId">The connection.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The ids.</returns>
    Task<IReadOnlyList<string>> ListOpenOrderIdsAsync(Guid connectionId, CancellationToken cancellationToken);

    /// <summary>Replaces the snapshot with a complete read, in one transaction, keeping manual dates, matches and decisions.</summary>
    /// <param name="connectionId">The connection.</param>
    /// <param name="open">The open orders.</param>
    /// <param name="noLongerOpen">The states of orders that left the open set.</param>
    /// <param name="note">A note about the read.</param>
    /// <param name="nowUtc">When.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of orders that left planning, or a failure when the snapshot changed meanwhile.</returns>
    Task<Result<int>> ApplyAsync(Guid connectionId, IReadOnlyList<ShopifyOrderSnapshot> open, IReadOnlyList<ShopifyOrderStatus> noLongerOpen, string? note, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Records a failed read; the snapshot is left as it was.</summary>
    /// <param name="connectionId">The connection.</param>
    /// <param name="problem">Why it failed.</param>
    /// <param name="nowUtc">When.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when it is recorded.</returns>
    Task RecordFailureAsync(Guid connectionId, string problem, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Builds the planning view from the snapshot and the last synced workshop counts.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The view.</returns>
    Task<ShopifyPlanningView> GetPlanningAsync(CancellationToken cancellationToken);

    /// <summary>Sets or clears the owner's planning ship-by date.</summary>
    Task<Result> SetPlanningShipByAsync(Guid orderId, byte[] expectedRowVersion, DateOnly? shipBy, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Sets or clears the owner's catalog match for a line.</summary>
    Task<Result> SetLineVariantAsync(Guid lineId, byte[] expectedRowVersion, Guid? variantId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Records whether a suspected Faire duplicate is a separate order.</summary>
    Task<Result> SetDuplicateDecisionAsync(Guid orderId, byte[] expectedRowVersion, ShopifyDuplicateDecision decision, DateTimeOffset nowUtc, CancellationToken cancellationToken);
}

/// <summary>
/// Reads open Shopify orders into the local snapshot (read-only toward Shopify) and applies the owner's planning edits. A
/// refresh replaces the snapshot only after every page of orders, lines and fulfillment orders, and the state of every order
/// that left the open set, has been read; otherwise the last successful snapshot stays and the failure is recorded.
/// </summary>
public sealed class ShopifyOrderService(IShopifyOrderStore store, IShopifyOpenOrderReader reader, TimeProvider clock)
{
    /// <summary>The note recorded when fulfillment orders cannot be read.</summary>
    public const string LocationsUnverifiedNote =
        "Fulfillment orders could not be read, so order locations, deadlines and holds are not verified. Give the Shopify app the read_merchant_managed_fulfillment_orders permission.";

    /// <summary>Refreshes the snapshot.</summary>
    /// <param name="actor">The owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>What changed, or why nothing did.</returns>
    public async Task<Result<ShopifyOrderRefreshResult>> RefreshAsync(ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<ShopifyOrderRefreshResult>(ErrorCode.Forbidden, "Only an owner can refresh Shopify orders.");
        }

        return await RefreshGuardedAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Refreshes the snapshot for the scheduled background sync. It has no signed-in user; the caller is the server's own
    /// timer, and it does exactly what the owner's refresh does: read Shopify and replace the local snapshot.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>What changed, or why nothing did, including when Shopify is not connected.</returns>
    public Task<Result<ShopifyOrderRefreshResult>> RefreshScheduledAsync(CancellationToken cancellationToken) =>
        RefreshGuardedAsync(cancellationToken);

    private async Task<Result<ShopifyOrderRefreshResult>> RefreshGuardedAsync(CancellationToken cancellationToken)
    {
        Result<ShopifyOrderTarget> target = await store.GetTargetAsync(cancellationToken).ConfigureAwait(false);
        if (target.IsFailure)
        {
            return Result.Failure<ShopifyOrderRefreshResult>(target.Error);
        }

        if (!ShopifySyncGate.TryEnter(target.Value.ConnectionId))
        {
            return Result.Failure<ShopifyOrderRefreshResult>(ErrorCode.Validation, "A Shopify sync is already running for this connection. Try again shortly.");
        }

        try
        {
            return await RefreshCoreAsync(target.Value, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ShopifySyncGate.Exit(target.Value.ConnectionId);
        }
    }

    /// <summary>Gets the planning view.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The view.</returns>
    public Task<ShopifyPlanningView> GetPlanningAsync(CancellationToken cancellationToken) => store.GetPlanningAsync(cancellationToken);

    /// <summary>Sets the owner's planning ship-by date.</summary>
    public Task<Result> SetPlanningShipByAsync(Guid orderId, string? eTag, DateOnly? shipBy, ActorContext actor, CancellationToken cancellationToken) =>
        Edit(eTag, actor, version => store.SetPlanningShipByAsync(orderId, version, shipBy, clock.GetUtcNow(), cancellationToken));

    /// <summary>Sets the owner's catalog match for a line.</summary>
    public Task<Result> SetLineVariantAsync(Guid lineId, string? eTag, Guid? variantId, ActorContext actor, CancellationToken cancellationToken) =>
        Edit(eTag, actor, version => store.SetLineVariantAsync(lineId, version, variantId, clock.GetUtcNow(), cancellationToken));

    /// <summary>Records whether a suspected Faire duplicate is a separate order.</summary>
    public Task<Result> SetDuplicateDecisionAsync(Guid orderId, string? eTag, ShopifyDuplicateDecision decision, ActorContext actor, CancellationToken cancellationToken) =>
        Edit(eTag, actor, version => store.SetDuplicateDecisionAsync(orderId, version, decision, clock.GetUtcNow(), cancellationToken));

    private static Task<Result> Edit(string? eTag, ActorContext actor, Func<byte[], Task<Result>> change)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Task.FromResult(Result.Failure(ErrorCode.Forbidden, "Only an owner can change Shopify order planning."));
        }

        return eTag is not null && ETag.TryParse(eTag, out byte[] version) && version.Length == 8
            ? change(version)
            : Task.FromResult(Result.Failure(ErrorCode.StaleVersion, "Reload the Shopify orders before changing this one."));
    }

    private async Task<Result<ShopifyOrderRefreshResult>> RefreshCoreAsync(ShopifyOrderTarget target, CancellationToken cancellationToken)
    {
        Result<ShopifyOrderFeed> feed = await reader.ReadOpenOrdersAsync(target.Store, cancellationToken).ConfigureAwait(false);
        if (feed.IsFailure)
        {
            await store.RecordFailureAsync(target.ConnectionId, feed.Error.Message, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            return Result.Failure<ShopifyOrderRefreshResult>(feed.Error);
        }

        ShopifyOrderSnapshot[] open = [.. feed.Value.Orders.Select(order => ShopifyOrderSnapshotPolicy.Decide(order, target.WorkshopLocationId)).OfType<ShopifyOrderSnapshot>()];
        HashSet<string> openIds = [.. open.Select(order => order.Order.Id)];
        Dictionary<string, ShopifyFeedOrder> returned = feed.Value.Orders
            .GroupBy(order => order.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        string[] left = [.. (await store.ListOpenOrderIdsAsync(target.ConnectionId, cancellationToken).ConfigureAwait(false)).Where(id => !openIds.Contains(id))];

        // An order still returned, but with nothing left to fulfill, is known from the feed; the rest are read by id.
        var statuses = new List<ShopifyOrderStatus>(left
            .Where(returned.ContainsKey)
            .Select(id => new ShopifyOrderStatus(id, true, returned[id].CancelledAtUtc, returned[id].Closed, returned[id].FulfillmentStatus)));
        string[] unknown = [.. left.Where(id => !returned.ContainsKey(id))];
        if (unknown.Length > 0)
        {
            Result<IReadOnlyList<ShopifyOrderStatus>> states = await reader.ReadStatusesAsync(target.Store, unknown, cancellationToken).ConfigureAwait(false);
            if (states.IsFailure)
            {
                await store.RecordFailureAsync(target.ConnectionId, states.Error.Message, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                return Result.Failure<ShopifyOrderRefreshResult>(states.Error);
            }

            statuses.AddRange(states.Value);
        }

        string? note = feed.Value.FulfillmentOrdersRead ? null : LocationsUnverifiedNote;
        Result<int> closed = await store.ApplyAsync(target.ConnectionId, open, statuses, note, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        if (closed.IsFailure)
        {
            await store.RecordFailureAsync(target.ConnectionId, closed.Error.Message, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            return Result.Failure<ShopifyOrderRefreshResult>(closed.Error);
        }

        return Result.Success(new ShopifyOrderRefreshResult(open.Length, closed.Value, note));
    }
}
