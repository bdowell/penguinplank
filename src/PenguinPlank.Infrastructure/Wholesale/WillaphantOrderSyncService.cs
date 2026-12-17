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

    public async Task<WillaphantReviewQueueResult> GetReviewQueueAsync(CancellationToken cancellationToken)
    {
        List<WillaphantOrderReview> reviewOrders = await _context.WillaphantOrderReviews
            .AsNoTracking()
            .OrderBy(r => r.ReceivedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<UnparseableEmailReference> unparseableEmails = await _context.UnparseableEmailReferences
            .AsNoTracking()
            .OrderBy(e => e.ReceivedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WillaphantReviewItem> reviewItems = reviewOrders.Select(r =>
        {
            List<WillaphantReviewLineItem> lineItems = System.Text.Json.JsonSerializer.Deserialize<List<ParsedWillaphantLineItem>>(r.LineItemsJson)
                ?.Select(line => new WillaphantReviewLineItem(
                    line.Position,
                    line.Sku,
                    line.Description,
                    line.Quantity,
                    line.UnitPrice,
                    null, // MatchedVariantId - will be resolved by SKU matcher in UI
                    null)) // MatchStatus - will be resolved by SKU matcher in UI
                .ToList() ?? new List<WillaphantReviewLineItem>();

            return new WillaphantReviewItem(
                r.Id,
                r.OrderNumber,
                r.OrderDate,
                r.ShipDate,
                r.RetailerName,
                lineItems,
                r.FailureReason,
                r.ReceivedAtUtc);
        }).ToList();

        List<UnparseableEmailItem> unparseableItems = unparseableEmails.Select(e =>
            new UnparseableEmailItem(
                e.Id,
                e.MailboxUidValidity,
                e.MessageUid,
                e.SubjectLine,
                e.FailureReason,
                e.ReceivedAtUtc))
            .ToList();

        return new WillaphantReviewQueueResult(reviewItems, unparseableItems);
    }

    public async Task<Result<Guid>> ConfirmReviewItemAsync(
        Guid reviewItemId,
        IReadOnlyDictionary<int, Guid> lineVariantMappings,
        CancellationToken cancellationToken)
    {
        // Fetch the review item
        WillaphantOrderReview? reviewItem = await _context.WillaphantOrderReviews
            .FirstOrDefaultAsync(r => r.Id == reviewItemId, cancellationToken)
            .ConfigureAwait(false);

        if (reviewItem is null)
        {
            LogReviewItemNotFound(reviewItemId);
            return Result.Failure<Guid>(ErrorCode.NotFound, "Review item not found.");
        }

        // Deserialize line items
        List<ParsedWillaphantLineItem>? parsedLines = System.Text.Json.JsonSerializer.Deserialize<List<ParsedWillaphantLineItem>>(reviewItem.LineItemsJson);
        if (parsedLines is null || parsedLines.Count == 0)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "Review item has no line items.");
        }

        // Build the parsed order
        var order = new ParsedWillaphantOrder(
            reviewItem.OrderNumber,
            reviewItem.OrderDate,
            reviewItem.ShipDate,
            reviewItem.RetailerName,
            parsedLines);

        // Build match result from provided mappings
        var matchedLines = new Dictionary<int, Guid>();
        var unmatchedReasons = new Dictionary<int, string>();

        foreach (ParsedWillaphantLineItem line in parsedLines)
        {
            if (lineVariantMappings.TryGetValue(line.Position, out Guid variantId))
            {
                matchedLines[line.Position] = variantId;
            }
            else
            {
                unmatchedReasons[line.Position] = "No variant selected";
            }
        }

        // Validate all lines are mapped
        if (unmatchedReasons.Count > 0)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "All line items must have a variant mapping.");
        }

        var matchResult = new MatchResult(matchedLines, unmatchedReasons);

        // Import the order
        Result<ImportOrderResult> importResult = await _orderImporter.ImportOrderAsync(
            order,
            matchResult,
            cancellationToken).ConfigureAwait(false);

        if (importResult.IsFailure)
        {
            LogReviewItemImportFailed(reviewItemId, reviewItem.OrderNumber, importResult.Error.Message);
            return Result.Failure<Guid>(importResult.Error.Code, importResult.Error.Message);
        }

        // Remove from review queue
        _context.WillaphantOrderReviews.Remove(reviewItem);
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        LogReviewItemConfirmed(reviewItemId, reviewItem.OrderNumber, importResult.Value.OrderId);
        return Result.Success(importResult.Value.OrderId);
    }

    public async Task<Result> DiscardReviewItemAsync(Guid reviewItemId, CancellationToken cancellationToken)
    {
        WillaphantOrderReview? reviewItem = await _context.WillaphantOrderReviews
            .FirstOrDefaultAsync(r => r.Id == reviewItemId, cancellationToken)
            .ConfigureAwait(false);

        if (reviewItem is null)
        {
            LogReviewItemNotFound(reviewItemId);
            return Result.Failure(ErrorCode.NotFound, "Review item not found.");
        }

        _context.WillaphantOrderReviews.Remove(reviewItem);
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        LogReviewItemDiscarded(reviewItem.OrderNumber);
        return Result.Success();
    }

    public async Task<Result> RetryUnparseableAsync(Guid unparseableId, CancellationToken cancellationToken)
    {
        // Fetch the unparseable email reference
        UnparseableEmailReference? reference = await _context.UnparseableEmailReferences
            .FirstOrDefaultAsync(e => e.Id == unparseableId, cancellationToken)
            .ConfigureAwait(false);

        if (reference is null)
        {
            LogUnparseableNotFound(unparseableId);
            return Result.Failure(ErrorCode.NotFound, "Unparseable email reference not found.");
        }

        // Get the current sync state to check UIDVALIDITY
        WillaphantOrderSyncState? state = await _context.WillaphantOrderSyncStates
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        // Validate UIDVALIDITY match
        if (state is null || !state.LastMailboxUidValidity.HasValue)
        {
            LogUnparseableRetryNoSyncState(unparseableId);
            await RemoveUnparseableReferenceAsync(reference, cancellationToken).ConfigureAwait(false);
            return Result.Failure(ErrorCode.Validation, "Mailbox has not been synchronized yet. Message may no longer be available.");
        }

        if (state.LastMailboxUidValidity.Value != reference.MailboxUidValidity)
        {
            LogUnparseableRetryUidValidityMismatch(unparseableId, reference.MailboxUidValidity, state.LastMailboxUidValidity.Value);
            await RemoveUnparseableReferenceAsync(reference, cancellationToken).ConfigureAwait(false);
            return Result.Failure(ErrorCode.Validation, "Mailbox was reset and message is no longer available. Use manual paste fallback.");
        }

        // Connect to IMAP and attempt to refetch the message
        Result connectResult = await _imapClient.ConnectAsync(cancellationToken).ConfigureAwait(false);
        if (!connectResult.IsSuccess)
        {
            LogUnparseableRetryConnectionFailed(unparseableId, connectResult.Error.Message);
            return Result.Failure(ErrorCode.ShopifySyncFailed, $"IMAP connection failed: {connectResult.Error.Message}");
        }

        try
        {
            // Verify current UIDVALIDITY still matches
            Result<long> uidValidityResult = await _imapClient.GetUidValidityAsync(cancellationToken).ConfigureAwait(false);
            if (!uidValidityResult.IsSuccess)
            {
                LogUnparseableRetryUidValidityCheckFailed(unparseableId, uidValidityResult.Error.Message);
                return Result.Failure(ErrorCode.ShopifySyncFailed, $"Unable to verify mailbox state: {uidValidityResult.Error.Message}");
            }

            if (uidValidityResult.Value != reference.MailboxUidValidity)
            {
                LogUnparseableRetryUidValidityMismatch(unparseableId, reference.MailboxUidValidity, uidValidityResult.Value);
                await RemoveUnparseableReferenceAsync(reference, cancellationToken).ConfigureAwait(false);
                return Result.Failure(ErrorCode.Validation, "Mailbox was reset and message is no longer available. Use manual paste fallback.");
            }

            // Fetch the message body
            Result<string> bodyResult = await _imapClient.FetchMessageBodyAsync(reference.MessageUid, cancellationToken).ConfigureAwait(false);
            if (!bodyResult.IsSuccess)
            {
                LogUnparseableRetryMessageNotFound(unparseableId, reference.MessageUid, bodyResult.Error.Message);
                await RemoveUnparseableReferenceAsync(reference, cancellationToken).ConfigureAwait(false);
                return Result.Failure(ErrorCode.NotFound, "Message no longer available in mailbox. Use manual paste fallback.");
            }

            // Attempt to parse the message
            Result<ParsedWillaphantOrder> parseResult = await _parser.ParseEmailAsync(bodyResult.Value, cancellationToken).ConfigureAwait(false);
            if (!parseResult.IsSuccess)
            {
                LogUnparseableRetryParseFailed(unparseableId, parseResult.Error.Message);
                // Keep the reference since it's still unparseable
                return Result.Failure(ErrorCode.Validation, $"Email is still unparseable: {parseResult.Error.Message}. Use manual paste fallback.");
            }

            ParsedWillaphantOrder order = parseResult.Value;

            // Match SKUs to catalog
            MatchResult matchResult = await _skuMatcher.MatchLinesToCatalogAsync(order.LineItems, cancellationToken).ConfigureAwait(false);

            // If there are unmatched lines, queue for review
            if (matchResult.UnmatchedReasons.Count > 0)
            {
                string failureReason = string.Join("; ", matchResult.UnmatchedReasons.Select(kvp => $"Line {kvp.Key}: {kvp.Value}"));
                
                var reviewItem = new WillaphantOrderReview
                {
                    Id = Guid.NewGuid(),
                    OrderNumber = order.OrderNumber,
                    OrderDate = order.OrderDate,
                    ShipDate = order.ShipDate,
                    RetailerName = order.RetailerName,
                    LineItemsJson = System.Text.Json.JsonSerializer.Serialize(
                        order.LineItems.Select(line => new ParsedWillaphantLineItem(
                            line.Position,
                            line.Sku,
                            line.Description,
                            line.Quantity,
                            line.UnitPrice)).ToList()),
                    FailureReason = failureReason,
                    ReceivedAtUtc = reference.ReceivedAtUtc,
                    Version = 1
                };

                _context.WillaphantOrderReviews.Add(reviewItem);
                _context.UnparseableEmailReferences.Remove(reference);
                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                LogUnparseableRetryQueuedForReview(unparseableId, order.OrderNumber);
                return Result.Success($"Order {order.OrderNumber} parsed successfully but has unmatched SKUs. Queued for manual review.");
            }

            // Import the order
            Result<ImportOrderResult> importResult = await _orderImporter.ImportOrderAsync(
                order,
                matchResult,
                cancellationToken).ConfigureAwait(false);

            if (importResult.IsFailure)
            {
                LogUnparseableRetryImportFailed(unparseableId, order.OrderNumber, importResult.Error.Message);
                return Result.Failure(importResult.Error.Code, $"Order import failed: {importResult.Error.Message}");
            }

            // Success! Remove the unparseable reference
            _context.UnparseableEmailReferences.Remove(reference);
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            LogUnparseableRetrySuccess(unparseableId, order.OrderNumber, importResult.Value.OrderId);
            return Result.Success(importResult.Value.WasNewOrder 
                ? $"Order {order.OrderNumber} successfully imported."
                : $"Order {order.OrderNumber} was already imported.");
        }
        finally
        {
            await _imapClient.DisconnectAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        _syncGate.Dispose();
    }

    private async Task RemoveUnparseableReferenceAsync(UnparseableEmailReference reference, CancellationToken cancellationToken)
    {
        _context.UnparseableEmailReferences.Remove(reference);
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Review item {ReviewItemId} not found.")]
    private partial void LogReviewItemNotFound(Guid reviewItemId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Review item {ReviewItemId} (Order {OrderNumber}) failed to import: {Error}")]
    private partial void LogReviewItemImportFailed(Guid reviewItemId, string orderNumber, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Review item {ReviewItemId} (Order {OrderNumber}) confirmed and imported as {OrderId}.")]
    private partial void LogReviewItemConfirmed(Guid reviewItemId, string orderNumber, Guid orderId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Review item for order {OrderNumber} was discarded.")]
    private partial void LogReviewItemDiscarded(string orderNumber);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unparseable email reference {UnparseableId} not found.")]
    private partial void LogUnparseableNotFound(Guid unparseableId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unparseable email {UnparseableId} retry failed: no sync state available.")]
    private partial void LogUnparseableRetryNoSyncState(Guid unparseableId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unparseable email {UnparseableId} retry failed: UIDVALIDITY mismatch (expected {Expected}, current {Current}).")]
    private partial void LogUnparseableRetryUidValidityMismatch(Guid unparseableId, long expected, long current);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unparseable email {UnparseableId} retry failed: IMAP connection error: {Error}")]
    private partial void LogUnparseableRetryConnectionFailed(Guid unparseableId, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unparseable email {UnparseableId} retry failed: UIDVALIDITY check error: {Error}")]
    private partial void LogUnparseableRetryUidValidityCheckFailed(Guid unparseableId, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unparseable email {UnparseableId} retry failed: message UID {MessageUid} not found: {Error}")]
    private partial void LogUnparseableRetryMessageNotFound(Guid unparseableId, uint messageUid, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unparseable email {UnparseableId} retry: still unparseable: {Error}")]
    private partial void LogUnparseableRetryParseFailed(Guid unparseableId, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Unparseable email {UnparseableId} parsed as Order {OrderNumber}, queued for review.")]
    private partial void LogUnparseableRetryQueuedForReview(Guid unparseableId, string orderNumber);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unparseable email {UnparseableId} retry: Order {OrderNumber} import failed: {Error}")]
    private partial void LogUnparseableRetryImportFailed(Guid unparseableId, string orderNumber, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Unparseable email {UnparseableId} successfully retried: Order {OrderNumber} imported as {OrderId}.")]
    private partial void LogUnparseableRetrySuccess(Guid unparseableId, string orderNumber, Guid orderId);
}




