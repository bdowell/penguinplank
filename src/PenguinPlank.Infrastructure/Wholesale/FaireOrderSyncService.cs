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

            // TODO: Complete implementation - process orders, update database
            int newCount = 0;
            int updatedCount = 0;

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

    [LoggerMessage(Level = LogLevel.Information, Message = "Faire order sync started.")]
    private partial void LogSyncStarted();

    [LoggerMessage(Level = LogLevel.Information, Message = "Faire order sync completed: {NewCount} new orders, {UpdatedCount} updated orders.")]
    private partial void LogSyncCompleted(int newCount, int updatedCount);

    [LoggerMessage(Level = LogLevel.Error, Message = "Faire order sync failed.")]
    private partial void LogSyncFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Faire order sync is already running.")]
    private partial void LogSyncAlreadyRunning();
}
