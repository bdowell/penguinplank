using PenguinPlank.Domain.Dashboard;

namespace UnitTests.Dashboard;

/// <summary>Unit tests for <see cref="BlockedStagePolicy"/> (requirement 13.3).</summary>
public sealed class BlockedStagePolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 6, 10, 17, 0, 0, TimeSpan.Zero);

    private static readonly WorkflowStageReference s_glueUp = new(Guid.NewGuid(), "Glue-up", 0);
    private static readonly WorkflowStageReference s_retired = new(Guid.NewGuid(), "Old step", -1);
    private static readonly WorkflowStageReference s_cure = new(Guid.NewGuid(), "Cure", 1);
    private static readonly WorkflowStageReference s_sand = new(Guid.NewGuid(), "Sand", 2);

    private static readonly WorkflowStageReference[] s_stages = [s_sand, s_retired, s_glueUp, s_cure];

    [Fact]
    public void Find_WaitActive_ReturnsBlockedLineWithStageNameAndNextStage()
    {
        OpenLineStageInput line = Line(s_cure, remaining: 7, waitUntil: s_now.AddHours(3));

        IReadOnlyList<BlockedStage> result = BlockedStagePolicy.Find([line], s_now);

        BlockedStage blocked = Assert.Single(result);
        Assert.Equal(("Cure", "Sand", 7, s_now.AddHours(3)), (blocked.StageName, blocked.NextStageName, blocked.RemainingQuantity, blocked.WaitUntilUtc));
        Assert.Equal((line.LineId, line.BatchId, s_cure.StageId), (blocked.LineId, blocked.BatchId, blocked.StageId));
    }

    [Fact]
    public void Find_WaitEndedAtOrBeforeNowOrAbsent_IsNotBlocked()
    {
        OpenLineStageInput[] lines =
        [
            Line(s_cure, 5, s_now),
            Line(s_cure, 5, s_now.AddMinutes(-1)),
            Line(s_cure, 5, waitUntil: null),
        ];

        Assert.Empty(BlockedStagePolicy.Find(lines, s_now));
    }

    [Fact]
    public void Find_MultipleBlocked_OrdersByEndOfWaitThenLineId()
    {
        OpenLineStageInput later = Line(s_cure, 1, s_now.AddHours(5));
        OpenLineStageInput sooner = Line(s_cure, 1, s_now.AddHours(1));

        IReadOnlyList<BlockedStage> result = BlockedStagePolicy.Find([later, sooner], s_now);

        Assert.Equal([sooner.LineId, later.LineId], result.Select(item => item.LineId));
    }

    [Fact]
    public void Find_LastStage_HasNoNextStage()
    {
        IReadOnlyList<BlockedStage> result = BlockedStagePolicy.Find([Line(s_sand, 2, s_now.AddHours(1))], s_now);

        Assert.Null(Assert.Single(result).NextStageName);
    }

    [Fact]
    public void FindNextStage_SkipsRetiredStages()
    {
        WorkflowStageReference[] stages = [s_glueUp, new(Guid.NewGuid(), "Retired middle", -1), s_sand];

        WorkflowStageReference? next = BlockedStagePolicy.FindNextStage(stages, s_glueUp);

        Assert.Equal(s_sand, next);
    }

    [Fact]
    public void FindNextStage_UnknownCurrentStage_ReturnsNull()
    {
        Assert.Null(BlockedStagePolicy.FindNextStage(s_stages, current: null));
    }

    [Fact]
    public void Find_StageMissingFromWorkflow_KeepsLineWithUnknownStageName()
    {
        var line = new OpenLineStageInput(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, s_now.AddHours(1), s_stages);

        BlockedStage blocked = Assert.Single(BlockedStagePolicy.Find([line], s_now));

        Assert.Null(blocked.StageName);
        Assert.Null(blocked.NextStageName);
    }

    [Fact]
    public void Find_NullLines_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => BlockedStagePolicy.Find(null!, s_now));
    }

    private static OpenLineStageInput Line(WorkflowStageReference stage, int remaining, DateTimeOffset? waitUntil) =>
        new(Guid.NewGuid(), Guid.NewGuid(), stage.StageId, remaining, waitUntil, s_stages);
}
