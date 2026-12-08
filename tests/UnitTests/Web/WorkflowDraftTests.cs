using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class WorkflowDraftTests
{
    private static readonly Guid s_glue = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_oil = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");

    [Fact]
    public void From_LoadedWorkflow_KeepsStageOrderWaitsAndOptionalFlags()
    {
        WorkflowDraft draft = WorkflowDraft.From(Workflow());

        Assert.Equal(["Glue-up", "Oiling"], draft.Stages.Select(row => row.Name));
        Assert.Equal([null, "72"], draft.Stages.Select(row => row.WaitHours));
        Assert.Equal([false, true], draft.Stages.Select(row => row.IsOptional));
        Assert.False(draft.IsActive);
    }

    [Fact]
    public void ValidateForUpdate_EditedDraft_SendsStagesInOrderWithIdsAndFlags()
    {
        WorkflowDraft draft = WorkflowDraft.From(Workflow());
        draft.MoveStage(draft.Stages[1], -1);
        WorkflowStageRow added = draft.AddStage();
        added.Name = "  Router roundover ";
        added.IsOptional = true;

        IReadOnlyList<string> problems = draft.ValidateForUpdate(out UpdateWorkflowContract? contract);

        Assert.Empty(problems);
        Assert.NotNull(contract);
        Assert.Equal(["Oiling", "Glue-up", "Router roundover"], contract.Stages!.Select(stage => stage!.Name));
        Assert.Equal([s_oil, s_glue, (Guid?)null], contract.Stages!.Select(stage => stage!.StageId));
        Assert.Equal([true, false, true], contract.Stages!.Select(stage => stage!.IsOptional));
        Assert.Equal([72, null, null], contract.Stages!.Select(stage => stage!.ExpectedWaitHours));
        Assert.False(contract.ActiveFlag);
    }

    [Fact]
    public void MoveStage_PastEitherEnd_DoesNothing()
    {
        WorkflowDraft draft = WorkflowDraft.From(Workflow());

        draft.MoveStage(draft.Stages[0], -1);
        draft.MoveStage(draft.Stages[1], 1);

        Assert.Equal(["Glue-up", "Oiling"], draft.Stages.Select(row => row.Name));
    }

    [Fact]
    public void ValidateForCreate_BlankNamesBadWaitAndAllOptional_ReportsEachProblem()
    {
        WorkflowDraft draft = WorkflowDraft.CreateNew();
        draft.Stages[0].IsOptional = true;
        draft.Stages[0].WaitHours = "two";

        IReadOnlyList<string> problems = draft.ValidateForCreate(out CreateWorkflowContract? contract);

        Assert.Null(contract);
        Assert.Contains("The workflow needs a name.", problems);
        Assert.Contains("Stage 1 needs a name.", problems);
        Assert.Contains(problems, problem => problem.StartsWith("The wait for stage 1", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.StartsWith("Make at least one stage required", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateForCreate_ZeroWait_IsSentAsNoWait()
    {
        WorkflowDraft draft = WorkflowDraft.CreateNew();
        draft.Name = "Bat holders";
        draft.Stages[0].Name = "CNC cutting";
        draft.Stages[0].WaitHours = "0";

        draft.ValidateForCreate(out CreateWorkflowContract? contract);

        Assert.Null(Assert.Single(contract!.Stages!)!.ExpectedWaitHours);
    }

    [Fact]
    public void ValidateForCreate_NoStages_ReportsProblem()
    {
        WorkflowDraft draft = WorkflowDraft.CreateNew();
        draft.Name = "Empty";
        draft.RemoveStage(draft.Stages[0]);

        IReadOnlyList<string> problems = draft.ValidateForCreate(out _);

        Assert.Contains("Add at least one stage.", problems);
    }

    [Fact]
    public void BatchDraft_SkippedOptionalStage_IsSentAndRequiredStageCannotBeSkipped()
    {
        WorkflowResponse workflow = Workflow();
        BatchCreateDraft draft = ValidBatchDraft(workflow);

        draft.SetStageIncluded(workflow.Stages[0], included: false);
        draft.SetStageIncluded(workflow.Stages[1], included: false);
        IReadOnlyList<string> problems = draft.Validate(workflow, out CreateBatchContract? contract);

        Assert.Empty(problems);
        Assert.False(draft.IsStageIncluded(workflow.Stages[0]));
        Assert.True(draft.IsStageIncluded(workflow.Stages[1]));
        Assert.Equal([s_oil], contract!.SkippedStageIds);
    }

    [Fact]
    public void BatchDraft_NothingSkipped_SendsNoSkippedStages()
    {
        WorkflowResponse workflow = Workflow();

        ValidBatchDraft(workflow).Validate(workflow, out CreateBatchContract? contract);

        Assert.Null(contract!.SkippedStageIds);
    }

    [Fact]
    public void BatchDraft_EveryStageSkipped_ReportsProblem()
    {
        WorkflowResponse workflow = new()
        {
            WorkflowId = Guid.NewGuid(),
            Name = "Finish only",
            ActiveFlag = true,
            ETag = "w",
            Stages = [new WorkflowStageResponse { StageId = s_oil, Name = "Oiling", SequenceOrder = 0, IsOptional = true }],
        };
        BatchCreateDraft draft = ValidBatchDraft(workflow);
        draft.SetStageIncluded(workflow.Stages[0], included: false);

        IReadOnlyList<string> problems = draft.Validate(workflow, out CreateBatchContract? contract);

        Assert.Null(contract);
        Assert.Contains("Keep at least one stage ticked.", problems);
    }

    [Fact]
    public void StagesFor_BatchWithItsOwnStages_UsesThemInsteadOfTheTemplate()
    {
        var batch = new ProductionBatchDetailResponse
        {
            BatchId = Guid.NewGuid(),
            WorkflowId = Guid.NewGuid(),
            Stages = [new BatchStageResponse { StageId = s_oil, Name = "Oiling", SequenceOrder = 1 }],
        };

        IReadOnlyList<StageOption> stages = WorkshopBoardBuilder.StagesFor(batch, Workflow());

        Assert.Equal([new StageOption(s_oil, "Oiling")], stages);
    }

    [Fact]
    public void Build_BatchSkippedAStage_AdvancesPastTheSkippedStage()
    {
        Guid planned = Guid.NewGuid();
        Guid sanding = Guid.NewGuid();
        WorkflowResponse workflow = new()
        {
            WorkflowId = Guid.NewGuid(),
            Name = "Boards",
            ActiveFlag = true,
            ETag = "w",
            Stages =
            [
                new WorkflowStageResponse { StageId = planned, Name = "Planned", SequenceOrder = 0 },
                new WorkflowStageResponse { StageId = s_glue, Name = "Glue-up", SequenceOrder = 1, IsOptional = true },
                new WorkflowStageResponse { StageId = sanding, Name = "Sanding", SequenceOrder = 2 },
            ],
        };
        var batch = new ProductionBatchDetailResponse
        {
            BatchId = Guid.NewGuid(),
            WorkflowId = workflow.WorkflowId,
            Status = "Planned",
            ETag = "b",
            Stages =
            [
                new BatchStageResponse { StageId = planned, Name = "Planned", SequenceOrder = 0 },
                new BatchStageResponse { StageId = sanding, Name = "Sanding", SequenceOrder = 2 },
            ],
            Lines = [new ProductionBatchLineResponse { LineId = Guid.NewGuid(), VariantId = Guid.NewGuid(), PlannedQuantity = 5, CurrentStageId = planned, ETag = "l" }],
        };

        WorkshopBoardView view = WorkshopBoardBuilder.Build([workflow], [batch], [], new Dictionary<Guid, string>());

        BoardLine line = view.Workflows[0].Stages.Single(stage => stage.StageId == planned).Lines.Single();
        Assert.Equal("Sanding", line.NextStageName);
        Assert.Equal(["Planned", "Sanding"], view.Batches[0].Stages.Select(stage => stage.Name));
    }

    private static BatchCreateDraft ValidBatchDraft(WorkflowResponse workflow)
    {
        var draft = new BatchCreateDraft { WorkflowId = workflow.WorkflowId.ToString(), TargetDate = "2026-04-02" };
        draft.Lines[0].VariantId = Guid.NewGuid().ToString();
        draft.Lines[0].Quantity = "4";
        return draft;
    }

    private static WorkflowResponse Workflow() => new()
    {
        WorkflowId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"),
        Name = "Boards",
        ActiveFlag = false,
        ETag = "w",
        Stages =
        [
            new WorkflowStageResponse { StageId = s_oil, Name = "Oiling", SequenceOrder = 1, ExpectedWaitHours = 72, IsOptional = true },
            new WorkflowStageResponse { StageId = s_glue, Name = "Glue-up", SequenceOrder = 0 },
        ],
    };
}
