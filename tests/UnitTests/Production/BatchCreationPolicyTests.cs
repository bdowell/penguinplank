using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>
/// Tests for <see cref="BatchCreationPolicy"/> and <see cref="WorkflowSnapshotJson"/> (requirements 3.3, 3.4, 3.6).
/// </summary>
public sealed class BatchCreationPolicyTests
{
    private static readonly DateOnly s_start = new(2026, 6, 1);
    private static readonly Guid s_workflowId = Guid.NewGuid();

    [Fact]
    public void Validate_CompleteRequest_Succeeds()
    {
        Result result = BatchCreationPolicy.Validate(s_workflowId, s_start.AddDays(7), s_start, 3, ValidLines());

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Validate_TargetEqualToPlannedStart_Succeeds()
    {
        Result result = BatchCreationPolicy.Validate(s_workflowId, s_start, s_start, 0, ValidLines());

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Validate_TargetEarlierThanPlannedStart_ReturnsValidation()
    {
        Result result = BatchCreationPolicy.Validate(s_workflowId, s_start.AddDays(-1), s_start, 1, ValidLines());

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_MissingWorkflow_ReturnsValidation()
    {
        Assert.Equal(
            ErrorCode.Validation,
            BatchCreationPolicy.Validate(null, s_start, s_start, 1, ValidLines()).Error.Code);
        Assert.Equal(
            ErrorCode.Validation,
            BatchCreationPolicy.Validate(Guid.Empty, s_start, s_start, 1, ValidLines()).Error.Code);
    }

    [Fact]
    public void Validate_MissingTargetDate_ReturnsValidation()
    {
        Result result = BatchCreationPolicy.Validate(s_workflowId, null, s_start, 1, ValidLines());

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData(BatchCreationPolicy.MaximumPriority + 1)]
    public void Validate_MissingOrOutOfRangePriority_ReturnsValidation(int? priority)
    {
        Result result = BatchCreationPolicy.Validate(s_workflowId, s_start, s_start, priority, ValidLines());

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_NoLines_ReturnsValidation()
    {
        Assert.Equal(
            ErrorCode.Validation,
            BatchCreationPolicy.Validate(s_workflowId, s_start, s_start, 1, null).Error.Code);
        Assert.Equal(
            ErrorCode.Validation,
            BatchCreationPolicy.Validate(s_workflowId, s_start, s_start, 1, []).Error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(BatchCreationPolicy.MaximumLineQuantity + 1)]
    public void Validate_LineQuantityNotPositiveWholeInRange_ReturnsValidation(int? quantity)
    {
        BatchLineDraft[] lines = [new(Guid.NewGuid(), 2), new(Guid.NewGuid(), quantity)];

        Result result = BatchCreationPolicy.Validate(s_workflowId, s_start, s_start, 1, lines);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Contains("Line 2", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_LineWithoutVariant_ReturnsValidation()
    {
        Assert.Equal(
            ErrorCode.Validation,
            BatchCreationPolicy.Validate(s_workflowId, s_start, s_start, 1, [new BatchLineDraft(null, 1)]).Error.Code);
        Assert.Equal(
            ErrorCode.Validation,
            BatchCreationPolicy.Validate(s_workflowId, s_start, s_start, 1, [new BatchLineDraft(Guid.Empty, 1)]).Error.Code);
        Assert.Equal(
            ErrorCode.Validation,
            BatchCreationPolicy.Validate(s_workflowId, s_start, s_start, 1, [null]).Error.Code);
    }

    [Fact]
    public void Validate_TooManyLines_ReturnsValidation()
    {
        BatchLineDraft[] lines = [.. Enumerable.Range(0, BatchCreationPolicy.MaximumLineCount + 1)
            .Select(_ => new BatchLineDraft(Guid.NewGuid(), 1))];

        Result result = BatchCreationPolicy.Validate(s_workflowId, s_start, s_start, 1, lines);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void WorkflowSnapshotJson_RoundTrip_PreservesStagesInOrder()
    {
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = "Boards" };
        WorkflowStage glue = new() { Id = Guid.NewGuid(), Name = "Glue-up", SequenceOrder = 0 };
        WorkflowStage cure = new() { Id = Guid.NewGuid(), Name = "Cure", SequenceOrder = 1, ExpectedWaitHours = 24 };
        WorkflowStage retired = new() { Id = Guid.NewGuid(), Name = "Old", SequenceOrder = WorkflowStage.RetiredSequenceOrder };
        WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(workflow, [cure, retired, glue]);

        WorkflowSnapshot restored = WorkflowSnapshotJson.Deserialize(WorkflowSnapshotJson.Serialize(snapshot));

        Assert.Equal(workflow.Id, restored.WorkflowId);
        Assert.Equal("Boards", restored.WorkflowName);
        Assert.Equal([glue.Id, cure.Id], restored.Stages.Select(stage => stage.StageId));
        Assert.Equal(24, restored.Stages[1].ExpectedWaitHours);
    }

    [Fact]
    public void WorkflowSnapshotJson_Deserialize_UnreadableText_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => WorkflowSnapshotJson.Deserialize("not json"));
    }

    private static BatchLineDraft[] ValidLines() => [new(Guid.NewGuid(), 4)];
}
