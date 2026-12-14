namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of a prepared-image purge decision: Purgeable, or Retained with every blocking reason.</summary>
public sealed record PreparedImagePurgeResult
{
    private PreparedImagePurgeResult(IReadOnlyList<PurgeRetentionReason> reasons)
    {
        Reasons = reasons;
    }

    /// <summary>Gets a value indicating whether the image bytes may be purged.</summary>
    public bool IsPurgeable => Reasons.Count == 0;

    /// <summary>Gets every reason the image is retained, distinct and in <see cref="PurgeRetentionReason"/> order. Empty when purgeable.</summary>
    public IReadOnlyList<PurgeRetentionReason> Reasons { get; }

    /// <summary>Creates the Purgeable result.</summary>
    /// <returns>The result.</returns>
    public static PreparedImagePurgeResult Purgeable()
    {
        return new PreparedImagePurgeResult(Array.Empty<PurgeRetentionReason>());
    }

    /// <summary>Creates a Retained result.</summary>
    /// <param name="reasons">The blocking reasons. Must contain at least one.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentException">No reason was supplied.</exception>
    public static PreparedImagePurgeResult Retained(IEnumerable<PurgeRetentionReason> reasons)
    {
        ArgumentNullException.ThrowIfNull(reasons);

        PurgeRetentionReason[] ordered = reasons.Distinct().Order().ToArray();
        if (ordered.Length == 0)
        {
            throw new ArgumentException("A retained result needs at least one reason.", nameof(reasons));
        }

        return new PreparedImagePurgeResult(ordered);
    }
}
