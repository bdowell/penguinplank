using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Costing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Creating batches from an order in Order Planning: a workflow per product, recipes first, one batch per product.</summary>
public sealed partial class LumberCostingComponentTests
{
    private static readonly Guid s_glueUp = Guid.Parse("00000000-0000-0000-0000-0000000000f1");
    private static readonly Guid s_finish = Guid.Parse("00000000-0000-0000-0000-0000000000f2");

    private IRenderedComponent<OrderPlanning> RenderBatches(FaireOrderResponse order) =>
        RenderPlanningWith(order.Id, showBatches: true, order);

    private IRenderedComponent<OrderPlanning> RenderPlanningWith(Guid single, bool showBatches, params FaireOrderResponse[] orders)
    {
        _faire.Orders = orders;
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        return _context.Render<OrderPlanning>(parameters => parameters.Add(page => page.FaireOrderId, single).Add(page => page.ShowBatches, showBatches));
    }

    [Fact]
    public void Batches_ProductWithoutRecipe_BlocksCreationAndLinksToTheRecipeEditorWithAWayBack()
    {
        _fulfillment.Stock[_first] = 0;
        _fulfillment.Stock[_second] = 0;
        _costing.RecipeVariants.Add(_first);
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 2), (_second, 1));

        IRenderedComponent<OrderPlanning> page = RenderBatches(order);

        Assert.True(page.Find("#order-batches-create").HasAttribute("disabled"));
        Assert.Contains("Create a recipe for Cheese Board — Walnut (4/4 FAS)", page.Find("#order-batches-needs-recipe").TextContent, StringComparison.Ordinal);
        string href = page.Find($"#batch-item-{_second:N}-recipe").GetAttribute("href")!;
        Assert.StartsWith($"workshop/recipes?variantId={_second:D}&returnTo=", href, StringComparison.Ordinal);
        Assert.Contains(Uri.EscapeDataString($"order-planning/faire/{order.Id:D}?batches=open"), href, StringComparison.Ordinal);
        Assert.Empty(_production.Created);
    }

    [Fact]
    public void Batches_EachProductGetsItsOwnBatchWorkflowQuantityAndOrder()
    {
        _fulfillment.Stock[_first] = 1;
        _fulfillment.Stock[_second] = 0;
        _costing.RecipeVariants.AddRange([_first, _second]);
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 3), (_second, 2));
        IRenderedComponent<OrderPlanning> page = RenderBatches(order);

        Assert.Equal("2", page.Find($"#batch-item-{_first:N}-quantity").GetAttribute("value"));
        page.Find($"#batch-item-{_first:N}-workflow").Change(s_glueUp.ToString());
        page.Find($"#batch-item-{_second:N}-workflow").Change(s_finish.ToString());
        page.Find("#order-batches-create").Click();

        Assert.Equal(2, _production.Created.Count);
        CreateBatchContract first = _production.Created.Single(call => call.Request.Lines![0]!.VariantId == _first).Request;
        CreateBatchContract second = _production.Created.Single(call => call.Request.Lines![0]!.VariantId == _second).Request;
        Assert.Equal((s_glueUp, 2), (first.WorkflowId, first.Lines![0]!.Quantity));
        Assert.Equal((s_finish, 2), (second.WorkflowId, second.Lines![0]!.Quantity));
        Assert.Equal(s_ship, first.TargetDate);
        Assert.Equal(("Faire", (Guid?)order.Id, "FA-1"), (first.SourceOrder!.Channel, first.SourceOrder.OrderId, first.SourceOrder.OrderNumber));
        Assert.NotEqual(_production.Created[0].Key, _production.Created[1].Key);
        Assert.Contains("Created 2 batches", page.Find("#order-batches-status").TextContent, StringComparison.Ordinal);
        Assert.Equal(2, page.FindAll("#order-batches-table a").Count(link => link.TextContent.Contains("Batch created", StringComparison.Ordinal)));
    }

    [Fact]
    public void Batches_FailedItem_RetriesWithTheSameKeyAndCreatedItemsAreNotSentAgain()
    {
        _fulfillment.Stock[_first] = 0;
        _fulfillment.Stock[_second] = 0;
        _costing.RecipeVariants.AddRange([_first, _second]);
        _production.Workflows = [Workflow(s_glueUp, "Glue-up")];
        _production.FailNext = 1;
        IRenderedComponent<OrderPlanning> page = RenderBatches(Order("FA-1", s_ship, (_first, 1), (_second, 1)));

        page.Find("#order-batches-create").Click();
        Assert.Contains("could not be created", page.Find("#order-batches-status").TextContent, StringComparison.Ordinal);
        page.Find("#order-batches-create").Click();

        Assert.Equal(3, _production.Attempts.Count);
        Assert.Equal(_production.Attempts[0].Key, _production.Attempts[2].Key);
        Assert.Equal(2, _production.Created.Count);
    }

    [Fact]
    public void Batches_ItemWithAnExistingBatchForTheOrder_IsFlaggedAndUnselected()
    {
        _fulfillment.Stock[_first] = 0;
        _costing.RecipeVariants.Add(_first);
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 2));
        _production.Existing.Add(new ProductionBatchResponse { BatchId = Guid.NewGuid(), VariantId = _first, Status = "Planned", ETag = "e" });

        IRenderedComponent<OrderPlanning> page = RenderBatches(order);

        Assert.Contains("Already has 1 batch for this order", page.Find($"#batch-item-{_first:N}").TextContent, StringComparison.Ordinal);
        Assert.Null(page.Find($"#batch-item-{_first:N}-selected").GetAttribute("checked"));
        Assert.Equal(order.Id, _production.LastQuery!.SourceOrderId);
    }

    [Fact]
    public void Batches_FromTheCombinedView_OpensTheOrdersOwnPlanWithThePanel()
    {
        _fulfillment.Stock[_first] = 0;
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 1));
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);
        string key = new([.. PenguinPlank.Web.Fulfillment.OrderSources.FaireKey(order.Id).Where(char.IsLetterOrDigit)]);

        page.Find($"#order-{key}-batches").Click();

        Assert.EndsWith($"order-planning/faire/{order.Id:D}?batches=open", _context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    private static WorkflowResponse Workflow(Guid id, string name) =>
        new() { WorkflowId = id, Name = name, ActiveFlag = true, Stages = [], ETag = "w" };

    private sealed class ProductionClient : IProductionApiClient
    {
        public IReadOnlyList<WorkflowResponse> Workflows { get; set; } = [Workflow(s_glueUp, "Glue-up"), Workflow(s_finish, "Finish only")];
        public List<ProductionBatchResponse> Existing { get; } = [];
        public List<(CreateBatchContract Request, string? Key)> Attempts { get; } = [];
        public List<(CreateBatchContract Request, string? Key)> Created { get; } = [];
        public ProductionBatchListQuery? LastQuery { get; private set; }
        public int FailNext { get; set; }

        public Task<ApiResult<PagedResponse<WorkflowResponse>>> ListWorkflowsAsync(bool includeInactive = false, PagingOptions? paging = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<WorkflowResponse> { Items = [.. Workflows], PageNumber = 1, PageSize = 100, TotalCount = Workflows.Count }));

        public Task<ApiResult<PagedResponse<ProductionBatchResponse>>> ListBatchesAsync(ProductionBatchListQuery query, CancellationToken cancellationToken = default)
        {
            LastQuery = query;
            return Task.FromResult(ApiResult.Success(new PagedResponse<ProductionBatchResponse> { Items = [.. Existing], PageNumber = 1, PageSize = 100, TotalCount = Existing.Count }));
        }

        public Task<ApiResult<CreatedResource>> CreateBatchAsync(CreateBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Attempts.Add((request, idempotencyKey));
            if (FailNext > 0)
            {
                FailNext--;
                return Task.FromResult(ApiResult.Failure<CreatedResource>(new ApiError(ApiErrorKind.Server, 500, null, "Failed", null, null)));
            }

            Created.Add((request, idempotencyKey));
            return Task.FromResult(ApiResult.Success(new CreatedResource { Id = Guid.NewGuid() }));
        }

        public Task<ApiResult<WorkflowResponse>> GetWorkflowAsync(Guid workflowId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<CreatedResource>> CreateWorkflowAsync(CreateWorkflowContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult> UpdateWorkflowAsync(Guid workflowId, UpdateWorkflowContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<ProductionBatchDetailResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult> CancelBatchAsync(Guid batchId, CancelBatchContract request, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult> DeleteBatchAsync(Guid batchId, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<CompleteBatchResponse>> CompleteBatchAsync(Guid batchId, CompleteBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<IReadOnlyList<StageHistoryEntryResponse>>> GetLineHistoryAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<LineProgressResponse>> TransitionLineAsync(Guid batchId, Guid lineId, StageTransitionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<LineProgressResponse>> CorrectLineAsync(Guid batchId, Guid lineId, StageCorrectionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<SplitLineResponse>> SplitLineAsync(Guid batchId, Guid lineId, SplitLineContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
