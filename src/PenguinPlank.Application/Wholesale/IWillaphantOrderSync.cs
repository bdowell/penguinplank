using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Wholesale;

/// <summary>Boundary for synchronizing Willaphant order emails from IMAP mailbox.</summary>
public interface IWillaphantOrderSync
{
    /// <summary>
    /// Manually refreshes Willaphant orders from the mailbox (Owner-only action).
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sync result with counts, or failure if sync is already running or not configured.</returns>
    Task<Result<WillaphantOrderRefreshResult>> RefreshAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Scheduled automatic refresh called by the hosted service (no authorization check).
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sync result with counts, or failure if sync is already running or not configured.</returns>
    Task<Result<WillaphantOrderRefreshResult>> RefreshScheduledAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gets the current sync status and review queue counts.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sync status.</returns>
    Task<WillaphantOrderSyncStatus> GetSyncStatusAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gets all orders awaiting manual review and unparseable emails.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The list of review items and unparseable emails.</returns>
    Task<WillaphantReviewQueueResult> GetReviewQueueAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Confirms and imports a review queue item with manually resolved SKU mappings.
    /// </summary>
    /// <param name="reviewItemId">The ID of the review item to confirm.</param>
    /// <param name="lineVariantMappings">Map of line position (1-indexed) to selected ProductVariant.Id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success if imported, or failure if the review item was not found or import failed.</returns>
    Task<Result<Guid>> ConfirmReviewItemAsync(
        Guid reviewItemId,
        IReadOnlyDictionary<int, Guid> lineVariantMappings,
        CancellationToken cancellationToken);

    /// <summary>
    /// Discards a review item without importing the order.
    /// </summary>
    /// <param name="reviewItemId">The ID of the review item to discard.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success result if discarded, or failure if not found.</returns>
    Task<Result> DiscardReviewItemAsync(Guid reviewItemId, CancellationToken cancellationToken);

    /// <summary>
    /// Retries parsing an unparseable email by refetching from the mailbox.
    /// Validates that mailbox UIDVALIDITY and UID still match before attempting retry.
    /// If the message is no longer available, removes the unparseable reference gracefully.
    /// </summary>
    /// <param name="unparseableId">The ID of the UnparseableEmailReference to retry.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success if the message was refetched and parsed successfully, or failure with specific reason.</returns>
    Task<Result> RetryUnparseableAsync(Guid unparseableId, CancellationToken cancellationToken);
}
