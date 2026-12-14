namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The result of checking an image against a platform limit set.</summary>
/// <param name="Violations">The violated limits. Empty when the image complies with every verified limit.</param>
/// <param name="UnverifiedLimits">Limits that are not established and were therefore not evaluated.</param>
public sealed record ImageCheckResult(IReadOnlyList<ImageViolation> Violations, IReadOnlyList<ImageLimit> UnverifiedLimits)
{
    /// <summary>
    /// Gets a value indicating whether no verified limit is violated.
    /// </summary>
    /// <remarks>
    /// Warning: this is true when every limit is unverified, because nothing was evaluated. Do not use it alone to decide
    /// that an image may be published; use <see cref="IsCompliantAndVerified"/>.
    /// </remarks>
    public bool IsCompliant => Violations.Count == 0;

    /// <summary>Gets a value indicating whether any limit was left unevaluated because it is unverified.</summary>
    public bool HasUnverifiedLimits => UnverifiedLimits.Count > 0;

    /// <summary>
    /// Gets a value indicating whether no limit is violated and every limit was actually evaluated. This is the value to
    /// gate publication on.
    /// </summary>
    public bool IsCompliantAndVerified => IsCompliant && !HasUnverifiedLimits;
}
