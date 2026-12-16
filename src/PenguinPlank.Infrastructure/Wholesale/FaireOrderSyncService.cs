using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>
/// Synchronizes Faire orders from the Faire Brand API into the local catalog. Orders are matched by OrderNumber and
/// Source='Faire'. New orders are inserted, existing orders are updated. Manual overrides (RetailerNameSetManually,
/// verified line matches, Shopify links) are preserved.
/// </summary>
public sealed partial class FaireOrderSyncService : IFaireOrderSync, IDisposable
{
    private readonly PenguinPlankDbContext _context;
    private readonly IFaireBrandApiClient _apiClient;
    private readonly IIdentifierGenerator _ids;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FaireOrderSyncService> _logger;
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    /// <summary>Creates the sync service.</summary>
    /// <param name="context">The database context.</param>
    /// <param name="apiClient">The Faire Brand API client.</param>
    /// <param name="ids">The identifier generator.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <param name="logger">The logger.</param>
    public FaireOrderSyncService(
        PenguinPlankDbContext context,
        IFaireBrandApiClient apiClient,
        IIdentifierGenerator ids,
        TimeProvider timeProvider,
        ILogger<FaireOrderSyncService> logger)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _context = context;
        _apiClient = apiClient;
        _ids = ids;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Disposes the sync gate.</summary>
    public void Dispose()
    {
        _syncGate.Dispose();
    }

    /// <inheritdoc />
    public async Task<Result<FaireOrderRefreshResult>> RefreshAsync(ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<FaireOrderRefreshResult>(ErrorCode.Forbidden, "Only the owner can refresh Faire orders.");
        }

