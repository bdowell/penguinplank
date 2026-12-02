using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>
/// Tests for optional workflow stages: which stages a new batch includes, the rule that a workflow keeps at least one
/// required stage, and edits keeping the optional flag.
/// </summary>
public sealed class OptionalWorkflowStageTests
{
    private static readonly ProductionWorkflow s_workflow = new() { Id = Guid.NewGuid(), Name = "Boards", ActiveFlag = true };

    [Fact]
    public void CaptureForBatch_NoSkips_IncludesEveryActiveStageInOrder()
    {
        List<WorkflowStage> stages = Stages();

        Result<WorkflowSnapshot> result = WorkflowSnapshotPolicy.CaptureForBatch(s_workflow, stages, skippedStageIds: null);

        Assert.True(result.IsSuccess);
        Assert.Equal(["Planned", "Glue-up", "Router roundover", "Sanding", "Ready"], result.Value.Stages.Select(stage => stage.Name));
    }

    [Fact]
    public void CaptureForBatch_SkippedOptionalStages_LeavesThemOutAndKeepsOrderAndPositions()
    {
        List<WorkflowStage> stages = Stages();

        Result<WorkflowSnapshot> result = WorkflowSnapshotPolicy.CaptureForBatch(
            s_workflow,
            stages,
            [Named(stages, "Glue-up").Id]);

        Assert.True(result.IsSuccess);
        Assert.Equal(["Planned", "Router roundover", "Sanding", "Ready"], result.Value.Stages.Select(stage => stage.Name));
        Assert.Equal([0, 2, 3, 4], result.Value.Stages.Select(stage => stage.SequenceOrder));
    }

    [Fact]
    public void CaptureForBatch_SkippedRequiredStage_ReturnsValidationNamingTheStage()
    {
        List<WorkflowStage> stages = Stages();

        Result<WorkflowSnapshot> result = WorkflowSnapshotPolicy.CaptureForBatch(s_workflow, stages, [Named(stages, "Sanding").Id]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Contains("Sanding", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptureForBatch_SkippedStageFromAnotherWorkflowOrRetired_ReturnsValidation()
    {
        List<WorkflowStage> stages = Stages();
        WorkflowStage retired = Named(stages, "Router roundover");
        retired.SequenceOrder = WorkflowStage.RetiredSequenceOrder;

        Result<WorkflowSnapshot> unknown = WorkflowSnapshotPolicy.CaptureForBatch(s_workflow, stages, [Guid.NewGuid()]);
        Result<WorkflowSnapshot> retiredSkip = WorkflowSnapshotPolicy.CaptureForBatch(s_workflow, stages, [retired.Id]);

        Assert.Equal(ErrorCode.Validation, unknown.Error.Code);
        Assert.Equal(ErrorCode.Validation, retiredSkip.Error.Code);
    }

    [Fact]
    public void CaptureForBatch_EveryStageSkipped_ReturnsValidation()
    {
        WorkflowStage only = new() { Id = Guid.NewGuid(), Name = "Oiling", SequenceOrder = 0, IsOptional = true };

        Result<WorkflowSnapshot> result = WorkflowSnapshotPolicy.CaptureForBatch(s_workflow, [only], [only.Id]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void CaptureForBatch_NoActiveStages_ReturnsValidation()
    {
        Result<WorkflowSnapshot> result = WorkflowSnapshotPolicy.CaptureForBatch(s_workflow, [], skippedStageIds: []);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_EveryStageOptional_ReturnsValidation()
    {
        Result result = WorkflowTemplatePolicy.Validate(
            "Boards",
            null,
            [new WorkflowStageDraft(null, "Glue-up", null, IsOptional: true), new WorkflowStageDraft(null, "Oiling", 24, IsOptional: true)]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_SomeStagesOptional_Succeeds()
    {
        Result result = WorkflowTemplatePolicy.Validate(
            "Boards",
            null,
            [new WorkflowStageDraft(null, "Planned", null), new WorkflowStageDraft(null, "Glue-up", 24, IsOptional: true)]);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Plan_EditedStages_KeepTheOptionalFlag()
    {
        Guid kept = Guid.NewGuid();

        Result<WorkflowStageEditPlan> plan = WorkflowStageEditPlanner.Plan(
            [kept],
            [new WorkflowStageDraft(kept, "Glue-up", 24, IsOptional: true), new WorkflowStageDraft(null, "Ready", null)]);

        Assert.True(plan.IsSuccess);
        Assert.Equal([true, false], plan.Value.Stages.Select(stage => stage.IsOptional));
    }

    private static List<WorkflowStage> Stages() =>
    [
        new() { Id = Guid.NewGuid(), ProductionWorkflowId = s_workflow.Id, Name = "Ready", SequenceOrder = 4 },
        new() { Id = Guid.NewGuid(), ProductionWorkflowId = s_workflow.Id, Name = "Planned", SequenceOrder = 0 },
        new() { Id = Guid.NewGuid(), ProductionWorkflowId = s_workflow.Id, Name = "Glue-up", SequenceOrder = 1, ExpectedWaitHours = 24, IsOptional = true },
        new() { Id = Guid.NewGuid(), ProductionWorkflowId = s_workflow.Id, Name = "Router roundover", SequenceOrder = 2, IsOptional = true },
        new() { Id = Guid.NewGuid(), ProductionWorkflowId = s_workflow.Id, Name = "Sanding", SequenceOrder = 3 },
    ];

    private static WorkflowStage Named(List<WorkflowStage> stages, string name) => stages.Single(stage => stage.Name == name);
}
