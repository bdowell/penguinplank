using PenguinPlank.Contracts.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Web.Fulfillment;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Batches from an order: one per product with its own workflow, quantities from the plan's Need to make, a recipe required
/// first, the order recorded on each batch, and items that already have a batch flagged.
/// </summary>
public sealed class OrderBatchDraftTests
{
    private static readonly Guid s_board = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_tray = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid s_flow = Guid.Parse("00000000-0000-0000-0000-0000000000f1");
    private static readonly Guid s_other = Guid.Parse("00000000-0000-0000-0000-0000000000f2");
    private static readonly Guid s_orderId = Guid.Parse("00000000-0000-0000-0000-0000000000d1");

    private static (PlanOrder Order, PlanViewModel View) Plan(int boardAvailable)
    {
        var order = new PlanOrder(
            OrderSources.FaireKey(s_orderId), s_orderId, OrderChannel.Faire, "PVS5XPKGAX", new DateOnly(2026, 12, 10), null, false,
            [
                new PlanLine(0, Guid.NewGuid(), s_board, "Bread Board — Cherry", null, "BB-CH-01", "BB-CH-01", "Board", 3),
                new PlanLine(1, Guid.NewGuid(), s_tray, "Tray — Walnut", null, "TR-1", "TR-1", "Tray", 2),
                new PlanLine(2, Guid.NewGuid(), null, "Mystery", null, null, "X-9", "Mystery item", 1),
            ]);
        var stock = new Dictionary<Guid, StockLookup> { [s_board] = new(boardAvailable, null, null), [s_tray] = new(0, null, null) };
        AllocatedPlan plan = OrderAllocator.Allocate([order], stock, ShopifyCommitments.None);
        return (order, PlanViewBuilder.Build(plan, order.Key, PlanFilter.None));
    }

    [Fact]
    public void Create_ItemsStartAtTheirMakeQuantityAndOnlyItemsToMakeAreSelected()
    {
        (PlanOrder order, PlanViewModel view) = Plan(boardAvailable: 3);

        OrderBatchDraft draft = OrderBatchDraft.Create(order, view, [s_flow, s_other]);

        OrderBatchItem board = draft.Items.Single(item => item.VariantId == s_board);
        OrderBatchItem tray = draft.Items.Single(item => item.VariantId == s_tray);
        Assert.Equal(("0", false), (board.Quantity, board.Selected));
        Assert.Equal(("2", true), (tray.Quantity, tray.Selected));
        Assert.Null(tray.WorkflowId);
        Assert.Equal("2026-12-10", draft.TargetDate);
        Assert.Equal("0", draft.Priority);
        Assert.Equal(["1 × Mystery item"], draft.Excluded);
    }

    [Fact]
    public void Create_OnlyOneActiveWorkflow_PreselectsIt()
    {
        (PlanOrder order, PlanViewModel view) = Plan(boardAvailable: 0);

        OrderBatchDraft draft = OrderBatchDraft.Create(order, view, [s_flow]);

        Assert.All(draft.Items, item => Assert.Equal(s_flow, item.WorkflowId));
    }

    [Fact]
    public void Validate_MissingRecipe_BlocksCreationAndNamesTheProduct()
    {
        (PlanOrder order, PlanViewModel view) = Plan(boardAvailable: 0);
        OrderBatchDraft draft = OrderBatchDraft.Create(order, view, [s_flow]);
        draft.Apply(new HashSet<Guid> { s_board }, []);

        IReadOnlyList<string> problems = draft.Validate(out IReadOnlyList<OrderBatchRequest> requests);

        Assert.Empty(requests);
        Assert.Contains("Tray — Walnut: create its recipe first.", problems);
        Assert.Equal(["Tray — Walnut"], draft.MissingRecipes.Select(item => item.Title));
    }

    [Fact]
    public void Validate_EachItem_BuildsItsOwnBatchWithItsWorkflowQuantityAndTheOrder()
    {
        (PlanOrder order, PlanViewModel view) = Plan(boardAvailable: 0);
        OrderBatchDraft draft = OrderBatchDraft.Create(order, view, [s_flow, s_other]);
        draft.Apply(new HashSet<Guid> { s_board, s_tray }, []);
        draft.Items[0].WorkflowId = s_flow;
        draft.Items[1].WorkflowId = s_other;
        draft.Items[1].Quantity = "5";

        IReadOnlyList<string> problems = draft.Validate(out IReadOnlyList<OrderBatchRequest> requests);

        Assert.Empty(problems);
        Assert.Equal(2, requests.Count);
        CreateBatchContract board = requests.Single(request => request.Item.VariantId == s_board).Contract;
        CreateBatchContract tray = requests.Single(request => request.Item.VariantId == s_tray).Contract;
        Assert.Equal((s_flow, 3), (board.WorkflowId, Assert.Single(board.Lines!)!.Quantity));
        Assert.Equal((s_other, 5), (tray.WorkflowId, Assert.Single(tray.Lines!)!.Quantity));
        Assert.Equal(new DateOnly(2026, 12, 10), board.TargetDate);
        Assert.Equal(0, board.Priority);
        Assert.Equal(("Faire", (Guid?)s_orderId, "PVS5XPKGAX"), (board.SourceOrder!.Channel, board.SourceOrder.OrderId, board.SourceOrder.OrderNumber));
    }

