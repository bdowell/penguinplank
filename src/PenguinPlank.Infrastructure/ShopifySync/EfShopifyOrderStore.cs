using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Production;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Markets;
using PenguinPlank.Infrastructure.Persistence;
namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>
/// Keeps the local snapshot of Shopify orders for the workshop's Shopify connection and builds the planning view from it.
/// Orders are never deleted: an order that leaves the open set keeps its rows and closure, so batches keep their order.
/// </summary>
public sealed class EfShopifyOrderStore : IShopifyOrderStore
{
    /// <summary>The batch channel name of Shopify orders.</summary>
    public const string ShopifyChannel = "Shopify";

    private const string FaireChannel = "Faire";
    private const string LocationOwnerType = "Location";
    private readonly PenguinPlankDbContext _dbContext;
    private readonly ICredentialStore _credentials;
    private readonly IIdentifierGenerator _ids;

    /// <summary>Creates the store.</summary>
    /// <param name="dbContext">The context.</param>
    /// <param name="credentials">Resolves the connection's credential reference.</param>
    /// <param name="ids">Creates row ids.</param>
    public EfShopifyOrderStore(PenguinPlankDbContext dbContext, ICredentialStore credentials, IIdentifierGenerator ids)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(ids);
        _dbContext = dbContext;
        _credentials = credentials;
        _ids = ids;
    }

    /// <summary>Gets the key a Shopify order's reservation is credited to in the plan.</summary>
    /// <param name="orderId">The local Shopify order.</param>
    /// <returns>The key.</returns>
    public static string ShopifyKey(Guid orderId) => "shopify:" + orderId.ToString("N");

    /// <summary>Gets the key a Faire order's reservation is credited to in the plan.</summary>
    /// <param name="orderId">The Faire order.</param>
    /// <returns>The key.</returns>
    public static string FaireKey(Guid orderId) => "faire:" + orderId.ToString("N");

    /// <inheritdoc />
    public async Task<Result<ShopifyOrderTarget>> GetTargetAsync(CancellationToken cancellationToken)
    {
        Result<(Guid ConnectionId, string LocationId)> workshop = await GetWorkshopAsync(cancellationToken).ConfigureAwait(false);
        if (workshop.IsFailure)
        {
            return Result.Failure<ShopifyOrderTarget>(workshop.Error);
        }

        Guid connectionId = workshop.Value.ConnectionId;
        var connection = await _dbContext.IntegrationConnections
            .AsNoTracking()
            .Where(row => row.Id == connectionId)
            .Select(row => new { row.Platform, row.Account, row.ApiVersion, row.IsPaused })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (connection is null || connection.IsPaused || !string.Equals(connection.Platform, "Shopify", StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure<ShopifyOrderTarget>(ErrorCode.Validation, "The workshop's Shopify connection is paused or missing, so Shopify orders cannot be read.");
        }

        Result<CredentialResolution> credential = await _credentials.ResolveAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (credential.IsFailure || credential.Value is not { Decision: CredentialUseDecision.Usable, Reference: not null } usable)
        {
            return Result.Failure<ShopifyOrderTarget>(ErrorCode.Validation, "The workshop's Shopify connection has no usable credential, so Shopify orders cannot be read.");
        }

        return Result.Success(new ShopifyOrderTarget(connectionId, new ShopifyStore(connection.Account, connection.ApiVersion, usable.Reference.Value), workshop.Value.LocationId));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListOpenOrderIdsAsync(Guid connectionId, CancellationToken cancellationToken) =>
        await _dbContext.ShopifyOrders
            .AsNoTracking()
            .Where(order => order.ConnectionId == connectionId && order.Closure == ShopifyOrderClosure.Open)
            .Select(order => order.ShopifyOrderId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<Result<int>> ApplyAsync(
        Guid connectionId,
        IReadOnlyList<ShopifyOrderSnapshot> open,
        IReadOnlyList<ShopifyOrderStatus> noLongerOpen,
        string? note,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(noLongerOpen);
        string[] ids = [.. open.Select(order => order.Order.Id).Concat(noLongerOpen.Select(status => status.Id)).Distinct(StringComparer.Ordinal)];
        Dictionary<string, ShopifyOrder> orders = await _dbContext.ShopifyOrders
            .Where(order => order.ConnectionId == connectionId && ids.Contains(order.ShopifyOrderId))
            .ToDictionaryAsync(order => order.ShopifyOrderId, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
        Guid[] recordIds = [.. orders.Values.Select(order => order.Id)];
        ILookup<Guid, ShopifyOrderLine> lines = (await _dbContext.ShopifyOrderLines
            .Where(line => recordIds.Contains(line.ShopifyOrderRecordId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToLookup(line => line.ShopifyOrderRecordId);
        Dictionary<string, Guid> links = (await _dbContext.ShopifyVariantLinks
            .AsNoTracking()
            .Where(link => link.ConnectionId == connectionId)
            .Select(link => new { link.ShopifyVariantId, link.VariantId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .GroupBy(link => link.ShopifyVariantId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().VariantId, StringComparer.Ordinal);

        foreach (ShopifyOrderSnapshot snapshot in open)
        {
            if (!orders.TryGetValue(snapshot.Order.Id, out ShopifyOrder? order))
            {
                order = new ShopifyOrder { Id = _ids.NewId(), ConnectionId = connectionId, ShopifyOrderId = snapshot.Order.Id, CreatedAtUtc = nowUtc };
                _dbContext.ShopifyOrders.Add(order);
            }

            ApplyOrder(order, snapshot, nowUtc);
            ApplyLines(order, snapshot.Lines, lines[order.Id].ToDictionary(line => line.ShopifyLineItemId, StringComparer.Ordinal), links, nowUtc);
        }

        int closed = 0;
        foreach (ShopifyOrderStatus status in noLongerOpen)
        {
            if (orders.TryGetValue(status.Id, out ShopifyOrder? order) && order.Closure == ShopifyOrderClosure.Open)
            {
                order.Closure = ClosureOf(status);
                order.ClosedAtUtc = nowUtc;
                order.FulfillmentStatus = status.FulfillmentStatus ?? order.FulfillmentStatus;
                order.UpdatedAtUtc = nowUtc;
                closed++;
            }
        }

        ShopifyOrderSyncState state = await StateAsync(connectionId, nowUtc, cancellationToken).ConfigureAwait(false);
        state.LastAttemptAtUtc = nowUtc;
        state.LastSuccessAtUtc = nowUtc;
        state.LastError = null;
        state.LastNote = note;
        state.UpdatedAtUtc = nowUtc;
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // An owner edit or another refresh changed the snapshot meanwhile; nothing from this read is kept.
            _dbContext.ChangeTracker.Clear();
            return Result.Failure<int>(ErrorCode.StaleVersion, "Shopify orders changed while refreshing. Refresh Shopify again.");
        }

        return Result.Success(closed);
    }

    /// <inheritdoc />
    public async Task RecordFailureAsync(Guid connectionId, string problem, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(problem);
        _dbContext.ChangeTracker.Clear();
        ShopifyOrderSyncState state = await StateAsync(connectionId, nowUtc, cancellationToken).ConfigureAwait(false);
        state.LastAttemptAtUtc = nowUtc;
        state.LastError = problem.Length <= 2000 ? problem : problem[..2000];
        state.UpdatedAtUtc = nowUtc;
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ShopifyPlanningView> GetPlanningAsync(CancellationToken cancellationToken)
    {
        Result<(Guid ConnectionId, string LocationId)> workshop = await GetWorkshopAsync(cancellationToken).ConfigureAwait(false);
        if (workshop.IsFailure)
        {
            return new ShopifyPlanningView(false, workshop.Error.Message, null, null, null, null, [], [], []);
        }

        Guid connectionId = workshop.Value.ConnectionId;
        ShopifyOrderSyncState? state = await _dbContext.ShopifyOrderSyncStates.AsNoTracking()
            .SingleOrDefaultAsync(row => row.ConnectionId == connectionId, cancellationToken).ConfigureAwait(false);
        Guid[] withProduction = [.. await _dbContext.ProductionBatches.AsNoTracking()
            // SQL translation: Status! only satisfies the compiler, a null status is simply not in the list. SourceOrderId is filtered to non-null.
            .Where(batch => batch.SourceOrderChannel == ShopifyChannel && batch.SourceOrderId != null && !BatchSourceOrderPolicy.ClosedStatuses.Contains(batch.Status!))
            .Select(batch => batch.SourceOrderId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false)];
        List<ShopifyOrder> orders = await _dbContext.ShopifyOrders.AsNoTracking()
            .Where(order => order.ConnectionId == connectionId && (order.Closure == ShopifyOrderClosure.Open || withProduction.Contains(order.Id)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Guid[] orderIds = [.. orders.Select(order => order.Id)];
        ILookup<Guid, ShopifyOrderLine> lines = (await _dbContext.ShopifyOrderLines.AsNoTracking()
            .Where(line => orderIds.Contains(line.ShopifyOrderRecordId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToLookup(line => line.ShopifyOrderRecordId);
        Dictionary<Guid, VariantLabel> labels = await LabelsAsync(lines.SelectMany(group => group).Select(line => line.VariantId).OfType<Guid>(), cancellationToken).ConfigureAwait(false);
        var faire = await _dbContext.FaireOrders.AsNoTracking()
            .Where(order => order.Source == OrderSource.Faire)
            .Select(order => new { order.Id, order.OrderNumber, order.ShopifyOrderReference, order.ShipDate, order.ShippedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var production = (await _dbContext.ProductionBatches.AsNoTracking()
            .Where(batch => batch.SourceOrderChannel == ShopifyChannel && batch.SourceOrderId != null && orderIds.Contains(batch.SourceOrderId!.Value)
                // SQL translation: Status! only satisfies the compiler, a null status is simply not in the list. SourceOrderId is filtered to non-null.
                && !BatchSourceOrderPolicy.ClosedStatuses.Contains(batch.Status!))
            .Select(batch => new { OrderId = batch.SourceOrderId!.Value, batch.VariantId, batch.PlannedQuantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToLookup(batch => batch.OrderId);
        string[] unlinkedFaire = [.. faire.Where(order => order.ShopifyOrderReference == null && order.ShippedAtUtc == null).Select(order => order.OrderNumber)];

        var views = new List<ShopifyPlanningOrderView>();
        var demands = new List<ReservationDemand>();
        foreach (ShopifyOrder order in orders.OrderBy(order => order.OrderedAtUtc).ThenBy(order => order.Name, StringComparer.Ordinal))
        {
            var linked = faire.FirstOrDefault(candidate => candidate.ShopifyOrderReference is string reference && Refers(reference, order));
            (bool suspected, string? suspectedNumber) = linked is null
                ? ShopifyOrderReviewPolicy.FindFaireDuplicate(order.Name, order.Tags, order.SourceName, unlinkedFaire)
                : (false, null);
            bool heldForReview = suspectedNumber is not null && order.DuplicateDecision != ShopifyDuplicateDecision.Separate;
            bool isOpen = order.Closure == ShopifyOrderClosure.Open;
            bool isPlanned = isOpen && linked is null && !heldForReview && order.Location != ShopifyOrderLocation.Elsewhere;
            ShopifyOrderLine[] orderLines = [.. lines[order.Id].Where(line => line.CurrentQuantity > 0 || line.RemainingAtWorkshop > 0).OrderBy(line => line.Position)];
            DateOnly? shopifyShipBy = order.FulfillByUtc is DateTimeOffset fulfillBy ? DateOnly.FromDateTime(fulfillBy.UtcDateTime) : null;
            if (isOpen && order.Location != ShopifyOrderLocation.Elsewhere)
            {
                string key = linked is null ? ShopifyKey(order.Id) : FaireKey(linked.Id);
                DateOnly? shipBy = linked?.ShipDate ?? shopifyShipBy ?? order.PlanningShipBy;
                demands.AddRange(orderLines
                    // Lines without a variant are filtered out before VariantId! is read.
                    .Where(line => line.VariantId is not null && line.RemainingAtWorkshop > 0)
                    .Select(line => new ReservationDemand(key, line.VariantId!.Value, line.RemainingAtWorkshop, shipBy, order.OrderedAtUtc, order.Name)));
            }

            // Lines without a variant are filtered out before VariantId! is read.
            Dictionary<Guid, int> remaining = orderLines.Where(line => line.VariantId is not null)
                .GroupBy(line => line.VariantId!.Value)
                .ToDictionary(group => group.Key, group => group.Sum(line => line.RemainingAtWorkshop));
            Dictionary<Guid, int> inProduction = production[order.Id]
                .GroupBy(batch => batch.VariantId)
                .ToDictionary(group => group.Key, group => group.Sum(batch => batch.PlannedQuantity));
            string[] productionNotes = [.. ShopifyOrderReviewPolicy.ProductionImpact(order.Closure, remaining, inProduction)
                .Select(item => (labels.TryGetValue(item.VariantId, out VariantLabel? label) ? label.Name + ": " : string.Empty) + item.Message)];

            views.Add(new ShopifyPlanningOrderView(
                order.Id,
                order.ShopifyOrderId,
                order.Name,
                order.OrderedAtUtc,
                shopifyShipBy,
                order.PlanningShipBy,
                order.FinancialStatus,
                order.FulfillmentStatus,
                order.Location,
                order.HoldReason,
                ShopifyOrderReviewPolicy.IsPaymentPending(order.FinancialStatus),
                linked?.Id,
                linked?.OrderNumber,
                suspected,
                suspectedNumber,
                order.DuplicateDecision,
                order.Closure,
                isPlanned,
                ETag.Encode(order.RowVersion),
                [.. orderLines.Select(line => ToView(line, labels))],
                productionNotes,
                order.CustomerName));
        }

        Dictionary<Guid, WorkshopStockCounts> stock = await StockAsync(connectionId, workshop.Value.LocationId, cancellationToken).ConfigureAwait(false);
        ReservationPlan plan = ShopifyReservationPolicy.Allocate(stock, demands);
        ShopifyReservationView[] reservations = [.. plan.Units
            .Select(item => Reservation(item.Key.OrderKey, item.Key.VariantId, item.Value))
            .OfType<ShopifyReservationView>()
            .OrderBy(item => item.Channel, StringComparer.Ordinal)
            .ThenBy(item => item.OrderId)
            .ThenBy(item => item.VariantId)];
        return new ShopifyPlanningView(
            true,
            null,
            state?.LastSuccessAtUtc,
            state?.LastAttemptAtUtc,
            state?.LastError,
            state?.LastNote,
            views,
            reservations,
            [.. plan.Variants.Values.OrderBy(item => item.VariantId)],
            await AdminOrdersUrlAsync(connectionId, cancellationToken).ConfigureAwait(false));
    }

    // The store's admin orders address, from its validated *.myshopify.com account; null when the account is not of that form.
    private async Task<string?> AdminOrdersUrlAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        string? account = await _dbContext.IntegrationConnections.AsNoTracking()
            .Where(row => row.Id == connectionId)
            .Select(row => row.Account)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        string host = (account ?? string.Empty).Trim().ToLowerInvariant();
        return host.EndsWith(".myshopify.com", StringComparison.Ordinal) && host.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.')
            ? "https://" + host + "/admin/orders"
            : null;
    }

    /// <inheritdoc />
    public Task<Result> SetPlanningShipByAsync(Guid orderId, byte[] expectedRowVersion, DateOnly? shipBy, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        EditOrderAsync(orderId, expectedRowVersion, nowUtc, order => order.PlanningShipBy = shipBy, cancellationToken);

    /// <inheritdoc />
    public Task<Result> SetDuplicateDecisionAsync(Guid orderId, byte[] expectedRowVersion, ShopifyDuplicateDecision decision, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        Enum.IsDefined(decision)
            ? EditOrderAsync(orderId, expectedRowVersion, nowUtc, order => order.DuplicateDecision = decision, cancellationToken)
            : Task.FromResult(Result.Failure(ErrorCode.Validation, "The duplicate decision is not valid."));

    /// <inheritdoc />
    public async Task<Result> SetLineVariantAsync(Guid lineId, byte[] expectedRowVersion, Guid? variantId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        ShopifyOrderLine? line = await _dbContext.ShopifyOrderLines.SingleOrDefaultAsync(row => row.Id == lineId, cancellationToken).ConfigureAwait(false);
        if (line is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The Shopify order line was not found.");
        }

        if (variantId is Guid id && !await _dbContext.ProductVariants.AnyAsync(variant => variant.Id == id, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure(ErrorCode.Validation, "The product was not found.");
        }

        if (!ETag.Matches(line.RowVersion, expectedRowVersion))
        {
            return Result.Failure(ErrorCode.StaleVersion, "The Shopify order line changed. Reload and try again.");
        }

        _dbContext.Entry(line).Property(row => row.RowVersion).OriginalValue = expectedRowVersion;
        line.ManualVariantId = variantId;
        line.UpdatedAtUtc = nowUtc;
        return await SaveEditAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool Refers(string reference, ShopifyOrder order)
    {
        string trimmed = reference.Trim();
        if (string.Equals(trimmed, order.ShopifyOrderId, StringComparison.Ordinal))
        {
            return true;
        }

        int slash = order.ShopifyOrderId.LastIndexOf('/');
        string numericId = slash >= 0 ? order.ShopifyOrderId[(slash + 1)..] : order.ShopifyOrderId;
        string bare = trimmed.TrimStart('#');
        return string.Equals(bare, order.Name.Trim().TrimStart('#'), StringComparison.OrdinalIgnoreCase)
            || string.Equals(bare, numericId, StringComparison.Ordinal);
    }

    private static ShopifyOrderClosure ClosureOf(ShopifyOrderStatus status)
    {
        if (!status.Found)
        {
            return ShopifyOrderClosure.Closed;
        }

        if (status.CancelledAtUtc is not null)
        {
            return ShopifyOrderClosure.Cancelled;
        }

        return string.Equals(status.FulfillmentStatus, "FULFILLED", StringComparison.OrdinalIgnoreCase)
            ? ShopifyOrderClosure.Fulfilled
            : ShopifyOrderClosure.Closed;
    }

    private static void ApplyOrder(ShopifyOrder order, ShopifyOrderSnapshot snapshot, DateTimeOffset nowUtc)
    {
        ShopifyFeedOrder feed = snapshot.Order;
        order.Name = feed.Name;

        // A name Shopify did not return this time (not permitted, or not read) never erases the one already stored.
        order.CustomerName = feed.CustomerName ?? order.CustomerName;
        order.OrderedAtUtc = feed.CreatedAtUtc;
        order.FinancialStatus = feed.FinancialStatus;
        order.FulfillmentStatus = feed.FulfillmentStatus;
        order.Tags = Clip(feed.Tags, 2000);
        order.SourceName = Clip(feed.SourceName, 200);
        order.FulfillByUtc = snapshot.FulfillByUtc;
        order.Location = snapshot.Location;
        order.HoldReason = Clip(snapshot.HoldReason, 500);
        order.Closure = ShopifyOrderClosure.Open;
        order.ClosedAtUtc = null;
        order.LastSeenAtUtc = nowUtc;
        order.UpdatedAtUtc = nowUtc;
    }

    private void ApplyLines(
        ShopifyOrder order,
        IReadOnlyList<ShopifyOrderLineSnapshot> snapshots,
        Dictionary<string, ShopifyOrderLine> existing,
        Dictionary<string, Guid> links,
        DateTimeOffset nowUtc)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < snapshots.Count; index++)
        {
            ShopifyOrderLineSnapshot snapshot = snapshots[index];
            ShopifyFeedLine feed = snapshot.Line;
            if (!seen.Add(feed.LineItemId))
            {
                continue;
            }

            if (!existing.TryGetValue(feed.LineItemId, out ShopifyOrderLine? line))
            {
                line = new ShopifyOrderLine { Id = _ids.NewId(), ShopifyOrderRecordId = order.Id, ShopifyLineItemId = feed.LineItemId, CreatedAtUtc = nowUtc };
                _dbContext.ShopifyOrderLines.Add(line);
            }

            line.Position = index;
            line.Title = Clip(feed.Title, 500) ?? string.Empty;
            line.VariantTitle = Clip(feed.VariantTitle, 500);
            line.Sku = Clip(feed.Sku, 200);
            line.ShopifyVariantId = feed.ShopifyVariantId;
            line.LinkedVariantId = feed.ShopifyVariantId is string variant && links.TryGetValue(variant, out Guid linked) ? linked : null;
            line.CurrentQuantity = Math.Max(0, feed.CurrentQuantity);
            line.RemainingAtWorkshop = Math.Max(0, snapshot.RemainingAtWorkshop);
            line.RemainingElsewhere = Math.Max(0, snapshot.RemainingElsewhere);
            line.UpdatedAtUtc = nowUtc;
        }

        // A line Shopify no longer returns (removed in an order edit) keeps its row and manual match but needs nothing.
        foreach (ShopifyOrderLine removed in existing.Values.Where(line => !seen.Contains(line.ShopifyLineItemId) && (line.CurrentQuantity > 0 || line.RemainingAtWorkshop > 0 || line.RemainingElsewhere > 0)))
        {
            removed.CurrentQuantity = 0;
            removed.RemainingAtWorkshop = 0;
            removed.RemainingElsewhere = 0;
            removed.UpdatedAtUtc = nowUtc;
        }
    }

    private static string? Clip(string? text, int length) => text is null || text.Length <= length ? text : text[..length];

    private static ShopifyPlanningLineView ToView(ShopifyOrderLine line, Dictionary<Guid, VariantLabel> labels)
    {
        VariantLabel? label = line.VariantId is Guid id ? labels.GetValueOrDefault(id) : null;
        return new ShopifyPlanningLineView(
            line.Id, line.Title, line.VariantTitle, line.Sku, line.VariantId, line.ManualVariantId is not null, label?.Name, label?.Sku,
            line.CurrentQuantity, line.RemainingAtWorkshop, line.RemainingElsewhere, ETag.Encode(line.RowVersion));
    }

    private static ShopifyReservationView? Reservation(string key, Guid variantId, int units)
    {
        if (key.StartsWith("shopify:", StringComparison.Ordinal) && Guid.TryParseExact(key["shopify:".Length..], "N", out Guid shopify))
        {
            return new ShopifyReservationView(ShopifyChannel, shopify, variantId, units);
        }

        return key.StartsWith("faire:", StringComparison.Ordinal) && Guid.TryParseExact(key["faire:".Length..], "N", out Guid faire)
            ? new ShopifyReservationView(FaireChannel, faire, variantId, units)
            : null;
    }

    private async Task<Result> EditOrderAsync(Guid orderId, byte[] expectedRowVersion, DateTimeOffset nowUtc, Action<ShopifyOrder> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        ShopifyOrder? order = await _dbContext.ShopifyOrders.SingleOrDefaultAsync(row => row.Id == orderId, cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The Shopify order was not found.");
        }

        if (!ETag.Matches(order.RowVersion, expectedRowVersion))
        {
            return Result.Failure(ErrorCode.StaleVersion, "The Shopify order changed. Reload and try again.");
        }

        _dbContext.Entry(order).Property(row => row.RowVersion).OriginalValue = expectedRowVersion;
        change(order);
        order.UpdatedAtUtc = nowUtc;
        return await SaveEditAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result> SaveEditAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(ErrorCode.StaleVersion, "The Shopify order changed. Reload and try again.");
        }
    }

    private async Task<ShopifyOrderSyncState> StateAsync(Guid connectionId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ShopifyOrderSyncState? state = await _dbContext.ShopifyOrderSyncStates
            .SingleOrDefaultAsync(row => row.ConnectionId == connectionId, cancellationToken)
            .ConfigureAwait(false);
        if (state is null)
        {
            state = new ShopifyOrderSyncState { Id = _ids.NewId(), ConnectionId = connectionId, CreatedAtUtc = nowUtc };
            _dbContext.ShopifyOrderSyncStates.Add(state);
        }

        return state;
    }

    private async Task<Result<(Guid ConnectionId, string LocationId)>> GetWorkshopAsync(CancellationToken cancellationToken)
    {
        Guid? workshopId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        var links = workshopId is Guid workshop
            ? await _dbContext.EntityMappings
                .AsNoTracking()
                .Where(mapping => mapping.OwnerType == LocationOwnerType && mapping.InternalId == workshop)
                .Select(mapping => new { mapping.ConnectionId, mapping.ExternalId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false)
            : [];
        Guid[] connectionIds = [.. links.Select(link => link.ConnectionId).Distinct()];
        if (connectionIds.Length != 1)
        {
            return Result.Failure<(Guid, string)>(ErrorCode.Validation, connectionIds.Length == 0
                ? "Choose the workshop's Shopify location in Settings before Shopify orders can be read."
                : "The workshop is linked to more than one Shopify connection, so Shopify orders cannot be read.");
        }

        string[] locationIds = [.. links.Select(link => link.ExternalId).Distinct(StringComparer.Ordinal)];
        return locationIds.Length == 1
            ? Result.Success((connectionIds[0], locationIds[0]))
            : Result.Failure<(Guid, string)>(ErrorCode.Validation, "The workshop is linked to more than one Shopify location, so Shopify orders cannot be read.");
    }

    private async Task<Dictionary<Guid, WorkshopStockCounts>> StockAsync(Guid connectionId, string locationId, CancellationToken cancellationToken)
    {
        var links = await _dbContext.ShopifyVariantLinks.AsNoTracking()
            .Where(link => link.ConnectionId == connectionId)
            .Select(link => new { link.VariantId, link.ShopifyInventoryItemId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Dictionary<string, ShopifyInventorySnapshot> rows = await _dbContext.ShopifyInventorySnapshots.AsNoTracking()
            .Where(row => row.ConnectionId == connectionId && row.ShopifyLocationId == locationId)
            .ToDictionaryAsync(row => row.ShopifyInventoryItemId, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
        var stock = new Dictionary<Guid, WorkshopStockCounts>();
        foreach (var link in links)
        {
            if (rows.TryGetValue(link.ShopifyInventoryItemId, out ShopifyInventorySnapshot? row))
            {
                stock[link.VariantId] = new WorkshopStockCounts(row.Available, row.Committed, row.OnHand);
            }
        }

        return stock;
    }

    private async Task<Dictionary<Guid, VariantLabel>> LabelsAsync(IEnumerable<Guid> variantIds, CancellationToken cancellationToken)
    {
        Guid[] ids = [.. variantIds.Distinct()];
        if (ids.Length == 0)
        {
            return [];
        }

        return await _dbContext.ProductVariants.AsNoTracking()
            .Where(variant => ids.Contains(variant.Id))
            .Join(_dbContext.Products.AsNoTracking(), variant => variant.ProductId, product => product.Id, (variant, product) => new { variant.Id, variant.Sku, VariantName = variant.Name, ProductName = product.Name })
            .ToDictionaryAsync(
                row => row.Id,
                row => new VariantLabel(string.IsNullOrWhiteSpace(row.VariantName) ? row.ProductName : row.ProductName + " – " + row.VariantName, row.Sku),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed record VariantLabel(string Name, string Sku);
}
