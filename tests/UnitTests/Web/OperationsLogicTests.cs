using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Pure logic behind the dashboard and workshop board (requirements B5 13.2, 13.3, 13.9, 16.2, 16.8):
/// wait display, board grouping, sublot and disposition checking, batch drafts, routes, and key reuse.
/// </summary>
public sealed class OperationsLogicTests
{
    private static readonly DateTimeOffset s_now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_workflowId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_cut = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_dry = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid s_variantId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");

    [Theory]
    [InlineData(0, "less than 1 min")]
    [InlineData(45, "45 min")]
    [InlineData(135, "2 h 15 min")]
    [InlineData(1620, "1 d 3 h")]
    public void FormatRemaining_Duration_UsesTwoLargestUnits(int minutes, string expected)
    {
        Assert.Equal(expected, WaitDisplay.FormatRemaining(TimeSpan.FromMinutes(minutes)));
    }

    [Fact]
    public void Describe_FutureWait_IsWaitingWithRemainingTime()
    {
        WaitStatus status = WaitDisplay.Describe(s_now.AddHours(2), s_now);

        Assert.True(status.IsWaiting);
        Assert.Equal("Waiting, 2 h 0 min remaining.", status.Text);
    }

    [Fact]
    public void Describe_ElapsedOrMissingWait_IsNotWaiting()
    {
        Assert.False(WaitDisplay.Describe(s_now, s_now).IsWaiting);
        Assert.False(WaitDisplay.Describe(null, s_now).IsWaiting);
    }

    [Fact]
    public void Build_OpenBatch_GroupsLinesByStageAndSkipsSplitAndCompletedLines()
    {
        ProductionBatchDetailResponse batch = Batch(
            Line(Guid.NewGuid(), s_cut, quantity: 4),
            Line(Guid.NewGuid(), s_dry, quantity: 6, waitUntil: s_now.AddHours(1)),
            Line(Guid.NewGuid(), s_cut, quantity: 9, disposition: "Split"),
            Line(Guid.NewGuid(), s_dry, quantity: 2, disposition: "Completed"));

        WorkshopBoardView view = WorkshopBoardBuilder.Build([Workflow()], [batch], [], new Dictionary<Guid, string>());

        BoardWorkflow workflow = Assert.Single(view.Workflows);
        Assert.Equal(["Cut", "Dry"], workflow.Stages.Select(stage => stage.Name));
        Assert.Equal([4], workflow.Stages[0].Lines.Select(line => line.Quantity));
        Assert.Equal([6], workflow.Stages[1].Lines.Select(line => line.Quantity));
        Assert.Equal("Dry", workflow.Stages[0].Lines[0].NextStageName);
        Assert.Null(workflow.Stages[1].Lines[0].NextStageName);
        Assert.Equal(2, Assert.Single(view.Batches).OpenLines.Count);
    }

    [Fact]
    public void Build_DashboardFlags_MarkOverdueAndDueBeforeNextEvent()
    {
        ProductionBatchDetailResponse batch = Batch(Line(Guid.NewGuid(), s_cut, quantity: 4));
        var flags = new DashboardBatchResponse
        {
            BatchId = batch.BatchId,
            Priority = 1,
            PlannedQuantity = 4,
            RemainingQuantity = 4,
            IsOverdue = true,
            IsDueBeforeNextEvent = true,
            Link = "x",
        };

        WorkshopBoardView view = WorkshopBoardBuilder.Build([Workflow()], [batch], [flags], new Dictionary<Guid, string>());

        BoardLine line = view.Workflows[0].Stages[0].Lines[0];
        Assert.True(line.IsOverdue);
        Assert.True(line.IsDueBeforeNextEvent);
        Assert.True(view.Batches[0].IsOverdue);
    }

    [Fact]
    public void Build_CompletedBatch_IsNotOnTheBoard()
    {
        ProductionBatchDetailResponse batch = Batch(Line(Guid.NewGuid(), s_cut, quantity: 4)) with { Status = "Completed" };

        WorkshopBoardView view = WorkshopBoardBuilder.Build([Workflow()], [batch], [], new Dictionary<Guid, string>());

        Assert.Empty(view.Batches);
        Assert.Empty(view.Workflows);
    }

    [Fact]
    public void Build_LineWithoutStage_ListsNotStartedColumnAndAdvancesToFirstStage()
    {
        ProductionBatchDetailResponse batch = Batch(Line(Guid.NewGuid(), stageId: null, quantity: 3));

        WorkshopBoardView view = WorkshopBoardBuilder.Build([Workflow()], [batch], [], new Dictionary<Guid, string>());

        BoardStage notStarted = view.Workflows[0].Stages[0];
        Assert.Equal(WorkshopBoardBuilder.NotStartedName, notStarted.Name);
        Assert.Equal(s_cut, notStarted.Lines[0].NextStageId);
    }

    [Fact]
    public void Parse_SublotsThatSumToParent_ReturnsQuantities()
    {
        SplitParseResult result = SplitQuantityParser.Parse("3, 2 ; 1", 6);

        Assert.True(result.IsValid);
        Assert.Equal([3, 2, 1], result.Quantities);
    }

    [Theory]
    [InlineData("", 6)]
    [InlineData("3,2", 6)]
    [InlineData("3,x,3", 6)]
    [InlineData("6,0", 6)]
    [InlineData("-1,7", 6)]
    public void Parse_InvalidSublots_ReturnsError(string text, int parent)
    {
        SplitParseResult result = SplitQuantityParser.Parse(text, parent);

        Assert.False(result.IsValid);
        Assert.Empty(result.Quantities);
    }

