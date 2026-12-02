using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Markets;

namespace PenguinPlank.Web.Api;

/// <summary>Default <see cref="IMarketsApiClient"/> over <see cref="ApiRequestSender"/>.</summary>
public sealed class MarketsApiClient : IMarketsApiClient
{
    private const string Events = "api/v1/events";
    private const string Templates = "api/v1/packing-templates";
    private const string Allocations = "api/v1/allocations";
    private const string PackingItems = "api/v1/packing-items";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public MarketsApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<PagedResponse<EventResponse>>> ListEventsAsync(EventListQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _sender.GetAsync<PagedResponse<EventResponse>>($"{Events}{query.ToQueryString()}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<EventResponse>> GetEventAsync(Guid eventId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<EventResponse>($"{Events}/{eventId:D}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<CreatedResource>> CreateEventAsync(EventContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<EventContract, CreatedResource>(HttpMethod.Post, Events, request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> UpdateEventAsync(Guid eventId, EventContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendAsync(HttpMethod.Patch, $"{Events}/{eventId:D}", request, eTag, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> ChangeEventStatusAsync(Guid eventId, ChangeEventStatusContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendAsync(HttpMethod.Post, $"{Events}/{eventId:D}/status", request, eTag, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<CancelEventResponse>> CancelEventAsync(Guid eventId, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        _sender.SendCommandAsync<CancelEventResponse>(HttpMethod.Post, $"{Events}/{eventId:D}/cancel", ifMatch: null, idempotencyKey, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<PagedResponse<PackingTemplateResponse>>> ListPackingTemplatesAsync(PagingOptions? paging = null, CancellationToken cancellationToken = default)
    {
        string query = QueryStringBuilder.Build((paging ?? new PagingOptions()).ToParameters());
        return _sender.GetAsync<PagedResponse<PackingTemplateResponse>>($"{Templates}{query}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<PackingTemplateResponse>> GetPackingTemplateAsync(Guid templateId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<PackingTemplateResponse>($"{Templates}/{templateId:D}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<CreatedResource>> CreatePackingTemplateAsync(PackingTemplateContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<PackingTemplateContract, CreatedResource>(HttpMethod.Post, Templates, request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<EventPackingItemsResponse>> GetPackingItemsAsync(Guid eventId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<EventPackingItemsResponse>($"{Events}/{eventId:D}/packing-items", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<PackingPlanCreatedResponse>> CreatePackingPlanAsync(Guid eventId, CreatePackingPlanContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<CreatePackingPlanContract, PackingPlanCreatedResponse>(
            HttpMethod.Post, $"{Events}/{eventId:D}/packing-plan", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<EventAllocationsResponse>> GetAllocationsAsync(Guid eventId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<EventAllocationsResponse>($"{Events}/{eventId:D}/allocations", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<AllocationCreatedResponse>> CreateAllocationAsync(Guid eventId, CreateAllocationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<CreateAllocationContract, AllocationCreatedResponse>(
            HttpMethod.Post, $"{Events}/{eventId:D}/allocations", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> ReleaseAllocationAsync(Guid allocationId, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendCommandAsync(HttpMethod.Post, $"{Allocations}/{allocationId:D}/release", eTag, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<StockTransferResponse>> PackItemAsync(Guid packingItemId, PackItemContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<PackItemContract, StockTransferResponse>(
            HttpMethod.Post, $"{PackingItems}/{packingItemId:D}/pack", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> CheckPackingItemAsync(Guid packingItemId, CheckPackingItemContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendAsync(HttpMethod.Post, $"{PackingItems}/{packingItemId:D}/check", request, eTag, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<StockTransferResponse>> ReturnEventStockAsync(Guid eventId, ReturnStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<ReturnStockContract, StockTransferResponse>(
            HttpMethod.Post, $"{Events}/{eventId:D}/return-stock", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<PackingListResponse>> GetPackingListAsync(Guid eventId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<PackingListResponse>($"{Events}/{eventId:D}/packing-list", cancellationToken);
}