        return await RefreshInternalAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<Result<FaireOrderRefreshResult>> RefreshScheduledAsync(CancellationToken cancellationToken)
    {
        return RefreshInternalAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<FaireOrderSyncStatus> GetSyncStatusAsync(CancellationToken cancellationToken)
    {
        FaireOrderSyncState? state = await _context.FaireOrderSyncStates
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return new FaireOrderSyncStatus(
            state?.LastSuccessfulSyncUtc,
            state?.LastAttemptUtc,
            state?.LastErrorMessage);
    }

    private async Task<Result<FaireOrderRefreshResult>> RefreshInternalAsync(CancellationToken cancellationToken)
    {
        bool acquired = await _syncGate.WaitAsync(0, cancellationToken).ConfigureAwait(false);
        if (!acquired)
        {
            LogSyncAlreadyRunning();
            return Result.Failure<FaireOrderRefreshResult>(
                ErrorCode.Validation,
                "A Faire order sync is already running. Wait for it to complete.");
        }

        try
        {
            LogSyncStarted();
            DateTimeOffset now = _timeProvider.GetUtcNow();

            Result<IReadOnlyList<FaireApiOrder>> apiResult = await _apiClient.ListOpenOrdersAsync(cancellationToken).ConfigureAwait(false);
            if (apiResult.IsFailure)
            {
                await RecordFailureAsync(apiResult.Error.Message, now, cancellationToken).ConfigureAwait(false);
                return Result.Failure<FaireOrderRefreshResult>(apiResult.Error);
            }

            IReadOnlyList<FaireApiOrder> apiOrders = apiResult.Value;

            (int newCount, int updatedCount) = await ApplyOrdersAsync(apiOrders, now, cancellationToken).ConfigureAwait(false);

            await RecordSuccessAsync(now, cancellationToken).ConfigureAwait(false);

            LogSyncCompleted(newCount, updatedCount);
            return Result.Success(new FaireOrderRefreshResult(newCount, updatedCount));
        }
        catch (Exception exception)
        {
            LogSyncFailed(exception);
            await RecordFailureAsync(exception.Message, _timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            return Result.Failure<FaireOrderRefreshResult>(
                ErrorCode.ShopifySyncFailed,
                "An unexpected error occurred during Faire order sync.");
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task RecordSuccessAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        FaireOrderSyncState state = await GetOrCreateStateAsync(now, cancellationToken).ConfigureAwait(false);
        state.LastSuccessfulSyncUtc = now;
        state.LastAttemptUtc = now;
        state.LastErrorMessage = null;
        state.LastErrorAtUtc = null;
        state.UpdatedAtUtc = now;
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RecordFailureAsync(string errorMessage, DateTimeOffset now, CancellationToken cancellationToken)
    {
        _context.ChangeTracker.Clear();
        FaireOrderSyncState state = await GetOrCreateStateAsync(now, cancellationToken).ConfigureAwait(false);
        state.LastAttemptUtc = now;
        state.LastErrorMessage = errorMessage.Length <= 2000 ? errorMessage : errorMessage[..2000];
        state.LastErrorAtUtc = now;
        state.UpdatedAtUtc = now;
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<FaireOrderSyncState> GetOrCreateStateAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        FaireOrderSyncState? state = await _context.FaireOrderSyncStates
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (state is null)
        {
            state = new FaireOrderSyncState
            {
                Id = _ids.NewId(),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            _context.FaireOrderSyncStates.Add(state);
        }

        return state;
    }

    private async Task<(int NewCount, int UpdatedCount)> ApplyOrdersAsync(
        IReadOnlyList<FaireApiOrder> apiOrders,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string[] orderNumbers = [.. apiOrders.Select(o => o.Token)];

        Dictionary<string, FaireOrder> existingOrders = await _context.FaireOrders
            .Where(order => order.Source == OrderSource.Faire && orderNumbers.Contains(order.OrderNumber))
            .ToDictionaryAsync(order => order.OrderNumber, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        Guid[] existingOrderIds = [.. existingOrders.Values.Select(o => o.Id)];

        Dictionary<Guid, List<FaireOrderLine>> existingLines = (await _context.FaireOrderLines
            .Where(line => existingOrderIds.Contains(line.FaireOrderId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .GroupBy(line => line.FaireOrderId)
            .ToDictionary(group => group.Key, group => group.ToList());

        Dictionary<string, Guid> variantsBySku = await LoadVariantsBySkuAsync(
            apiOrders.SelectMany(o => o.Items).Select(i => i.Sku).OfType<string>().ToArray(),
            cancellationToken).ConfigureAwait(false);

        int newCount = 0;
        int updatedCount = 0;

        foreach (FaireApiOrder apiOrder in apiOrders)
        {
            if (existingOrders.TryGetValue(apiOrder.Token, out FaireOrder? existing))
            {
                bool updated = UpdateExistingOrder(existing, apiOrder, now);
                UpdateExistingLines(existing, apiOrder, existingLines.GetValueOrDefault(existing.Id) ?? [], variantsBySku, now);
                if (updated)
                {
                    updatedCount++;
                }
            }
            else
            {
                CreateNewOrder(apiOrder, variantsBySku, now);
                newCount++;
            }
        }

        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return (newCount, updatedCount);
    }

    private static bool UpdateExistingOrder(FaireOrder existing, FaireApiOrder apiOrder, DateTimeOffset now)
    {
        bool updated = false;

        DateOnly apiShipDate = ParseShipDate(apiOrder.ShipDate) ?? DateOnly.FromDateTime(now.UtcDateTime);
        if (existing.ShipDate != apiShipDate)
        {
            existing.ShipDate = apiShipDate;
            updated = true;
        }

        DateTimeOffset? shippedAt = IsShippedState(apiOrder.State) ? now : null;
        if (existing.ShippedAtUtc != shippedAt && shippedAt is not null)
        {
            existing.ShippedAtUtc = shippedAt;
            updated = true;
        }

        string? apiRetailerName = string.IsNullOrWhiteSpace(apiOrder.Retailer.BusinessName)
            ? null
            : apiOrder.Retailer.BusinessName.Trim();

        if (!existing.RetailerNameSetManually && existing.RetailerName != apiRetailerName)
        {
            existing.RetailerName = apiRetailerName;
            updated = true;
        }

        if (updated)
        {
            existing.UpdatedAtUtc = now;
        }

        return updated;
    }

    private static void UpdateExistingLines(
        FaireOrder order,
        FaireApiOrder apiOrder,
        List<FaireOrderLine> existingLines,
        Dictionary<string, Guid> variantsBySku,
        DateTimeOffset now)
    {
        Dictionary<string, FaireOrderLine> linesBySku = existingLines
            .Where(line => !string.IsNullOrWhiteSpace(line.Sku))
            .ToDictionary(line => line.Sku!.Trim(), StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < apiOrder.Items.Count; i++)
        {
            FaireApiOrderItem item = apiOrder.Items[i];
            string? sku = string.IsNullOrWhiteSpace(item.Sku) ? null : item.Sku.Trim();

            if (sku is not null && linesBySku.TryGetValue(sku, out FaireOrderLine? existingLine))
            {
                bool lineUpdated = false;

                if (existingLine.Quantity != item.Quantity)
                {
                    existingLine.Quantity = item.Quantity;
                    lineUpdated = true;
                }

                decimal unitPrice = item.Price / 100m;
                if (existingLine.UnitPrice != unitPrice)
                {
                    existingLine.UnitPrice = unitPrice;
                    lineUpdated = true;
                }

                if (existingLine.VariantId is null && existingLine.MatchVerifiedAtUtc is null)
                {
                    if (sku is not null && variantsBySku.TryGetValue(sku, out Guid variantId))
                    {
                        existingLine.VariantId = variantId;
                        lineUpdated = true;
                    }
                }

                if (lineUpdated)
                {
                    existingLine.UpdatedAtUtc = now;
                }
            }
        }
    }

    private void CreateNewOrder(
        FaireApiOrder apiOrder,
        Dictionary<string, Guid> variantsBySku,
        DateTimeOffset now)
    {
        DateOnly orderDate = DateOnly.FromDateTime(apiOrder.CreatedAt.UtcDateTime);
        DateOnly shipDate = ParseShipDate(apiOrder.ShipDate) ?? DateOnly.FromDateTime(now.UtcDateTime);
        DateTimeOffset? shippedAt = IsShippedState(apiOrder.State) ? now : null;

        string? retailerName = string.IsNullOrWhiteSpace(apiOrder.Retailer.BusinessName)
            ? null
            : apiOrder.Retailer.BusinessName.Trim();

        var order = new FaireOrder
        {
            Id = _ids.NewId(),
            Source = OrderSource.Faire,
            OrderNumber = apiOrder.Token,
            OrderDate = orderDate,
            ShipDate = shipDate,
            ShippedAtUtc = shippedAt,
            RetailerName = retailerName,
            RetailerNameSetManually = false,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _context.FaireOrders.Add(order);

        for (int i = 0; i < apiOrder.Items.Count; i++)
        {
            FaireApiOrderItem item = apiOrder.Items[i];
            string? sku = string.IsNullOrWhiteSpace(item.Sku) ? null : item.Sku.Trim();
            string description = string.IsNullOrWhiteSpace(item.ProductName)
                ? "Unknown Product"
                : item.ProductName.Trim();

            Guid? variantId = null;
            if (sku is not null && variantsBySku.TryGetValue(sku, out Guid matchedVariantId))
            {
                variantId = matchedVariantId;
            }

            _context.FaireOrderLines.Add(new FaireOrderLine
            {
                Id = _ids.NewId(),
                FaireOrderId = order.Id,
                Position = i,
                Sku = sku,
                Description = description,
                Quantity = item.Quantity,
                UnitPrice = item.Price / 100m,
                VariantId = variantId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
        }
    }

    private async Task<Dictionary<string, Guid>> LoadVariantsBySkuAsync(string[] skus, CancellationToken cancellationToken)
    {
        string[] distinct = [.. skus.Distinct(StringComparer.OrdinalIgnoreCase)];
        if (distinct.Length == 0)
        {
            return new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        }

        var rows = await _context.ProductVariants
            .AsNoTracking()
            .Where(variant => variant.ActiveFlag && distinct.Contains(variant.Sku))
            .Select(variant => new { variant.Id, variant.Sku })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var bySku = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            bySku.TryAdd(row.Sku, row.Id);
        }

        return bySku;
    }

    private static DateOnly? ParseShipDate(string? shipDate)
    {
        if (string.IsNullOrWhiteSpace(shipDate))
        {
            return null;
        }

        if (DateOnly.TryParse(shipDate, out DateOnly parsed))
        {
            return parsed;
        }

        return null;
    }

    private static bool IsShippedState(string state)
    {
        return string.Equals(state, "SHIPPED", StringComparison.OrdinalIgnoreCase);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Faire order sync started.")]
    private partial void LogSyncStarted();

    [LoggerMessage(Level = LogLevel.Information, Message = "Faire order sync completed: {NewCount} new orders, {UpdatedCount} updated orders.")]
    private partial void LogSyncCompleted(int newCount, int updatedCount);

    [LoggerMessage(Level = LogLevel.Error, Message = "Faire order sync failed.")]
    private partial void LogSyncFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Faire order sync is already running.")]
    private partial void LogSyncAlreadyRunning();
}
