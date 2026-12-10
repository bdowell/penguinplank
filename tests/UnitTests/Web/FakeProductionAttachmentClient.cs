using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// A controllable attachment client for component tests. Lists return <see cref="Items"/>; a batch returns
/// <see cref="Batch"/>; every command is recorded and answered with <see cref="CommandError"/> when it is set.
/// </summary>
internal sealed class FakeProductionAttachmentClient : IProductionAttachmentApiClient
{
    public List<AttachmentResponse> Items { get; } = [];

    public BatchAttachmentsResponse? Batch { get; set; }

    public ApiError? CommandError { get; set; }

    public List<(NewAttachment Attachment, int Bytes)> Created { get; } = [];

    public List<(Guid AttachmentId, string FileName, string ETag)> Versions { get; } = [];

    public List<(Guid AttachmentId, UpdateAttachmentContract Change, string ETag)> Updates { get; } = [];

    public List<(Guid BatchId, Guid AttachmentId, Guid? VersionId)> Assignments { get; } = [];

    public List<Guid> AssignCurrentCalls { get; } = [];

    public Task<ApiResult<AttachmentListResponse>> ListForProductAsync(Guid productId, bool includeArchived, CancellationToken cancellationToken = default) => List(includeArchived);

    public Task<ApiResult<AttachmentListResponse>> ListForWorkflowAsync(Guid workflowId, bool includeArchived, CancellationToken cancellationToken = default) => List(includeArchived);

    public Task<ApiResult<AttachmentCreatedResponse>> CreateAsync(NewAttachment attachment, byte[] content, CancellationToken cancellationToken = default)
    {
        Created.Add((attachment, content.Length));
        return Task.FromResult(CommandError is null
            ? ApiResult.Success(new AttachmentCreatedResponse(Guid.NewGuid()))
            : ApiResult.Failure<AttachmentCreatedResponse>(CommandError));
    }

    public Task<ApiResult> AddVersionAsync(Guid attachmentId, string fileName, byte[] content, string eTag, CancellationToken cancellationToken = default)
    {
        Versions.Add((attachmentId, fileName, eTag));
        return Command();
    }

    public Task<ApiResult> UpdateAsync(Guid attachmentId, UpdateAttachmentContract change, string eTag, CancellationToken cancellationToken = default)
    {
        Updates.Add((attachmentId, change, eTag));
        return Command();
    }

    public Task<ApiResult<BatchAttachmentsResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default) =>
        Task.FromResult(ApiResult.Success(Batch ?? new BatchAttachmentsResponse(batchId, "Product", "SKU", false, [])));

    public Task<ApiResult> AssignAsync(Guid batchId, Guid attachmentId, Guid? versionId, CancellationToken cancellationToken = default)
    {
        Assignments.Add((batchId, attachmentId, versionId));
        return Command();
    }

    public Task<ApiResult<AssignCurrentAttachmentsResponse>> AssignCurrentAsync(Guid batchId, CancellationToken cancellationToken = default)
    {
        AssignCurrentCalls.Add(batchId);
        return Task.FromResult(CommandError is null
            ? ApiResult.Success(new AssignCurrentAttachmentsResponse(1))
            : ApiResult.Failure<AssignCurrentAttachmentsResponse>(CommandError));
    }

    private Task<ApiResult<AttachmentListResponse>> List(bool includeArchived) =>
        Task.FromResult(ApiResult.Success(new AttachmentListResponse(
            [.. Items.Where(item => includeArchived || !item.IsArchived)], 25L * 1024 * 1024, [".c2d", ".svg", ".pdf"], [".pdf", ".md", ".png"])));

    private Task<ApiResult> Command() => Task.FromResult(CommandError is null ? ApiResult.Success() : ApiResult.Failure(CommandError));
}

/// <summary>A production client that only lists the given workflows, for screens that offer workflow stages.</summary>
internal sealed class FakeWorkflowListClient(params WorkflowResponse[] workflows) : IProductionApiClient
{
    public Task<ApiResult<PagedResponse<WorkflowResponse>>> ListWorkflowsAsync(bool includeInactive = false, PagingOptions? paging = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(ApiResult.Success(new PagedResponse<WorkflowResponse> { Items = [.. workflows], TotalCount = workflows.Length, PageNumber = 1, PageSize = 200 }));

    public Task<ApiResult<WorkflowResponse>> GetWorkflowAsync(Guid workflowId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult<CreatedResource>> CreateWorkflowAsync(CreateWorkflowContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult> UpdateWorkflowAsync(Guid workflowId, UpdateWorkflowContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult<PagedResponse<ProductionBatchResponse>>> ListBatchesAsync(ProductionBatchListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult<ProductionBatchDetailResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult<CreatedResource>> CreateBatchAsync(CreateBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult> CancelBatchAsync(Guid batchId, CancelBatchContract request, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult> DeleteBatchAsync(Guid batchId, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult> UpdateBatchPlanAsync(Guid batchId, UpdateBatchPlanContract request, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult<CompleteBatchResponse>> CompleteBatchAsync(Guid batchId, CompleteBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult<IReadOnlyList<StageHistoryEntryResponse>>> GetLineHistoryAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult<LineProgressResponse>> TransitionLineAsync(Guid batchId, Guid lineId, StageTransitionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult<LineProgressResponse>> CorrectLineAsync(Guid batchId, Guid lineId, StageCorrectionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<ApiResult<SplitLineResponse>> SplitLineAsync(Guid batchId, Guid lineId, SplitLineContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