    [Fact]
    public void Validate_NoWorkflowOrBadQuantityOrNothingSelected_ListsEachProblem()
    {
        (PlanOrder order, PlanViewModel view) = Plan(boardAvailable: 0);
        OrderBatchDraft draft = OrderBatchDraft.Create(order, view, [s_flow, s_other]);
        draft.Apply(new HashSet<Guid> { s_board, s_tray }, []);
        draft.Items[0].Quantity = "0";
        draft.Priority = "high";
        draft.TargetDate = null;

        IReadOnlyList<string> problems = draft.Validate(out _);

        Assert.Contains("Bread Board — Cherry: enter a quantity of at least 1.", problems);
        Assert.Contains("Tray — Walnut: choose a workflow.", problems);
        Assert.Contains("Enter a target date.", problems);
        Assert.Contains("The priority must be a whole number from 0 to 1000.", problems);
        foreach (OrderBatchItem item in draft.Items)
        {
            item.Selected = false;
        }

        Assert.Contains("Select at least one product to make.", draft.Validate(out _));
    }

    [Fact]
    public void Apply_ItemWithABatchInProgressForTheOrder_IsInProductionAndNotSent()
    {
        (PlanOrder order, PlanViewModel view) = Plan(boardAvailable: 0);
        OrderBatchDraft draft = OrderBatchDraft.Create(order, view, [s_flow]);
        var batch = new ProductionBatchResponse { BatchId = Guid.NewGuid(), VariantId = s_tray, Status = "Planned", ETag = "e" };

        draft.Apply(new HashSet<Guid> { s_board, s_tray }, [batch]);
        OrderBatchItem tray = draft.Items.Single(item => item.VariantId == s_tray);
        tray.Selected = true;
        draft.Validate(out IReadOnlyList<OrderBatchRequest> requests);

        Assert.True(tray.IsInProduction);
        Assert.Equal(batch.BatchId, tray.InProgressBatch!.BatchId);
        Assert.Equal(s_board, Assert.Single(requests).Item.VariantId);
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Canceled")]
    public void Apply_ClosedBatchForTheOrder_DoesNotBlockANewBatch(string status)
    {
        (PlanOrder order, PlanViewModel view) = Plan(boardAvailable: 0);
        OrderBatchDraft draft = OrderBatchDraft.Create(order, view, [s_flow]);

        draft.Apply(new HashSet<Guid> { s_board, s_tray }, [new ProductionBatchResponse { BatchId = Guid.NewGuid(), VariantId = s_tray, Status = status, ETag = "e" }]);
        OrderBatchItem tray = draft.Items.Single(item => item.VariantId == s_tray);

        Assert.False(tray.IsInProduction);
        Assert.Equal(status == "Completed" ? 1 : 0, tray.CompletedBatches);
        Assert.Equal(status != "Completed", tray.Selected);
    }

    [Fact]
    public void CountInProgressByOrder_CountsOnlyOpenBatchesLinkedToAnOrder()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        ProductionBatchResponse Linked(Guid? orderId, string status) => new()
        {
            BatchId = Guid.NewGuid(),
            Status = status,
            ETag = "e",
            SourceOrder = orderId is null ? null : new BatchSourceOrderContract { Channel = "Faire", OrderId = orderId, OrderNumber = "N" },
        };

        IReadOnlyDictionary<Guid, int> counts = OrderBatchLinks.CountInProgressByOrder(
            [Linked(first, "Planned"), Linked(first, "Planned"), Linked(first, "Completed"), Linked(second, "Canceled"), Linked(null, "Planned")]);

        Assert.Equal(new Dictionary<Guid, int> { [first] = 2 }, counts);
    }

    [Fact]
    public void Validate_CreatedItem_IsNotSentAgain()
    {
        (PlanOrder order, PlanViewModel view) = Plan(boardAvailable: 0);
        OrderBatchDraft draft = OrderBatchDraft.Create(order, view, [s_flow]);
        draft.Apply(new HashSet<Guid> { s_board, s_tray }, []);
        draft.Items[0].CreatedBatchId = Guid.NewGuid();

        draft.Validate(out IReadOnlyList<OrderBatchRequest> requests);

        Assert.Equal(s_tray, Assert.Single(requests).Item.VariantId);
    }

    [Theory]
    [InlineData("order-planning/faire/0b6c1f9e-0000-0000-0000-000000000001?batches=open", true)]
    [InlineData("https://evil.example/order-planning/", false)]
    [InlineData("//evil.example", false)]
    [InlineData("order-planning//evil", false)]
    [InlineData("workshop", false)]
    [InlineData(null, false)]
    public void Accept_ReturnUrl_AllowsOnlyRelativeOrderPlanningPages(string? url, bool accepted)
    {
        Assert.Equal(accepted, PlanningReturnUrl.Accept(url) is not null);
    }

    [Fact]
    public void Normalize_SourceOrder_TrimsAndChecksTheChannel()
    {
        Result<BatchSourceOrder?> ok = BatchSourceOrderPolicy.Normalize(new BatchSourceOrder(" faire ", s_orderId, " PVS5XPKGAX "));
        Result<BatchSourceOrder?> wrongChannel = BatchSourceOrderPolicy.Normalize(new BatchSourceOrder("Amazon", null, "1"));
        Result<BatchSourceOrder?> noNumber = BatchSourceOrderPolicy.Normalize(new BatchSourceOrder("Etsy", null, " "));

        Assert.Equal(new BatchSourceOrder("Faire", s_orderId, "PVS5XPKGAX"), ok.Value);
        Assert.Equal("Faire PVS5XPKGAX", ok.Value!.Label);
        Assert.Equal(ErrorCode.Validation, wrongChannel.Error.Code);
        Assert.Equal(ErrorCode.Validation, noNumber.Error.Code);
        Assert.Null(BatchSourceOrderPolicy.Normalize(null).Value);
    }
}
