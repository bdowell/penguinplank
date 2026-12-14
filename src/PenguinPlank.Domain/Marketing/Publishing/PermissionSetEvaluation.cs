namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The result of comparing granted permissions with an expected set.</summary>
/// <param name="Missing">Expected permissions that were not granted, normalized and sorted.</param>
/// <param name="Extra">Granted permissions that were not expected, normalized and sorted.</param>
public sealed record PermissionSetEvaluation(IReadOnlyList<string> Missing, IReadOnlyList<string> Extra)
{
    /// <summary>Gets a value indicating whether the granted set equals the expected set exactly.</summary>
    public bool IsExactMatch => Missing.Count == 0 && Extra.Count == 0;

    /// <summary>Gets a value indicating whether every expected permission was granted. Extras may exist.</summary>
    public bool HasAllRequired => Missing.Count == 0;
}
