using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Production;

namespace PenguinPlank.Web.Api;

/// <summary>Default <see cref="IProductionApiClient"/> over <see cref="ApiRequestSender"/>.</summary>
public sealed class ProductionApiClient : IProductionApiClient
{
    private const string Workflows = "api/v1/production-workflows";
    private const string Batches = "api/v1/production-batches";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public ProductionApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<PagedResponse<WorkflowResponse>>> ListWorkflowsAsync(bool includeInactive = false, PagingOptions? paging = null, CancellationToken cancellationToken = default)
    {
        string query = QueryStringBuilder.Build(
        [
            new("includeInactive", QueryStringBuilder.Flag(includeInactive)),
            .. (paging ?? new PagingOptions()).ToParameters(),
        ]);
        return _sender.GetAsync<PagedResponse<WorkflowResponse>>($"{Workflows}{query}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<WorkflowResponse>> GetWorkflowAsync(Guid workflowId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<WorkflowResponse>($"{Workflows}/{workflowId:D}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<CreatedResource>> CreateWorkflowAsync(CreateWorkflowContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<CreateWorkflowContract, CreatedResource>(HttpMethod.Post, Workflows, request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> UpdateWorkflowAsync(Guid workflowId, UpdateWorkflowContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendAsync(HttpMethod.Put, $"{Workflows}/{workflowId:D}", request, eTag, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<PagedResponse<ProductionBatchResponse>>> ListBatchesAsync(ProductionBatchListQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _sender.GetAsync<PagedResponse<ProductionBatchResponse>>($"{Batches}{query.ToQueryString()}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<ProductionBatchDetailResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<ProductionBatchDetailResponse>($"{Batches}/{batchId:D}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<CreatedResource>> CreateBatchAsync(CreateBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<CreateBatchContract, CreatedResource>(HttpMethod.Post, Batches, request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> CancelBatchAsync(Guid batchId, CancelBatchContract request, string eTag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync(HttpMethod.Post, $"{Batches}/{batchId:D}/cancel", request, eTag, idempotencyKey: null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> UpdateBatchPlanAsync(Guid batchId, UpdateBatchPlanContract request, string eTag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync(HttpMethod.Put, $"{Batches}/{batchId:D}/plan", request, eTag, idempotencyKey: null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> DeleteBatchAsync(Guid batchId, string eTag, CancellationToken cancellationToken = default) =>
        _sender.SendCommandAsync(HttpMethod.Delete, $"{Batches}/{batchId:D}", eTag, idempotencyKey: null, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<CompleteBatchResponse>> CompleteBatchAsync(Guid batchId, CompleteBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<CompleteBatchContract, CompleteBatchResponse>(
            HttpMethod.Post, $"{Batches}/{batchId:D}/complete", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<IReadOnlyList<StageHistoryEntryResponse>>> GetLineHistoryAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<IReadOnlyList<StageHistoryEntryResponse>>($"{LinePath(batchId, lineId)}/history", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<LineProgressResponse>> TransitionLineAsync(Guid batchId, Guid lineId, StageTransitionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        SendLineCommandAsync<StageTransitionContract, LineProgressResponse>(batchId, lineId, "transition", request, eTag, idempotencyKey, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<LineProgressResponse>> CorrectLineAsync(Guid batchId, Guid lineId, StageCorrectionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        SendLineCommandAsync<StageCorrectionContract, LineProgressResponse>(batchId, lineId, "correction", request, eTag, idempotencyKey, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<SplitLineResponse>> SplitLineAsync(Guid batchId, Guid lineId, SplitLineContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        SendLineCommandAsync<SplitLineContract, SplitLineResponse>(batchId, lineId, "split", request, eTag, idempotencyKey, cancellationToken);

    private static string LinePath(Guid batchId, Guid lineId) => $"{Batches}/{batchId:D}/lines/{lineId:D}";

    private Task<ApiResult<TResponse>> SendLineCommandAsync<TBody, TResponse>(
        Guid batchId,
        Guid lineId,
        string command,
        TBody request,
        string eTag,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return _sender.SendAsync<TBody, TResponse>(
            HttpMethod.Post, $"{LinePath(batchId, lineId)}/{command}", request, eTag, idempotencyKey, cancellationToken);
    }
}