    [Fact]
    public void Validate_AcceptedReworkAndScrap_BuildsContract()
    {
        var draft = new LineDispositionDraft(BoardLineOf(quantity: 10))
        {
            Accepted = "7",
            Rework = "2",
            Scrap = "1",
            ReworkStageId = s_cut,
            ScrapReason = " split ",
        };

        IReadOnlyList<string> problems = draft.Validate(out LineDispositionContract? contract);

        Assert.Empty(problems);
        Assert.Equal(7, contract!.Accepted);
        Assert.Equal(s_cut, contract.ReworkStageId);
        Assert.Equal("split", contract.ScrapReason);
    }

    [Fact]
    public void Validate_SumMismatchMissingStageAndMissingReason_ListsEveryProblem()
    {
        var draft = new LineDispositionDraft(BoardLineOf(quantity: 10)) { Accepted = "5", Rework = "2", Scrap = "1" };

        IReadOnlyList<string> problems = draft.Validate(out LineDispositionContract? contract);

        Assert.Null(contract);
        Assert.Equal(3, problems.Count);
    }

    [Fact]
    public void Validate_BatchDraft_RequiresWorkflowTargetDateVariantAndQuantity()
    {
        var draft = new BatchCreateDraft();

        IReadOnlyList<string> problems = draft.Validate(out CreateBatchContract? contract);

        Assert.Null(contract);
        Assert.Equal(4, problems.Count);
        Assert.Contains("Enter a target date, or choose an event to use its date.", problems);
    }

    [Fact]
    public void Validate_BlankPriority_SendsTheDefaultPriority()
    {
        var draft = new BatchCreateDraft { WorkflowId = s_workflowId.ToString(), TargetDate = "2026-04-02" };
        draft.Lines[0].VariantId = s_variantId.ToString();
        draft.Lines[0].Quantity = "5";

        draft.Validate(out CreateBatchContract? contract);

        Assert.Equal(BatchCreateDraft.DefaultPriority, contract!.Priority);
    }

    [Fact]
    public void Validate_CompleteBatchDraft_BuildsContract()
    {
        var draft = new BatchCreateDraft { WorkflowId = s_workflowId.ToString(), TargetDate = "2026-04-02", Priority = "2" };
        draft.Lines[0].VariantId = s_variantId.ToString();
        draft.Lines[0].Quantity = "5";

        IReadOnlyList<string> problems = draft.Validate(out CreateBatchContract? contract);

        Assert.Empty(problems);
        Assert.Equal(new DateOnly(2026, 4, 2), contract!.TargetDate);
        Assert.Equal(2, contract.Priority);
        Assert.Equal(5, contract.Lines![0]!.Quantity);
    }

    [Fact]
    public void Routes_Ids_BuildBrowserRoutesNotApiRoutes()
    {
        Guid id = Guid.Parse("11111111-2222-3333-4444-555555555555");

        Assert.Equal($"workshop?batch={id}", OperationsRoutes.Batch(id));
        Assert.Equal($"events/{id}", OperationsRoutes.Event(id));
        Assert.Equal($"events/{id}/packing", OperationsRoutes.Packing(id));
    }

    [Fact]
    public void Format_KnownAndUnknownZone_ConvertsOrFallsBackToUtc()
    {
        DateTimeOffset instant = new(2026, 7, 4, 15, 30, 0, TimeSpan.Zero);

        Assert.EndsWith("(UTC)", EventTimeFormatter.Format(instant, "No/Such_Zone"), StringComparison.Ordinal);
        Assert.EndsWith("(UTC)", EventTimeFormatter.Format(instant, null), StringComparison.Ordinal);
    }

    [Fact]
    public void For_SameFingerprintAfterConnectivityLoss_ReusesKeyUntilSettled()
    {
        var key = new CommandKeyTracker(new SequentialKeys());
        string first = key.KeyFor("a");
        key.Record(Error(ApiErrorKind.Connectivity));

        Assert.Equal(first, key.KeyFor("a"));
        Assert.NotEqual(first, key.KeyFor("b"));

        string third = key.KeyFor("b");
        key.Record(error: null);
        Assert.NotEqual(third, key.KeyFor("b"));
    }

    private static ApiError Error(ApiErrorKind kind) => new(kind, StatusCode: null, ErrorCode: null, "t", Detail: null, CorrelationId: null);

    private static WorkflowResponse Workflow() => new()
    {
        WorkflowId = s_workflowId,
        Name = "Plank",
        ActiveFlag = true,
        ETag = "w",
        Stages =
        [
            new WorkflowStageResponse { StageId = s_dry, Name = "Dry", SequenceOrder = 2 },
            new WorkflowStageResponse { StageId = s_cut, Name = "Cut", SequenceOrder = 1 },
        ],
    };

    private static ProductionBatchDetailResponse Batch(params ProductionBatchLineResponse[] lines) => new()
    {
        BatchId = Guid.Parse("dddddddd-0000-0000-0000-000000000001"),
        WorkflowId = s_workflowId,
        Status = "Planned",
        Priority = 1,
        TargetDate = new DateOnly(2026, 2, 20),
        PlannedQuantity = lines.Sum(line => line.PlannedQuantity),
        ETag = "b",
        Lines = lines,
    };

    private static ProductionBatchLineResponse Line(Guid lineId, Guid? stageId, int quantity, DateTimeOffset? waitUntil = null, string? disposition = null) => new()
    {
        LineId = lineId,
        VariantId = s_variantId,
        PlannedQuantity = quantity,
        CurrentStageId = stageId,
        WaitUntilUtc = waitUntil,
        Disposition = disposition,
        ETag = "l",
    };

    private static BoardLine BoardLineOf(int quantity) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "Plank", quantity, s_cut, "Cut", s_dry, "Dry", null, "l", 1, null, false, false, false);

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }
}
