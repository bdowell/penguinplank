using PenguinPlank.Contracts.Wholesale;

namespace PenguinPlank.Web.Api;

/// <summary>
/// API client for Willaphant email order operations.
/// </summary>
public interface IWillaphantOrderApiClient
{
    /// <summary>
    /// Parses a pasted Willaphant email and returns the extracted order with SKU match status.
    /// </summary>
    /// <param name="emailBody">The HTML or plain text email body to parse.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Preview of the parsed order with match status for each line.</returns>
    Task<ApiResult<WillaphantOrderPreviewResponse>> ParseEmailAsync(
        string emailBody,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Imports a parsed Willaphant order with resolved SKU mappings.
    /// </summary>
    /// <param name="order">The parsed order data.</param>
    /// <param name="lineVariantIds">Map of line position to selected ProductVariant.Id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Import result indicating whether this was a new order or a duplicate.</returns>
    Task<ApiResult<WillaphantOrderImportResponse>> ImportOrderAsync(
        WillaphantOrderData order,
        IReadOnlyDictionary<int, Guid> lineVariantIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Triggers a Willaphant mailbox sync to import new orders.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Sync result with order counts and status.</returns>
    Task<ApiResult<WillaphantOrderRefreshResponse>> RefreshAsync(
        CancellationToken cancellationToken = default);
    /// <summary>
    /// Gets the current Willaphant mailbox synchronization status.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Sync status including last sync time, error message, and review queue count.</returns>
    Task<ApiResult<WillaphantSyncStatusResponse>> GetSyncStatusAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the list of orders and unparseable emails awaiting manual review.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Review queue with orders and unparseable emails.</returns>
    Task<ApiResult<WillaphantReviewQueueResponse>> GetReviewQueueAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Confirms and imports a review queue item with manually resolved SKU mappings.
    /// </summary>
    /// <param name="reviewItemId">The ID of the review item to confirm.</param>
    /// <param name="lineVariantMappings">Map of line position to selected ProductVariant.Id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Import result indicating the order was imported from the review queue.</returns>
    Task<ApiResult<WillaphantOrderImportResponse>> ConfirmReviewItemAsync(
        Guid reviewItemId,
        IReadOnlyDictionary<int, Guid> lineVariantMappings,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Discards a review item without importing the order.
    /// </summary>
    /// <param name="reviewItemId">The ID of the review item to discard.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success result if discarded, or failure if not found.</returns>
    Task<ApiResult> DiscardReviewItemAsync(
        Guid reviewItemId,
        CancellationToken cancellationToken = default);
    /// <summary>
    /// Retries parsing an unparseable email by refetching from the mailbox.
    /// </summary>
    /// <param name="unparseableEmailId">The ID of the unparseable email reference to retry.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success result if the email was processed, or failure with specific reason.</returns>
    Task<ApiResult> RetryUnparseableAsync(
        Guid unparseableEmailId,
        CancellationToken cancellationToken = default);
}