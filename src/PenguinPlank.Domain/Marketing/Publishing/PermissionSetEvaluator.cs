namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Compares the granted Meta permissions with the expected set by exact set comparison.</summary>
public static class PermissionSetEvaluator
{
    private static readonly string[] s_mvpPermissions =
    [
        "instagram_basic",
        "instagram_content_publish",
        "pages_manage_posts",
        "pages_read_engagement",
    ];

    /// <summary>Gets the MVP permission set from the G1 findings, normalized and sorted.</summary>
    public static IReadOnlyList<string> MvpPermissions => s_mvpPermissions;

    /// <summary>Compares granted permissions with <see cref="MvpPermissions"/>.</summary>
    /// <param name="granted">The permissions Meta reports as granted.</param>
    /// <returns>The missing and extra permissions.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="granted"/> is null.</exception>
    public static PermissionSetEvaluation Evaluate(IEnumerable<string?> granted) => Evaluate(MvpPermissions, granted);

    /// <summary>Compares granted permissions with an expected set.</summary>
    /// <param name="expected">The expected permissions.</param>
    /// <param name="granted">The permissions Meta reports as granted.</param>
    /// <returns>
    /// The missing and extra permissions. Names are trimmed and lower-cased with the invariant culture, null or blank names are
    /// ignored, duplicates collapse, and each list is sorted ordinally.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PermissionSetEvaluation Evaluate(IEnumerable<string?> expected, IEnumerable<string?> granted)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(granted);

        HashSet<string> expectedSet = Normalize(expected);
        HashSet<string> grantedSet = Normalize(granted);

        return new PermissionSetEvaluation(
            Sorted(expectedSet.Where(name => !grantedSet.Contains(name))),
            Sorted(grantedSet.Where(name => !expectedSet.Contains(name))));
    }

    private static HashSet<string> Normalize(IEnumerable<string?> names)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? name in names)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                set.Add(name.Trim().ToLowerInvariant());
            }
        }

        return set;
    }

    private static string[] Sorted(IEnumerable<string> names) => [.. names.Order(StringComparer.Ordinal)];
}
