using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>Unit tests for <see cref="BatchCompletionPolicy"/> (requirements 5.1, 5.2, 5.7, 5.8).</summary>
public sealed class BatchCompletionPolicyTests
{
    private static readonly Guid s_lineA = Guid.NewGuid();
    private static readonly Guid s_lineB = Guid.NewGuid();
    private static readonly Guid s_stage = Guid.NewGuid();
    private static readonly WorkflowSnapshot s_snapshot = new(
        Guid.NewGuid(),
        "Boards",
        [new WorkflowSnapshotStage(s_stage, "Sand", 0, 0)]);

    [Fact]
    public void Validate_EveryLineSumsToQuantity_Succeeds()
    {
        Result result = BatchCompletionPolicy.Validate(
            [new CompletableLine(s_lineA, 10), new CompletableLine(s_lineB, 4)],
            [
                new LineDisposition(s_lineA, 6, 3, 1, s_stage, "cracked"),
                new LineDisposition(s_lineB, 4, 0, 0, null, null),
            ],
            s_snapshot);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Validate_LineWithoutDisposition_ReturnsDispositionIncomplete()
    {
        Result result = BatchCompletionPolicy.Validate(
            [new CompletableLine(s_lineA, 10), new CompletableLine(s_lineB, 4)],
            [new LineDisposition(s_lineA, 10, 0, 0, null, null)],
            s_snapshot);

        Assert.Equal(ErrorCode.DispositionIncomplete, result.Error.Code);
    }

    [Theory]
    [InlineData(5, 3, 1)]
    [InlineData(10, 1, 1)]
    public void Validate_QuantitiesDoNotAddUp_ReturnsDispositionIncomplete(int accepted, int rework, int scrap)
    {
        Result result = BatchCompletionPolicy.Validate(
            [new CompletableLine(s_lineA, 10)],
            [new LineDisposition(s_lineA, accepted, rework, scrap, s_stage, "reason")],
            s_snapshot);

        Assert.Equal(ErrorCode.DispositionIncomplete, result.Error.Code);
    }

    [Fact]
    public void Validate_DispositionForUnknownLine_ReturnsValidation()
    {
        Result result = BatchCompletionPolicy.Validate(
            [new CompletableLine(s_lineA, 10)],
            [new LineDisposition(s_lineA, 10, 0, 0, null, null), new LineDisposition(s_lineB, 1, 0, 0, null, null)],
            s_snapshot);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_DuplicateDisposition_ReturnsValidation()
    {
        Result result = BatchCompletionPolicy.Validate(
            [new CompletableLine(s_lineA, 10)],
            [new LineDisposition(s_lineA, 10, 0, 0, null, null), new LineDisposition(s_lineA, 10, 0, 0, null, null)],
            s_snapshot);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validate_ReworkWithoutStageInSnapshot_ReturnsValidation(bool stageGiven)
    {
        Result result = BatchCompletionPolicy.Validate(
            [new CompletableLine(s_lineA, 10)],
            [new LineDisposition(s_lineA, 8, 2, 0, stageGiven ? Guid.NewGuid() : null, null)],
            s_snapshot);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Validate_ScrapWithoutReason_ReturnsValidation(string? reason)
    {
        Result result = BatchCompletionPolicy.Validate(
            [new CompletableLine(s_lineA, 10)],
            [new LineDisposition(s_lineA, 9, 0, 1, null, reason)],
            s_snapshot);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_NegativeQuantityThatStillSums_ReturnsValidation()
    {
        Result result = BatchCompletionPolicy.Validate(
            [new CompletableLine(s_lineA, 10)],
            [new LineDisposition(s_lineA, 12, -2, 0, s_stage, null)],
            s_snapshot);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }
}
