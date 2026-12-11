using PenguinPlank.Contracts.Production;

namespace PenguinPlank.Web.Operations;

/// <summary>One stage shown in a workflow stepper.</summary>
/// <param name="Name">The stage name.</param>
/// <param name="IsOptional">Whether a batch may leave this stage out.</param>
/// <param name="WaitHours">The expected wait in hours, or <see langword="null"/> when the stage has no wait.</param>
public sealed record StagePill(string Name, bool IsOptional, int? WaitHours);

/// <summary>Builds the <see cref="StagePill"/> list shown for a workflow.</summary>
public static class StageStepperBuilder
{
    /// <summary>Builds one pill per stage, ordered by sequence order. Stages with equal order keep their input order.</summary>
    /// <param name="stages">The workflow stages in any order.</param>
    /// <returns>The pills. <see cref="StagePill.WaitHours"/> is set only when the expected wait is greater than zero.</returns>
    public static IReadOnlyList<StagePill> Build(IEnumerable<WorkflowStageResponse> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);

        return stages
            .OrderBy(stage => stage.SequenceOrder)
            .Select(stage => new StagePill(
                stage.Name,
                stage.IsOptional,
                stage.ExpectedWaitHours is > 0 ? stage.ExpectedWaitHours : null))
            .ToList();
    }

    /// <summary>Counts every stage, optional ones included.</summary>
    /// <param name="stages">The workflow stages.</param>
    /// <returns>The value for the "Total stages" column.</returns>
    public static int Total(IEnumerable<WorkflowStageResponse> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return stages.Count();
    }

    /// <summary>Counts the optional stages.</summary>
    /// <param name="stages">The workflow stages.</param>
    /// <returns>The number of stages that may be left out.</returns>
    public static int OptionalCount(IEnumerable<WorkflowStageResponse> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return stages.Count(stage => stage.IsOptional);
    }
}
