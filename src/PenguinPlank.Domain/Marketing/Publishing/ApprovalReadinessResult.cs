namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of the pre-approval check: every broken rule, in a fixed order.</summary>
/// <param name="Violations">The violations. Empty when the draft is ready.</param>
public sealed record ApprovalReadinessResult(IReadOnlyList<ApprovalViolation> Violations)
{
    /// <summary>Gets a value indicating whether no rule is broken.</summary>
    public bool IsReady => Violations.Count == 0;
}
