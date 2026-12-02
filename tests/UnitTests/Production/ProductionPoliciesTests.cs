using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>
/// Tests for the pure production policies (requirements 3.4, 4.2, 4.4, 4.5, 4.7, 4.8, 4.9, 5.1, 5.2).
/// </summary>
public class ProductionPoliciesTests
{
    private static readonly DateTimeOffset s_entered = new(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Capture_UnorderedStages_ReturnsStagesInSequenceOrder()
    {
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = "Boards" };
        WorkflowStage second = new() { Id = Guid.NewGuid(), Name = "Sand", SequenceOrder = 1, ExpectedWaitHours = 4 };
        WorkflowStage first = new() { Id = Guid.NewGuid(), Name = "Glue", SequenceOrder = 0, ExpectedWaitHours = 0 };

        WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(workflow, [second, first]);

        Assert.Equal(workflow.Id, snapshot.WorkflowId);
        Assert.Equal([first.Id, second.Id], snapshot.Stages.Select(stage => stage.StageId));
        Assert.Equal(4, snapshot.Stages[1].ExpectedWaitHours);
    }

    [Fact]
    public void Capture_StageEditedAfterCapture_SnapshotUnchanged()
    {
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = "Boards" };
        WorkflowStage stage = new() { Id = Guid.NewGuid(), Name = "Glue", SequenceOrder = 0 };

        WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(workflow, [stage]);
        stage.Name = "Renamed";
        workflow.Name = "Other";

        Assert.Equal("Glue", snapshot.Stages[0].Name);
        Assert.Equal("Boards", snapshot.WorkflowName);
    }

    [Fact]
    public void ValidateStageInSnapshot_KnownStage_Succeeds()
    {
        var stage = new WorkflowStage { Id = Guid.NewGuid(), Name = "Glue" };
        WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(new ProductionWorkflow(), [stage]);

        Assert.True(WorkflowSnapshotPolicy.ValidateStageInSnapshot(snapshot, stage.Id).IsSuccess);
    }

    [Fact]
    public void ValidateStageInSnapshot_UnknownStage_Fails()
    {
        WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(new ProductionWorkflow(), []);

        Result result = WorkflowSnapshotPolicy.ValidateStageInSnapshot(snapshot, Guid.NewGuid());

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(10, new[] { 10 }, true)]
    [InlineData(10, new[] { 4, 6 }, true)]
    [InlineData(10, new[] { 4, 5 }, false)]
    [InlineData(10, new[] { 11 }, false)]
    [InlineData(10, new[] { 10, 0 }, false)]
    [InlineData(10, new[] { 12, -2 }, false)]
    [InlineData(10, new int[0], false)]
    public void ValidateQuantitiesSumToParent_Scenarios_MatchExpectation(int parent, int[] sublots, bool expected)
    {
        Result result = SublotSplitPolicy.ValidateQuantitiesSumToParent(parent, sublots);

        Assert.Equal(expected, result.IsSuccess);
    }

    [Fact]
    public void Calculate_AddsWaitHours()
    {
        Assert.Equal(s_entered.AddHours(24), WaitUntilPolicy.Calculate(s_entered, 24));
        Assert.Equal(s_entered, WaitUntilPolicy.Calculate(s_entered, 0));
    }

    [Fact]
    public void Calculate_NegativeHours_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WaitUntilPolicy.Calculate(s_entered, -1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidateTransitionAllowed_NoWaitRecorded_Succeeds(bool ownerOverride)
    {
        Assert.True(WaitUntilPolicy.ValidateTransitionAllowed(s_entered, null, ownerOverride, null).IsSuccess);
    }

    [Fact]
    public void ValidateTransitionAllowed_WaitElapsedExactly_Succeeds()
    {
        Assert.True(WaitUntilPolicy.ValidateTransitionAllowed(s_entered, s_entered, false, null).IsSuccess);
    }

    [Fact]
    public void ValidateTransitionAllowed_WaitActiveWithoutOverride_RejectsWithRemainingWait()
    {
        Result result = WaitUntilPolicy.ValidateTransitionAllowed(s_entered, s_entered.AddMinutes(90), false, "ignored");

        Assert.Equal(ErrorCode.WaitPeriodActive, result.Error.Code);
        Assert.Contains("90", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateTransitionAllowed_OverrideWithoutReason_Rejects(string? reason)
    {
        Result result = WaitUntilPolicy.ValidateTransitionAllowed(s_entered, s_entered.AddHours(1), true, reason);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void ValidateTransitionAllowed_OverrideWithReason_Succeeds()
    {
        Assert.True(
            WaitUntilPolicy.ValidateTransitionAllowed(s_entered, s_entered.AddHours(1), true, "Oil is dry").IsSuccess);
    }

    [Theory]
    [InlineData(10, 10, 0, 0, true)]
    [InlineData(10, 6, 3, 1, true)]
    [InlineData(10, 6, 3, 0, false)]
    [InlineData(10, 8, 3, 0, false)]
    [InlineData(0, 0, 0, 0, true)]
    public void ValidateDispositionSumsToQuantity_SumScenarios_MatchExpectation(
        int quantity,
        int accepted,
        int rework,
        int scrap,
        bool expected)
    {
        Result result = QualityDispositionPolicy.ValidateDispositionSumsToQuantity(quantity, accepted, rework, scrap);

        Assert.Equal(expected, result.IsSuccess);
        if (!expected)
        {
            Assert.Equal(ErrorCode.DispositionIncomplete, result.Error.Code);
        }
    }

    [Fact]
    public void ValidateDispositionSumsToQuantity_NegativeComponent_RejectsEvenWhenSumMatches()
    {
        Result result = QualityDispositionPolicy.ValidateDispositionSumsToQuantity(10, 12, -2, 0);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }
}
