using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class LineAdvanceServiceTests
{
    private static readonly Guid s_batchId = Guid.NewGuid();
    private static readonly Guid s_lineId = Guid.NewGuid();
    private static readonly Guid s_next = Guid.NewGuid();

    [Fact]
    public async Task AdvanceAsync_Success_ReturnsProgressAndBuildsRequestAsync()
    {
        var progress = new LineProgressResponse { LineId = s_lineId, ETag = "new" };
        var api = new TransitionOnlyClient(ApiResult.Success(progress));
        var service = new LineAdvanceService(api);
        using var cts = new CancellationTokenSource();

        AdvanceOutcome outcome = await service.AdvanceAsync(
            new AdvanceRequest(Line(s_next), "key-1", "  Rush order ", " check "), cts.Token);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(AdvanceFailure.None, outcome.Failure);
        Assert.Same(progress, outcome.Progress);
        Assert.Null(outcome.Error);
        TransitionOnlyClient.Call call = Assert.Single(api.Calls);
        Assert.Equal(s_batchId, call.BatchId);
        Assert.Equal(s_lineId, call.LineId);
        Assert.Equal(s_next, call.Request.TargetStageId);
        Assert.Equal("check", call.Request.Note);
        Assert.Equal("Rush order", call.Request.WaitOverrideReason);
        Assert.Equal("etag-1", call.ETag);
        Assert.Equal("key-1", call.Key);
        Assert.Equal(cts.Token, call.Token);
    }

    [Fact]
    public async Task AdvanceAsync_BlankNoteAndReason_SendsNullsAsync()
    {
        var api = new TransitionOnlyClient(ApiResult.Success(new LineProgressResponse()));
        var service = new LineAdvanceService(api);

        await service.AdvanceAsync(new AdvanceRequest(Line(s_next), "k", " ", ""), CancellationToken.None);

        Assert.Null(api.Calls[0].Request.Note);
        Assert.Null(api.Calls[0].Request.WaitOverrideReason);
    }

    [Theory]
    [InlineData(ApiErrorKind.StaleVersion, AdvanceFailure.Stale)]
    [InlineData(ApiErrorKind.Connectivity, AdvanceFailure.Connectivity)]
    [InlineData(ApiErrorKind.Validation, AdvanceFailure.Rejected)]
    [InlineData(ApiErrorKind.Conflict, AdvanceFailure.Rejected)]
    [InlineData(ApiErrorKind.Server, AdvanceFailure.Rejected)]
    public async Task AdvanceAsync_ApiError_MapsFailureAndKeepsErrorAsync(ApiErrorKind kind, AdvanceFailure expected)
    {
        var error = new ApiError(kind, null, null, "Title", "Detail", null);
        var service = new LineAdvanceService(new TransitionOnlyClient(ApiResult.Failure<LineProgressResponse>(error)));

        AdvanceOutcome outcome = await service.AdvanceAsync(new AdvanceRequest(Line(s_next), "k", null), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(expected, outcome.Failure);
        Assert.Null(outcome.Progress);
        Assert.Same(error, outcome.Error);
    }

    [Fact]
    public async Task AdvanceAsync_NoNextStage_RejectsWithoutCallingApiAsync()
    {
        var api = new TransitionOnlyClient(ApiResult.Success(new LineProgressResponse()));
        var service = new LineAdvanceService(api);

        AdvanceOutcome outcome = await service.AdvanceAsync(new AdvanceRequest(Line(null), "k", null), CancellationToken.None);

        Assert.Equal(AdvanceFailure.Rejected, outcome.Failure);
        Assert.Null(outcome.Error);
        Assert.Empty(api.Calls);
    }

    private static BoardLine Line(Guid? nextStageId) =>
        new(s_batchId, s_lineId, "Board", 2, Guid.NewGuid(), "Cut", nextStageId, "Sand", null, "etag-1", 0, null, false, false, false);

    private sealed class TransitionOnlyClient(ApiResult<LineProgressResponse> result) : IProductionApiClient
    {
        public sealed record Call(Guid BatchId, Guid LineId, StageTransitionContract Request, string ETag, string? Key, CancellationToken Token);

        public List<Call> Calls { get; } = [];

        public Task<ApiResult<LineProgressResponse>> TransitionLineAsync(Guid batchId, Guid lineId, StageTransitionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Calls.Add(new Call(batchId, lineId, request, eTag, idempotencyKey, cancellationToken));
            return Task.FromResult(result);
        }

        public Task<ApiResult<PagedResponse<WorkflowResponse>>> ListWorkflowsAsync(bool includeInactive = false, PagingOptions? paging = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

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

        public Task<ApiResult<LineProgressResponse>> CorrectLineAsync(Guid batchId, Guid lineId, StageCorrectionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<SplitLineResponse>> SplitLineAsync(Guid batchId, Guid lineId, SplitLineContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
