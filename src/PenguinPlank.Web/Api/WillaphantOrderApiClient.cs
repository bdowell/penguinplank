using PenguinPlank.Contracts.Wholesale;

namespace PenguinPlank.Web.Api;

/// <summary>
/// Default <see cref="IWillaphantOrderApiClient"/> over <see cref="ApiRequestSender"/>.
/// </summary>
public sealed class WillaphantOrderApiClient : IWillaphantOrderApiClient
{
    private const string WillaphantOrders = "api/v1/willaphant-orders";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public WillaphantOrderApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<WillaphantOrderPreviewResponse>> ParseEmailAsync(
        string emailBody,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(emailBody);
        var request = new WillaphantEmailParseRequest(emailBody);
        return _sender.SendAsync<WillaphantEmailParseRequest, WillaphantOrderPreviewResponse>(
            HttpMethod.Post,
            $"{WillaphantOrders}/parse",
            request,
            ifMatch: null,
            idempotencyKey: null,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<WillaphantOrderImportResponse>> ImportOrderAsync(
        WillaphantOrderData order,
        IReadOnlyDictionary<int, Guid> lineVariantIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(lineVariantIds);

        var request = new WillaphantOrderImportRequest(order, lineVariantIds);
        return _sender.SendAsync<WillaphantOrderImportRequest, WillaphantOrderImportResponse>(
            HttpMethod.Post,
            $"{WillaphantOrders}/import",
            request,
            ifMatch: null,
            idempotencyKey: null,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<WillaphantOrderRefreshResponse>> RefreshAsync(
        CancellationToken cancellationToken = default)
    {
        return _sender.SendAsync<object?, WillaphantOrderRefreshResponse>(
            HttpMethod.Post,
            $"{WillaphantOrders}/sync",
            body: null,
            ifMatch: null,
            idempotencyKey: null,
            cancellationToken);
    }
    /// <inheritdoc />
    public Task<ApiResult<WillaphantSyncStatusResponse>> GetSyncStatusAsync(
        CancellationToken cancellationToken = default) =>
        _sender.GetAsync<WillaphantSyncStatusResponse>(
            $"{WillaphantOrders}/sync-status",
            cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<WillaphantReviewQueueResponse>> GetReviewQueueAsync(
        CancellationToken cancellationToken = default) =>
        _sender.GetAsync<WillaphantReviewQueueResponse>(
            $"{WillaphantOrders}/review-queue",
            cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<WillaphantOrderImportResponse>> ConfirmReviewItemAsync(
        Guid reviewItemId,
        IReadOnlyDictionary<int, Guid> lineVariantMappings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lineVariantMappings);

        var request = new WillaphantConfirmReviewRequest(reviewItemId, lineVariantMappings);
        return _sender.SendAsync<WillaphantConfirmReviewRequest, WillaphantOrderImportResponse>(
            HttpMethod.Post,
            $"{WillaphantOrders}/confirm-review",
            request,
            ifMatch: null,
            idempotencyKey: null,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> DiscardReviewItemAsync(
        Guid reviewItemId,
        CancellationToken cancellationToken = default)
    {
        return _sender.SendAsync(
            HttpMethod.Delete,
            $"{WillaphantOrders}/review-queue/{reviewItemId}",
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> RetryUnparseableAsync(
        Guid unparseableEmailId,
        CancellationToken cancellationToken = default)
    {
        return _sender.SendAsync(
            HttpMethod.Post,
            $"{WillaphantOrders}/retry-unparseable/{unparseableEmailId}",
            cancellationToken);
    }
}