using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>Tests for the pure workflow template rules (requirements 3.1, 3.2, 3.5).</summary>
public class WorkflowTemplatePolicyTests
{
    [Fact]
    public void Validate_NamedStagesWithOptionalWaits_Succeeds()
    {
        Result result = WorkflowTemplatePolicy.Validate(
            "Boards",
            null,
            [Draft("Glue-up", null), Draft("Oiling", 24)]);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankName_ReturnsValidation(string? name)
    {
        Result result = WorkflowTemplatePolicy.Validate(name, null, [Draft("Glue-up", null)]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_NoStages_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, WorkflowTemplatePolicy.Validate("Boards", null, []).Error.Code);
        Assert.Equal(ErrorCode.Validation, WorkflowTemplatePolicy.Validate("Boards", null, null).Error.Code);
    }

    [Fact]
    public void Validate_NullStageEntry_ReturnsValidation()
    {
        Result result = WorkflowTemplatePolicy.Validate("Boards", null, [null]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_BlankStageName_ReturnsValidation()
    {
        Result result = WorkflowTemplatePolicy.Validate("Boards", null, [Draft(" ", null)]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(WorkflowTemplatePolicy.MaximumExpectedWaitHours + 1)]
    public void Validate_WaitOutOfRange_ReturnsValidation(int hours)
    {
        Result result = WorkflowTemplatePolicy.Validate("Boards", null, [Draft("Cure", hours)]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(WorkflowTemplatePolicy.MaximumExpectedWaitHours)]
    public void Validate_WaitAtBoundary_Succeeds(int hours)
    {
        Assert.True(WorkflowTemplatePolicy.Validate("Boards", null, [Draft("Cure", hours)]).IsSuccess);
    }

    [Fact]
    public void Validate_TooManyStages_ReturnsValidation()
    {
        WorkflowStageDraft[] stages = [.. Enumerable.Range(0, WorkflowTemplatePolicy.MaximumStageCount + 1)
            .Select(index => Draft($"Stage {index}", null))];

        Assert.Equal(ErrorCode.Validation, WorkflowTemplatePolicy.Validate("Boards", null, stages).Error.Code);
    }

    [Fact]
    public void Validate_OverlongNames_ReturnsValidation()
    {
        string tooLong = new('x', WorkflowTemplatePolicy.MaximumNameLength + 1);

        Assert.Equal(ErrorCode.Validation, WorkflowTemplatePolicy.Validate(tooLong, null, [Draft("A", null)]).Error.Code);
        Assert.Equal(ErrorCode.Validation, WorkflowTemplatePolicy.Validate("Boards", null, [Draft(tooLong, null)]).Error.Code);
    }

    [Fact]
    public void Validate_DuplicateStageIdentifier_ReturnsValidation()
    {
        Guid id = Guid.NewGuid();

        Result result = WorkflowTemplatePolicy.Validate(
            "Boards",
            null,
            [new WorkflowStageDraft(id, "A", null), new WorkflowStageDraft(id, "B", null)]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Capture_RetiredStage_IsLeftOutOfSnapshot()
    {
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = "Boards" };
        WorkflowStage kept = new() { Id = Guid.NewGuid(), Name = "Glue", SequenceOrder = 0 };
        WorkflowStage retired = new() { Id = Guid.NewGuid(), Name = "Old", SequenceOrder = WorkflowStage.RetiredSequenceOrder };

        WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(workflow, [retired, kept]);

        Assert.Equal([kept.Id], snapshot.Stages.Select(stage => stage.StageId));
    }

    private static WorkflowStageDraft Draft(string name, int? waitHours) => new(null, name, waitHours);
}
