using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class StageStepperBuilderTests
{
    [Fact]
    public void Build_OutOfOrderInput_SortsBySequenceOrder()
    {
        WorkflowStageResponse[] stages =
        [
            Stage("Finish", 2),
            Stage("Cut", 0),
            Stage("Sand", 1),
        ];

        IReadOnlyList<StagePill> pills = StageStepperBuilder.Build(stages);

        Assert.Equal(["Cut", "Sand", "Finish"], pills.Select(pill => pill.Name));
    }

    [Fact]
    public void Build_EqualSequenceOrder_KeepsInputOrder()
    {
        WorkflowStageResponse[] stages = [Stage("B", 1), Stage("A", 1)];

        IReadOnlyList<StagePill> pills = StageStepperBuilder.Build(stages);

        Assert.Equal(["B", "A"], pills.Select(pill => pill.Name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-3)]
    public void Build_NullZeroOrNegativeWait_HasNoWaitHours(int? waitHours)
    {
        IReadOnlyList<StagePill> pills = StageStepperBuilder.Build([Stage("Cure", 0, waitHours: waitHours)]);

        Assert.Null(Assert.Single(pills).WaitHours);
    }

    [Fact]
    public void Build_OptionalAndTimedStage_KeepsBoth()
    {
        IReadOnlyList<StagePill> pills = StageStepperBuilder.Build([Stage("Cure", 0, isOptional: true, waitHours: 24)]);

        Assert.Equal(new StagePill("Cure", true, 24), Assert.Single(pills));
    }

    [Fact]
    public void Build_EmptyList_ReturnsNoPills()
    {
        Assert.Empty(StageStepperBuilder.Build([]));
    }

    [Fact]
    public void TotalAndOptionalCount_MixedStages_CountAllAndOptional()
    {
        WorkflowStageResponse[] stages = [Stage("A", 0), Stage("B", 1, isOptional: true), Stage("C", 2, isOptional: true)];

        Assert.Equal((3, 2), (StageStepperBuilder.Total(stages), StageStepperBuilder.OptionalCount(stages)));
    }

    [Fact]
    public void TotalAndOptionalCount_EmptyList_AreZero()
    {
        Assert.Equal((0, 0), (StageStepperBuilder.Total([]), StageStepperBuilder.OptionalCount([])));
    }

    private static WorkflowStageResponse Stage(string name, int order, bool isOptional = false, int? waitHours = null)
    {
        return new WorkflowStageResponse
        {
            StageId = Guid.NewGuid(),
            Name = name,
            SequenceOrder = order,
            IsOptional = isOptional,
            ExpectedWaitHours = waitHours,
        };
    }
}
