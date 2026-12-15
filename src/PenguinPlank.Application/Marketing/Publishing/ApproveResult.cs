namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The result of <see cref="IPublishingApprovalStore.ApproveAsync"/>.</summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="Approval">The created approval, set only when <paramref name="Outcome"/> is <see cref="ApproveOutcome.Approved"/>.</param>
public sealed record ApproveResult(ApproveOutcome Outcome, ApprovalRecord? Approval)
{
    /// <summary>Gets a value indicating whether the approval was created.</summary>
    public bool IsApproved => Outcome == ApproveOutcome.Approved;
}
