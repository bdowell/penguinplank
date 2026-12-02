using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>
/// Validates the content of a workflow template an Owner creates or edits (requirements 3.1, 3.2).
/// </summary>
/// <remarks>
/// A template must keep at least one stage, because a batch starts on the first stage of its snapshot.
/// Stage order is the order of the submitted list, so reordering needs no separate field.
/// </remarks>
public static class WorkflowTemplatePolicy
{
    /// <summary>The longest permitted template or stage name, matching the column length.</summary>
    public const int MaximumNameLength = 200;

    /// <summary>The longest permitted template description, matching the column length.</summary>
    public const int MaximumDescriptionLength = 2000;

    /// <summary>The largest number of stages a template may hold.</summary>
    public const int MaximumStageCount = 50;

    /// <summary>The longest permitted expected wait in whole hours (one year).</summary>
    public const int MaximumExpectedWaitHours = 24 * 365;

    /// <summary>Validates a template's name, description, and stage drafts.</summary>
    /// <param name="name">The template name.</param>
    /// <param name="description">The optional description.</param>
    /// <param name="stages">The stages in their intended order.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure naming the first problem.</returns>
    public static Result Validate(string? name, string? description, IReadOnlyList<WorkflowStageDraft?>? stages)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Invalid("A workflow name is required.");
        }

        if (name.Trim().Length > MaximumNameLength)
        {
            return Invalid($"A workflow name cannot exceed {MaximumNameLength} characters.");
        }

        if (description is not null && description.Trim().Length > MaximumDescriptionLength)
        {
            return Invalid($"A workflow description cannot exceed {MaximumDescriptionLength} characters.");
        }

        if (stages is null || stages.Count == 0)
        {
            return Invalid("A workflow needs at least one stage.");
        }

        if (stages.Count > MaximumStageCount)
        {
            return Invalid($"A workflow cannot have more than {MaximumStageCount} stages.");
        }

        if (stages.All(stage => stage?.IsOptional == true))
        {
            return Invalid("A workflow needs at least one required stage, so every batch has somewhere to start.");
        }

        var seenStageIds = new HashSet<Guid>();
        for (int index = 0; index < stages.Count; index++)
        {
            Result stageResult = ValidateStage(stages[index], index + 1, seenStageIds);
            if (stageResult.IsFailure)
            {
                return stageResult;
            }
        }

        return Result.Success();
    }

    private static Result ValidateStage(WorkflowStageDraft? stage, int position, HashSet<Guid> seenStageIds)
    {
        if (stage is null)
        {
            return Invalid($"Stage {position} is missing.");
        }

        if (string.IsNullOrWhiteSpace(stage.Name))
        {
            return Invalid($"Stage {position} needs a name.");
        }

        if (stage.Name.Trim().Length > MaximumNameLength)
        {
            return Invalid($"The name of stage {position} cannot exceed {MaximumNameLength} characters.");
        }

        if (stage.ExpectedWaitHours is < 0 or > MaximumExpectedWaitHours)
        {
            return Invalid(
                $"The expected wait of stage {position} must be between 0 and {MaximumExpectedWaitHours} hours.");
        }

        if (stage.StageId is Guid stageId && (stageId == Guid.Empty || !seenStageIds.Add(stageId)))
        {
            return Invalid($"Stage {position} repeats or has an invalid stage identifier.");
        }

        return Result.Success();
    }

    private static Result Invalid(string message) => Result.Failure(ErrorCode.Validation, message);
}
