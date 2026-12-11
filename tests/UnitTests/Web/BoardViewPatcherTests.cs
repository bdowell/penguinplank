using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class BoardViewPatcherTests
{
    private static readonly Guid s_batchId = Guid.NewGuid();
    private static readonly Guid s_workflowId = Guid.NewGuid();
    private static readonly Guid s_cut = Guid.NewGuid();
    private static readonly Guid s_sand = Guid.NewGuid();
    private static readonly Guid s_finish = Guid.NewGuid();
    private static readonly Guid s_lineA = Guid.NewGuid();
    private static readonly Guid s_lineB = Guid.NewGuid();

    [Fact]
    public void ApplyProgress_MiddleStage_SetsStageAndNextStage()
    {
        WorkshopBoardView view = CreateView();

        WorkshopBoardView result = BoardViewPatcher.ApplyProgress(view, Progress(s_lineA, s_sand));

        BoardLine line = result.Batches[0].OpenLines.Single(l => l.LineId == s_lineA);
        Assert.Equal(s_sand, line.StageId);
        Assert.Equal("Sand", line.StageName);
        Assert.Equal(s_finish, line.NextStageId);
        Assert.Equal("Finish", line.NextStageName);
    }

    [Fact]
    public void ApplyProgress_MiddleStage_MovesLineToStageColumn()
    {
        WorkshopBoardView view = CreateView();

        WorkshopBoardView result = BoardViewPatcher.ApplyProgress(view, Progress(s_lineA, s_sand));

        BoardStage sand = result.Workflows[0].Stages.Single(s => s.StageId == s_sand);
        Assert.Contains(sand.Lines, l => l.LineId == s_lineA && l.StageId == s_sand);
        Assert.DoesNotContain(result.Workflows[0].Stages.Single(s => s.StageId == s_cut).Lines, l => l.LineId == s_lineA);
        Assert.Equal(view.OpenLineCount, result.OpenLineCount);
    }

    [Fact]
    public void ApplyProgress_LastStage_ClearsNextStage()
    {
        WorkshopBoardView result = BoardViewPatcher.ApplyProgress(CreateView(), Progress(s_lineA, s_finish));

        BoardLine line = result.Batches[0].OpenLines.Single(l => l.LineId == s_lineA);
        Assert.Equal("Finish", line.StageName);
        Assert.Null(line.NextStageId);
        Assert.Null(line.NextStageName);
    }

    [Fact]
    public void ApplyProgress_UnknownLineId_ReturnsViewUnchanged()
    {
        WorkshopBoardView view = CreateView();

        WorkshopBoardView result = BoardViewPatcher.ApplyProgress(view, Progress(Guid.NewGuid(), s_sand));

        Assert.Same(view, result);
    }

    [Fact]
    public void ApplyProgress_UnknownStageId_ReturnsViewUnchanged()
    {
        WorkshopBoardView view = CreateView();

        WorkshopBoardView result = BoardViewPatcher.ApplyProgress(view, Progress(s_lineA, Guid.NewGuid()));

        Assert.Same(view, result);
    }

    [Fact]
    public void ApplyProgress_OtherLine_RemainsUntouched()
    {
        WorkshopBoardView view = CreateView();
        BoardLine before = view.Batches[0].OpenLines.Single(l => l.LineId == s_lineB);

        WorkshopBoardView result = BoardViewPatcher.ApplyProgress(view, Progress(s_lineA, s_sand));

        Assert.Equal(before, result.Batches[0].OpenLines.Single(l => l.LineId == s_lineB));
        Assert.Equal(before, result.Workflows[0].Stages.Single(s => s.StageId == s_cut).Lines.Single());
    }

    [Fact]
    public void ApplyProgress_Response_CopiesETagWaitAndDoesNotMutateInput()
    {
        WorkshopBoardView view = CreateView();
        BoardLine original = view.Batches[0].OpenLines.Single(l => l.LineId == s_lineA);
        DateTimeOffset wait = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);

        WorkshopBoardView result = BoardViewPatcher.ApplyProgress(view, Progress(s_lineA, s_sand, wait, "new-etag"));

        BoardLine line = result.Batches[0].OpenLines.Single(l => l.LineId == s_lineA);
        Assert.Equal(wait, line.WaitUntilUtc);
        Assert.Equal("new-etag", line.ETag);
        Assert.Equal(s_cut, original.StageId);
        Assert.Equal("old", original.ETag);
        Assert.NotSame(view, result);
    }

    private static LineProgressResponse Progress(Guid lineId, Guid stageId, DateTimeOffset? wait = null, string eTag = "e2")
    {
        return new LineProgressResponse { LineId = lineId, CurrentStageId = stageId, WaitUntilUtc = wait, ETag = eTag };
    }

    private static WorkshopBoardView CreateView()
    {
        BoardLine lineA = Line(s_lineA);
        BoardLine lineB = Line(s_lineB);
        StageOption[] stages = [new(s_cut, "Cut"), new(s_sand, "Sand"), new(s_finish, "Finish")];
        var batch = new BoardBatch(s_batchId, s_workflowId, "Wood", "InProgress", 1, null, 4, 0, false, false, [lineA, lineB], stages);
        var workflow = new BoardWorkflow(
            s_workflowId,
            "Wood",
            [
                new BoardStage(s_cut, "Cut", [lineA, lineB]),
                new BoardStage(s_sand, "Sand", []),
                new BoardStage(s_finish, "Finish", []),
            ]);
        return new WorkshopBoardView([workflow], [batch]);
    }

    private static BoardLine Line(Guid lineId)
    {
        return new BoardLine(s_batchId, lineId, "SKU", 2, s_cut, "Cut", s_sand, "Sand", null, "old", 1, null, false, false, false);
    }
}
