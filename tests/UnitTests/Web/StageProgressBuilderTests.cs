using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class StageProgressBuilderTests
{
    [Fact]
    public void Build_UnknownStage_HasNoFillOrText()
    {
        StageProgress progress = StageProgressBuilder.Build(0, 4);

        Assert.Equal((0, 4, false, (string?)null, "Unknown stage"), (progress.Filled, progress.Total, progress.IsContinuous, progress.Text, progress.AccessibleText));
    }

    [Fact]
    public void Build_OneOfOne_FillsTheOnlySegment()
    {
        StageProgress progress = StageProgressBuilder.Build(1, 1);

        Assert.Equal((1, 1, false, "stage 1 of 1", "Stage 1 of 1"), (progress.Filled, progress.Total, progress.IsContinuous, progress.Text, progress.AccessibleText));
    }

    [Fact]
    public void Build_TenStages_StaysSegmented()
    {
        StageProgress progress = StageProgressBuilder.Build(7, 10);

        Assert.Equal((7, 10, false, "stage 7 of 10"), (progress.Filled, progress.Total, progress.IsContinuous, progress.Text));
    }

    [Fact]
    public void Build_ElevenStages_IsContinuous()
    {
        StageProgress progress = StageProgressBuilder.Build(11, 11);

        Assert.Equal((11, 11, true, "stage 11 of 11"), (progress.Filled, progress.Total, progress.IsContinuous, progress.Text));
    }

    [Theory]
    [InlineData(9, 3, 3)]
    [InlineData(-2, 3, 0)]
    [InlineData(2, -1, 0)]
    public void Build_OutOfRangeInput_ClampsWithoutThrowing(int stageNumber, int stageCount, int expectedFilled)
    {
        StageProgress progress = StageProgressBuilder.Build(stageNumber, stageCount);

        Assert.Equal(expectedFilled, progress.Filled);
        Assert.InRange(progress.Filled, 0, progress.Total);
    }
}
