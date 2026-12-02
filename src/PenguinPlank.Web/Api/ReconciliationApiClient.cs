using PenguinPlank.Contracts.Sales;

namespace PenguinPlank.Web.Api;

/// <summary>Default <see cref="IReconciliationApiClient"/> over <see cref="ApiRequestSender"/>.</summary>
public sealed class ReconciliationApiClient : IReconciliationApiClient
{
    private const string Events = "api/v1/events";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public ReconciliationApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<EventReconciliationResponse>> GetReconciliationAsync(Guid eventId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<EventReconciliationResponse>($"{Events}/{eventId:D}/reconciliation", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<EventReconciliationResponse>> RecordCountAsync(Guid eventId, EventCountContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<EventCountContract, EventReconciliationResponse>(
            HttpMethod.Post, $"{Events}/{eventId:D}/reconciliation/count", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<EventReconciliationResponse>> ResolveVarianceAsync(Guid eventId, ResolveVarianceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<ResolveVarianceContract, EventReconciliationResponse>(
            HttpMethod.Post, $"{Events}/{eventId:D}/reconciliation/resolve-variance", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<EventReconciliationResponse>> CloseEventAsync(Guid eventId, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        _sender.SendCommandAsync<EventReconciliationResponse>(HttpMethod.Post, $"{Events}/{eventId:D}/close", ifMatch: null, idempotencyKey, cancellationToken);
}
