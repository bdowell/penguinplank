using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>Tests for mapping an edited stage list onto existing stages (requirement 3.2).</summary>
public class WorkflowStageEditPlannerTests
{
    private static readonly Guid s_glue = Guid.NewGuid();
    private static readonly Guid s_sand = Guid.NewGuid();
    private static readonly Guid s_oil = Guid.NewGuid();

    [Fact]
    public void Plan_ReorderedStages_KeepsIdentityAndAssignsNewOrder()
    {
        Result<WorkflowStageEditPlan> result = WorkflowStageEditPlanner.Plan(
            [s_glue, s_sand, s_oil],
            [new(s_oil, "Oiling", 12), new(s_glue, "Glue-up", null), new(s_sand, "Sanding", null)]);

        WorkflowStageEditPlan plan = result.Value;
        Assert.Equal([s_oil, s_glue, s_sand], plan.Stages.Select(stage => stage.ExistingStageId!.Value));
        Assert.Equal([0, 1, 2], plan.Stages.Select(stage => stage.SequenceOrder));
        Assert.Equal(12, plan.Stages[0].ExpectedWaitHours);
        Assert.Equal(0, plan.Stages[1].ExpectedWaitHours);
        Assert.Empty(plan.RetiredStageIds);
    }

    [Fact]
    public void Plan_OmittedStage_IsRetired()
    {
        Result<WorkflowStageEditPlan> result = WorkflowStageEditPlanner.Plan(
            [s_glue, s_sand, s_oil],
            [new(s_glue, "Glue-up", null), new(s_oil, "Oiling", null)]);

        Assert.Equal([s_sand], result.Value.RetiredStageIds);
        Assert.Equal([0, 1], result.Value.Stages.Select(stage => stage.SequenceOrder));
    }

    [Fact]
    public void Plan_DraftWithoutIdentifier_IsNewStageWithTrimmedName()
    {
        Result<WorkflowStageEditPlan> result = WorkflowStageEditPlanner.Plan(
            [s_glue],
            [new(s_glue, "Glue-up", null), new(null, "  Cure  ", 48)]);

        PlannedWorkflowStage added = result.Value.Stages[1];
        Assert.Null(added.ExistingStageId);
        Assert.Equal("Cure", added.Name);
        Assert.Equal(48, added.ExpectedWaitHours);
    }

    [Fact]
    public void Plan_UnknownStageIdentifier_ReturnsValidation()
    {
        Result<WorkflowStageEditPlan> result = WorkflowStageEditPlanner.Plan(
            [s_glue],
            [new(Guid.NewGuid(), "Other", null)]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }
}
