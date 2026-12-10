using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Production;

namespace PenguinPlank.Web.Api;

/// <summary>Typed client for the production workflow and production batch endpoints.</summary>
/// <remarks>
/// Line commands (transition, correction, split) carry the line's ETag in <c>If-Match</c> and surface a
/// changed line as <see cref="ApiErrorKind.StaleVersion"/>. Creating workflows or batches, completing a
/// batch, and correcting a stage are authorized by the server (Owner only for most of them).
/// </remarks>
public interface IProductionApiClient
{
    /// <summary>Lists production workflows.</summary>
    /// <param name="includeInactive">Whether inactive workflows are included.</param>
    /// <param name="paging">The paging options.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page of workflows.</returns>
    Task<ApiResult<PagedResponse<WorkflowResponse>>> ListWorkflowsAsync(bool includeInactive = false, PagingOptions? paging = null, CancellationToken cancellationToken = default);

    /// <summary>Gets a workflow.</summary>
    /// <param name="workflowId">The workflow id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The workflow, whose <c>ETag</c> is the token for a later edit.</returns>
    Task<ApiResult<WorkflowResponse>> GetWorkflowAsync(Guid workflowId, CancellationToken cancellationToken = default);

    /// <summary>Creates a workflow.</summary>
    /// <param name="request">The new workflow.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The id of the created workflow.</returns>
    Task<ApiResult<CreatedResource>> CreateWorkflowAsync(CreateWorkflowContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Replaces a workflow.</summary>
    /// <param name="workflowId">The workflow id.</param>
    /// <param name="request">The new workflow content.</param>
    /// <param name="eTag">The ETag of the workflow last read.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Success, or a typed failure such as <see cref="ApiErrorKind.StaleVersion"/>.</returns>
    Task<ApiResult> UpdateWorkflowAsync(Guid workflowId, UpdateWorkflowContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Lists production batches.</summary>
    /// <param name="query">The filters and paging.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page of batches.</returns>
    Task<ApiResult<PagedResponse<ProductionBatchResponse>>> ListBatchesAsync(ProductionBatchListQuery query, CancellationToken cancellationToken = default);

    /// <summary>Gets a batch with its lines.</summary>
    /// <param name="batchId">The batch id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The batch detail.</returns>
    Task<ApiResult<ProductionBatchDetailResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default);

    /// <summary>Creates a batch.</summary>
    /// <param name="request">The new batch.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The id of the created batch.</returns>
    Task<ApiResult<CreatedResource>> CreateBatchAsync(CreateBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Cancels a batch that is not completed, keeping its history (Owner only).</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="request">The cancellation with its reason.</param>
    /// <param name="eTag">The batch ETag the Owner saw.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    Task<ApiResult> CancelBatchAsync(Guid batchId, CancelBatchContract request, string eTag, CancellationToken cancellationToken = default);

    /// <summary>Permanently deletes a batch nothing has happened to yet (Owner only).</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="eTag">The batch ETag the Owner saw.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    Task<ApiResult> DeleteBatchAsync(Guid batchId, string eTag, CancellationToken cancellationToken = default);

    /// <summary>Links a stock batch to an Event and sets or clears its production deadline (Owner only).</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="request">The Event and deadline; a blank deadline uses the Event's date.</param>
    /// <param name="eTag">The batch version that was read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    Task<ApiResult> UpdateBatchPlanAsync(Guid batchId, UpdateBatchPlanContract request, string eTag, CancellationToken cancellationToken = default);

    /// <summary>Completes a batch, dispositioning each line.</summary>
    /// <param name="batchId">The batch id.</param>
    /// <param name="request">The line dispositions.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The completion outcome.</returns>
    Task<ApiResult<CompleteBatchResponse>> CompleteBatchAsync(Guid batchId, CompleteBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Gets the stage history of a batch line.</summary>
    /// <param name="batchId">The batch id.</param>
    /// <param name="lineId">The line id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The history entries.</returns>
    Task<ApiResult<IReadOnlyList<StageHistoryEntryResponse>>> GetLineHistoryAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken = default);

    /// <summary>Advances a batch line to another stage.</summary>
    /// <param name="batchId">The batch id.</param>
    /// <param name="lineId">The line id.</param>
    /// <param name="request">The target stage and notes.</param>
    /// <param name="eTag">The ETag of the line last read.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The line's new stage and ETag.</returns>
    Task<ApiResult<LineProgressResponse>> TransitionLineAsync(Guid batchId, Guid lineId, StageTransitionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Corrects a batch line's stage (Owner only on the server).</summary>
    /// <param name="batchId">The batch id.</param>
    /// <param name="lineId">The line id.</param>
    /// <param name="request">The target stage and reason.</param>
    /// <param name="eTag">The ETag of the line last read.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The line's new stage and ETag.</returns>
    Task<ApiResult<LineProgressResponse>> CorrectLineAsync(Guid batchId, Guid lineId, StageCorrectionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Splits a batch line into sublots.</summary>
    /// <param name="batchId">The batch id.</param>
    /// <param name="lineId">The line id.</param>
    /// <param name="request">The sublot quantities.</param>
    /// <param name="eTag">The ETag of the line last read.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The parent line's new ETag and the sublots.</returns>
    Task<ApiResult<SplitLineResponse>> SplitLineAsync(Guid batchId, Guid lineId, SplitLineContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);
}
