using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>Service for synchronizing Willaphant order emails from IMAP mailbox.</summary>
public sealed partial class WillaphantOrderSyncService : IWillaphantOrderSync, IDisposable
{
    private readonly PenguinPlankDbContext _context;
    private readonly IWillaphantImapClient _imapClient;
    private readonly IWillaphantEmailParser _parser;
    private readonly ICatalogSkuMatcher _skuMatcher;
    private readonly IOrderImporter _orderImporter;
    private readonly WillaphantImapOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WillaphantOrderSyncService> _logger;
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    public WillaphantOrderSyncService(
        PenguinPlankDbContext context,
        IWillaphantImapClient imapClient,
        IWillaphantEmailParser parser,
        ICatalogSkuMatcher skuMatcher,
        IOrderImporter orderImporter,
        IOptions<WillaphantImapOptions> options,
        TimeProvider timeProvider,
        ILogger<WillaphantOrderSyncService> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _imapClient = imapClient ?? throw new ArgumentNullException(nameof(imapClient));
        _parser = parser ?? throw new ArgumentNullException(nameof(parser));
        _skuMatcher = skuMatcher ?? throw new ArgumentNullException(nameof(skuMatcher));
        _orderImporter = orderImporter ?? throw new ArgumentNullException(nameof(orderImporter));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<Result<WillaphantOrderRefreshResult>> RefreshAsync(CancellationToken cancellationToken)
    {
        return RefreshInternalAsync(cancellationToken);
    }
        
        public Task<Result<WillaphantOrderRefreshResult>> RefreshScheduledAsync(CancellationToken cancellationToken)
    {
        return RefreshInternalAsync(cancellationToken);
    }

    public async Task<WillaphantOrderSyncStatus> GetSyncStatusAsync(CancellationToken cancellationToken)
    {
        WillaphantOrderSyncState? state = await _context.WillaphantOrderSyncStates
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        int reviewQueueCount = await _context.WillaphantOrderReviews
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        int unparseableCount = await _context.UnparseableEmailReferences
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        return new WillaphantOrderSyncStatus(
            state?.LastSuccessfulSyncUtc,
            state?.LastAttemptUtc,
            state?.LastErrorMessage,
            reviewQueueCount,
            unparseableCount);
    }

    public void Dispose()
    {
        _syncGate.Dispose();
    }

    private async Task<Result<WillaphantOrderRefreshResult>> RefreshInternalAsync(CancellationToken cancellationToken)
    {
        bool acquired = await _syncGate.WaitAsync(0, cancellationToken).ConfigureAwait(false);
        if (!acquired)
        {
            LogSyncAlreadyRunning();
            return Result.Failure<WillaphantOrderRefreshResult>(ErrorCode.Validation, "A Willaphant order sync is already in progress.");
        }

        try
        {
            return await ExecuteSyncAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task<Result<WillaphantOrderRefreshResult>> ExecuteSyncAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        int newOrders = 0;
        int reviewQueued = 0;
        int failedCount = 0;

        try
        {
            await UpdateSyncStateAsync(lastAttempt: now, cancellationToken: cancellationToken).ConfigureAwait(false);

            Result connectResult = await _imapClient.ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!connectResult.IsSuccess)
            {
                string errorMessage = $"IMAP connection failed: {connectResult.Error.Message}";
                await RecordSyncErrorAsync(errorMessage, now, cancellationToken).ConfigureAwait(false);
                return Result.Failure<WillaphantOrderRefreshResult>(ErrorCode.ShopifySyncFailed, errorMessage);
            }

            Result<long> uidValidityResult = await _imapClient.GetUidValidityAsync(cancellationToken).ConfigureAwait(false);
            if (!uidValidityResult.IsSuccess)
            {
                await _imapClient.DisconnectAsync(cancellationToken).ConfigureAwait(false);
                string errorMessage = $"UIDVALIDITY fetch failed: {uidValidityResult.Error.Message}";
                await RecordSyncErrorAsync(errorMessage, now, cancellationToken).ConfigureAwait(false);
                return Result.Failure<WillaphantOrderRefreshResult>(ErrorCode.ShopifySyncFailed, errorMessage);
            }

            long currentUidValidity = uidValidityResult.Value;
            await HandleUidValidityChangeAsync(currentUidValidity, cancellationToken).ConfigureAwait(false);

            Result<IReadOnlyList<uint>> uidsResult = await _imapClient.FetchUnreadWillaphantUidsAsync(cancellationToken).ConfigureAwait(false);
            if (!uidsResult.IsSuccess)
            {
                await _imapClient.DisconnectAsync(cancellationToken).ConfigureAwait(false);
                string errorMessage = $"Message UID fetch failed: {uidsResult.Error.Message}";
                await RecordSyncErrorAsync(errorMessage, now, cancellationToken).ConfigureAwait(false);
                return Result.Failure<WillaphantOrderRefreshResult>(ErrorCode.ShopifySyncFailed, errorMessage);
            }

            IReadOnlyList<uint> unreadUids = uidsResult.Value;
            HashSet<uint> processedUids = await GetProcessedUidsAsync(currentUidValidity, cancellationToken).ConfigureAwait(false);
            List<uint> newUids = unreadUids.Where(uid => !processedUids.Contains(uid)).ToList();

            LogFetchedMessages(unreadUids.Count, newUids.Count);

            foreach (uint uid in newUids)
            {
                Result<string> bodyResult = await _imapClient.FetchMessageBodyAsync(uid, cancellationToken).ConfigureAwait(false);
                if (!bodyResult.IsSuccess)
                {
                    LogMessageFetchFailed(uid, bodyResult.Error.Message);
                    failedCount++;
                    continue;
                }

                Result<ParsedWillaphantOrder> parseResult = await _parser.ParseEmailAsync(bodyResult.Value, cancellationToken).ConfigureAwait(false);
                if (!parseResult.IsSuccess)
                {
                    LogEmailUnparseable(uid, parseResult.Error.Message);
                    failedCount++;
                    await MarkMessageProcessedAsync(uid, currentUidValidity, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                ParsedWillaphantOrder order = parseResult.Value;
                MatchResult matchResult = await _skuMatcher.MatchLinesToCatalogAsync(order.LineItems, cancellationToken).ConfigureAwait(false);

                if (matchResult.UnmatchedReasons.Count > 0)
                {
                    LogOrderQueuedForReview(order.OrderNumber);
                    reviewQueued++;
                    await MarkMessageProcessedAsync(uid, currentUidValidity, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                // Import order (OrderImporter handles its own transaction)
                Result<ImportOrderResult> importResult = await _orderImporter.ImportOrderAsync(
                    order,
                    matchResult,
                    cancellationToken).ConfigureAwait(false);

                if (importResult.IsFailure)
                {
                    LogOrderImportFailed(order.OrderNumber, importResult.Error.Message);
                    failedCount++;
                    // Don't mark as processed if import failed - allow retry
                    continue;
                }

                // Mark message as processed after successful import
                await MarkMessageProcessedAsync(uid, currentUidValidity, cancellationToken).ConfigureAwait(false);

                if (importResult.Value.WasNewOrder)
                {
                    LogOrderImported(order.OrderNumber, importResult.Value.OrderId);
                    newOrders++;
                }
                else
                {
                    LogOrderSkipped(order.OrderNumber);
                }
            }

            await _imapClient.DisconnectAsync(cancellationToken).ConfigureAwait(false);
            await UpdateSyncStateAsync(lastSuccess: now, clearError: true, uidValidity: currentUidValidity, cancellationToken: cancellationToken).ConfigureAwait(false);

            var result = new WillaphantOrderRefreshResult(newOrders, 0, reviewQueued, failedCount);
            LogSyncCompleted(newOrders, reviewQueued, failedCount);
            return Result.Success(result);
        }
        catch (Exception ex)
        {
            LogSyncException(ex);
            await RecordSyncErrorAsync($"Unexpected error: {ex.Message}", now, cancellationToken).ConfigureAwait(false);
            return Result.Failure<WillaphantOrderRefreshResult>(ErrorCode.ShopifySyncFailed, $"Willaphant order sync failed: {ex.Message}");
        }
    }

    private async Task HandleUidValidityChangeAsync(long currentUidValidity, CancellationToken cancellationToken)
    {
        WillaphantOrderSyncState? state = await _context.WillaphantOrderSyncStates.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        if (state is null)
        {
            state = new WillaphantOrderSyncState
            {
                Id = Guid.NewGuid(),
                LastMailboxUidValidity = currentUidValidity
            };
            _context.WillaphantOrderSyncStates.Add(state);
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (state.LastMailboxUidValidity.HasValue && state.LastMailboxUidValidity.Value != currentUidValidity)
        {
            LogUidValidityChanged(state.LastMailboxUidValidity.Value, currentUidValidity);
            List<WillaphantProcessedMessage> oldMessages = await _context.WillaphantProcessedMessages
                .Where(m => m.MailboxUidValidity == state.LastMailboxUidValidity.Value)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            _context.WillaphantProcessedMessages.RemoveRange(oldMessages);
            state.LastMailboxUidValidity = currentUidValidity;
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<HashSet<uint>> GetProcessedUidsAsync(long uidValidity, CancellationToken cancellationToken)
    {
        List<uint> processed = await _context.WillaphantProcessedMessages
            .AsNoTracking()
            .Where(m => m.MailboxUidValidity == uidValidity)
            .Select(m => m.MessageUid)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new HashSet<uint>(processed);
    }

    private async Task MarkMessageProcessedAsync(uint uid, long uidValidity, CancellationToken cancellationToken)
    {
        var processed = new WillaphantProcessedMessage
        {
            Id = Guid.NewGuid(),
            MailboxUidValidity = uidValidity,
            MessageUid = uid,
            ProcessedAtUtc = _timeProvider.GetUtcNow()
        };
        _context.WillaphantProcessedMessages.Add(processed);
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<int> MarkMessageProcessedInTransactionAsync(uint uid, long uidValidity, CancellationToken cancellationToken)
    {
        var processed = new WillaphantProcessedMessage
        {
            Id = Guid.NewGuid(),
            MailboxUidValidity = uidValidity,
            MessageUid = uid,
            ProcessedAtUtc = _timeProvider.GetUtcNow()
        };
        _context.WillaphantProcessedMessages.Add(processed);
        return await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task UpdateSyncStateAsync(DateTimeOffset? lastSuccess = null, DateTimeOffset? lastAttempt = null, bool clearError = false, long? uidValidity = null, CancellationToken cancellationToken = default)
    {
        WillaphantOrderSyncState? state = await _context.WillaphantOrderSyncStates.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            state = new WillaphantOrderSyncState { Id = Guid.NewGuid() };
            _context.WillaphantOrderSyncStates.Add(state);
        }

        if (lastSuccess.HasValue)
        {
            state.LastSuccessfulSyncUtc = lastSuccess.Value;
        }

        if (lastAttempt.HasValue)
        {
            state.LastAttemptUtc = lastAttempt.Value;
        }

        if (clearError)
        {
            state.LastErrorMessage = null;
            state.LastErrorAtUtc = null;
        }

        if (uidValidity.HasValue)
        {
            state.LastMailboxUidValidity = uidValidity.Value;
        }

        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RecordSyncErrorAsync(string errorMessage, DateTimeOffset errorTime, CancellationToken cancellationToken)
    {
        WillaphantOrderSyncState? state = await _context.WillaphantOrderSyncStates.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            state = new WillaphantOrderSyncState { Id = Guid.NewGuid() };
            _context.WillaphantOrderSyncStates.Add(state);
        }

        state.LastErrorMessage = errorMessage;
        state.LastErrorAtUtc = errorTime;
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A Willaphant order sync is already in progress.")]
    private partial void LogSyncAlreadyRunning();

    [LoggerMessage(Level = LogLevel.Information, Message = "Fetched {TotalCount} unread messages, {NewCount} not yet processed.")]
    private partial void LogFetchedMessages(int totalCount, int newCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "UIDVALIDITY changed from {OldValue} to {NewValue}. Clearing processed message cache.")]
    private partial void LogUidValidityChanged(long oldValue, long newValue);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to fetch message UID {Uid}: {Error}")]
    private partial void LogMessageFetchFailed(uint uid, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email UID {Uid} is unparseable: {Reason}")]
    private partial void LogEmailUnparseable(uint uid, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Order {OrderNumber} queued for manual review.")]
    private partial void LogOrderQueuedForReview(string orderNumber);

    [LoggerMessage(Level = LogLevel.Information, Message = "Order {OrderNumber} imported as {OrderId}.")]
    private partial void LogOrderImported(string orderNumber, Guid orderId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Order {OrderNumber} skipped (already imported).")]
    private partial void LogOrderSkipped(string orderNumber);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Order {OrderNumber} failed to import: {Error}")]
    private partial void LogOrderImportFailed(string orderNumber, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Willaphant sync completed: {NewOrders} new, {ReviewQueued} queued, {FailedCount} failed.")]
    private partial void LogSyncCompleted(int newOrders, int reviewQueued, int failedCount);

    [LoggerMessage(Level = LogLevel.Error, Message = "Willaphant order sync threw an exception.")]
    private partial void LogSyncException(Exception exception);
}




