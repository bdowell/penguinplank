using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class BulkAdvancePlannerTests
{
    private static readonly Guid s_cut = Guid.NewGuid();
    private static readonly Guid s_sand = Guid.NewGuid();
    private static readonly IReadOnlyList<StageOption> s_stages = [new(s_cut, "Cut"), new(s_sand, "Sand")];

    [Fact]
    public void Plan_ReadyRow_IsAdvanced()
    {
        QueueRow row = Row(2, QueueReadiness.Ready, hasNext: true);

        BulkAdvancePlan plan = BulkAdvancePlanner.Plan([row]);

        Assert.Same(row, Assert.Single(plan.Advance));
        Assert.Empty(plan.Skipped);
    }

    [Theory]
    [InlineData(QueueReadiness.Waiting, true, SkipReason.Waiting)]
    [InlineData(QueueReadiness.Blocked, false, SkipReason.Blocked)]
    [InlineData(QueueReadiness.AtLastStage, false, SkipReason.LastStage)]
    [InlineData(QueueReadiness.Ready, false, SkipReason.LastStage)]
    public void Plan_RowThatCannotAdvance_IsSkippedWithMatchingReason(QueueReadiness readiness, bool hasNext, SkipReason expected)
    {
        QueueRow row = Row(1, readiness, hasNext);

        BulkAdvancePlan plan = BulkAdvancePlanner.Plan([row]);

        Assert.Empty(plan.Advance);
        SkippedLine skipped = Assert.Single(plan.Skipped);
        Assert.Equal((row, expected), (skipped.Row, skipped.Reason));
    }

    [Fact]
    public void Plan_EmptySelection_IsEmpty()
    {
        BulkAdvancePlan plan = BulkAdvancePlanner.Plan([]);

        Assert.Empty(plan.Advance);
        Assert.Empty(plan.Skipped);
        Assert.Equal(0, plan.SelectedUnits);
    }

    [Fact]
    public void Plan_MixedSelection_KeepsInputOrderAndSumsAllUnits()
    {
        QueueRow first = Row(1, QueueReadiness.Ready, true);
        QueueRow waiting = Row(2, QueueReadiness.Waiting, true);
        QueueRow second = Row(4, QueueReadiness.Ready, true);
        QueueRow last = Row(8, QueueReadiness.AtLastStage, false);

        BulkAdvancePlan plan = BulkAdvancePlanner.Plan([first, waiting, second, last]);

        Assert.Equal([first, second], plan.Advance);
        Assert.Equal([waiting, last], plan.Skipped.Select(skipped => skipped.Row));
        Assert.Equal(15, plan.SelectedUnits);
    }

    private static QueueRow Row(int quantity, QueueReadiness readiness, bool hasNext)
    {
        Guid batchId = Guid.NewGuid();
        BoardLine line = new(
            batchId, Guid.NewGuid(), "Board", quantity, s_cut, "Cut", hasNext ? s_sand : null, hasNext ? "Sand" : null,
            null, "e", 0, null, false, false, false, Guid.NewGuid());
        BoardBatch batch = new(batchId, Guid.Empty, "Boards", "Planned", 0, null, quantity, 0, false, false, [line], s_stages);
        return new QueueRow(line, batch, "Board", null, null, 1, 2, readiness, new WaitStatus(false, string.Empty));
    }
}
