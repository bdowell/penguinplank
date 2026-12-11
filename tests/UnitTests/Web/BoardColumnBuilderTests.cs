using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class BoardColumnBuilderTests
{
    private static readonly string[] s_cutSandFinish = ["Cut", "Sand", "Finish"];
    private static readonly string[] s_cutFinishSand = ["Cut", "Finish", "Sand"];

    [Fact]
    public void Build_EmptyInput_ReturnsNoColumns()
    {
        Assert.Empty(BoardColumnBuilder.Build([]));
    }

    [Fact]
    public void Build_TwoWorkflowsSharingStageName_ReturnsOneColumnWithBothRows()
    {
        QueueRow first = Row(s_cutSandFinish, "Sand", 2);
        QueueRow second = Row(s_cutFinishSand, " sand ", 3);

        IReadOnlyList<BoardColumn> columns = BoardColumnBuilder.Build([first, second]);

        BoardColumn column = Assert.Single(columns);
        Assert.Equal("Sand", column.StageName);
        Assert.Equal(5, column.Units);
        Assert.Equal([first, second], column.Rows);
    }

    [Fact]
    public void Build_DifferingStageOrders_UsesSmallestIndexAcrossWorkflows()
    {
        QueueRow sandA = Row(s_cutSandFinish, "Sand", 1);
        QueueRow finishB = Row(s_cutFinishSand, "Finish", 1);
        QueueRow cutB = Row(s_cutFinishSand, "Cut", 1);

        IReadOnlyList<BoardColumn> columns = BoardColumnBuilder.Build([sandA, finishB, cutB]);

        // Sand is index 1 in the first workflow; Finish is index 1 in the second and 2 in the first. Tie goes by name.
        Assert.Equal(["Cut", "Finish", "Sand"], columns.Select(column => column.StageName));
    }

    [Fact]
    public void Build_LineWithNoStage_FormsLeadingNotStartedColumn()
    {
        QueueRow started = Row(s_cutSandFinish, "Cut", 1);
        QueueRow notStarted = Row(s_cutSandFinish, null, 4);

        IReadOnlyList<BoardColumn> columns = BoardColumnBuilder.Build([started, notStarted]);

        Assert.Equal(["Not started", "Cut"], columns.Select(column => column.StageName));
        Assert.Equal(4, columns[0].Units);
    }

    [Fact]
    public void Build_RowWithBlockedStage_SortsAfterKnownStages()
    {
        QueueRow blocked = Row(s_cutSandFinish, "Retired", 1);
        QueueRow finish = Row(s_cutSandFinish, "Finish", 1);

        IReadOnlyList<BoardColumn> columns = BoardColumnBuilder.Build([blocked, finish]);

        Assert.Equal(["Finish", "Retired"], columns.Select(column => column.StageName));
        Assert.Same(blocked, Assert.Single(columns[1].Rows));
    }

    private static QueueRow Row(string[] stageNames, string? current, int quantity)
    {
        IReadOnlyList<StageOption> stages = [.. stageNames.Select(name => new StageOption(Guid.NewGuid(), name))];
        BoardLine line = new(
            Guid.NewGuid(), Guid.NewGuid(), "SKU", quantity, current is null ? null : Guid.NewGuid(), current ?? "Not started",
            null, null, null, "e", 0, null, false, false, false, Guid.NewGuid());
        BoardBatch batch = new(line.BatchId, Guid.NewGuid(), "Boards", "Planned", 0, null, quantity, 0, false, false, [line], stages);
        return new QueueRow(line, batch, "Board", null, null, 1, stages.Count, QueueReadiness.Ready, new WaitStatus(false, string.Empty));
    }
}
