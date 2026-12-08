using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class WorkshopSwimLanesTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_cut = Guid.NewGuid();
    private static readonly Guid s_sand = Guid.NewGuid();

    [Fact]
    public void Build_SublotsOfOneProductAtAStage_BecomeOneChipWithTheTotal()
    {
        Guid batch = Guid.NewGuid();
        WorkshopBoardView view = Board(
            [Line(batch, "Board", 3, s_cut), Line(batch, "Board", 2, s_cut), Line(batch, "Board", 1, s_sand)],
            [Batch(batch, "Faire order FA-1")]);

        SwimLane lane = Assert.Single(WorkshopSwimLanes.Build(view, s_now));

        Assert.Equal(6, lane.Units);
        SwimLaneItem cut = Assert.Single(lane.Stages[0].Items);
        Assert.Equal((5, "Faire order FA-1"), (cut.Quantity, cut.OrderLabel));
        Assert.Equal(1, lane.Stages[1].Units);
    }

    [Fact]
    public void Build_Stage_ListsOverdueWorkFirstThenByTargetDate()
    {
        Guid late = Guid.NewGuid();
        Guid soon = Guid.NewGuid();
        Guid later = Guid.NewGuid();
        WorkshopBoardView view = Board(
            [
                Line(later, "Tray", 1, s_cut, target: new DateOnly(2026, 12, 30)),
                Line(soon, "Board", 1, s_cut, target: new DateOnly(2026, 12, 10)),
                Line(late, "Bowl", 1, s_cut, target: new DateOnly(2026, 12, 20), overdue: true),
            ],
            []);

        SwimLane lane = Assert.Single(WorkshopSwimLanes.Build(view, s_now));

        Assert.Equal(["Bowl", "Board", "Tray"], lane.Stages[0].Items.Select(item => item.Label));
    }

    [Fact]
    public void Build_RunningWait_MarksTheChipWaiting()
    {
        WorkshopBoardView view = Board(
            [Line(Guid.NewGuid(), "Board", 1, s_cut, waitUntil: s_now.AddHours(1)), Line(Guid.NewGuid(), "Tray", 1, s_cut, waitUntil: s_now.AddHours(-1))],
            []);

        SwimLaneItem[] items = [.. Assert.Single(WorkshopSwimLanes.Build(view, s_now)).Stages[0].Items];

        Assert.True(items.Single(item => item.Label == "Board").IsWaiting);
        Assert.False(items.Single(item => item.Label == "Tray").IsWaiting);
    }

    [Fact]
    public void Build_WorkflowWithNothingInProduction_HasNoLane()
    {
        var empty = new BoardWorkflow(Guid.NewGuid(), "Empty", [new BoardStage(s_cut, "Cut", [])]);

        Assert.Empty(WorkshopSwimLanes.Build(new WorkshopBoardView([empty], []), s_now));
    }

    private static WorkshopBoardView Board(IReadOnlyList<BoardLine> lines, IReadOnlyList<BoardBatch> batches) =>
        new(
            [
                new BoardWorkflow(Guid.NewGuid(), "Boards",
                [
                    new BoardStage(s_cut, "Cut", [.. lines.Where(line => line.StageId == s_cut)]),
                    new BoardStage(s_sand, "Sand", [.. lines.Where(line => line.StageId == s_sand)]),
                ]),
            ],
            batches);

    private static BoardLine Line(
        Guid batchId,
        string label,
        int quantity,
        Guid stageId,
        DateOnly? target = null,
        bool overdue = false,
        DateTimeOffset? waitUntil = null) =>
        new(batchId, Guid.NewGuid(), label, quantity, stageId, "Stage", null, null, waitUntil, "e", 0, target, overdue, false, false);

    private static BoardBatch Batch(Guid batchId, string? orderLabel) =>
        new(batchId, Guid.NewGuid(), "Boards", "Planned", 0, null, 1, 0, false, false, [], [], SourceOrderLabel: orderLabel);
}
