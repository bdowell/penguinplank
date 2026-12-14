namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of checking the Page tasks.</summary>
/// <param name="MissingTasks">The required tasks that are absent, in the order the policy requires them.</param>
public sealed record PageTaskDecision(IReadOnlyList<string> MissingTasks)
{
    /// <summary>Gets a value indicating whether every required task is present.</summary>
    public bool IsAllowed => MissingTasks.Count == 0;
}
