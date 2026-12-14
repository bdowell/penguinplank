namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Requires the Page tasks that Facebook publishing needs.</summary>
public static class PageTaskPolicy
{
    /// <summary>The task that allows creating Page content.</summary>
    public const string CreateContent = "CREATE_CONTENT";

    /// <summary>The task that allows managing the Page.</summary>
    public const string Manage = "MANAGE";

    /// <summary>The task that allows moderating the Page.</summary>
    public const string Moderate = "MODERATE";

    private static readonly string[] s_requiredTasks = [CreateContent, Manage, Moderate];

    /// <summary>Gets the required tasks in reporting order.</summary>
    public static IReadOnlyList<string> RequiredTasks => s_requiredTasks;

    /// <summary>Checks the tasks Meta reports for the Page token.</summary>
    /// <param name="tasks">The reported tasks, or <see langword="null"/> when they could not be read.</param>
    /// <returns>
    /// Allowed only when all three required tasks are present. Otherwise the missing tasks are named. Names are trimmed and
    /// compared case-insensitively, unknown tasks are ignored, and a null list is treated as having no tasks, so it fails closed.
    /// </returns>
    public static PageTaskDecision Evaluate(IEnumerable<string?>? tasks)
    {
        var present = new HashSet<string>(StringComparer.Ordinal);
        if (tasks is not null)
        {
            foreach (string? task in tasks)
            {
                if (!string.IsNullOrWhiteSpace(task))
                {
                    present.Add(task.Trim().ToUpperInvariant());
                }
            }
        }

        return new PageTaskDecision([.. s_requiredTasks.Where(required => !present.Contains(required))]);
    }
}
