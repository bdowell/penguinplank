using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The result of withdrawing or invalidating an approval.</summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="Approval">The approval after the change, or as read for a refusal; <see langword="null"/> when not found.</param>
/// <param name="JobStatus">The job status after the change, or <see langword="null"/> when there is no job.</param>
public sealed record ApprovalChangeResult(ApprovalChangeOutcome Outcome, ApprovalRecord? Approval, PublishStatus? JobStatus)
{
    /// <summary>Gets a value indicating whether the change was applied.</summary>
    public bool IsChanged => Outcome == ApprovalChangeOutcome.Changed;
}
