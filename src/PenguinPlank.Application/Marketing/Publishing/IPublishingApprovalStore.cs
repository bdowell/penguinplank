using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The persistence boundary for approvals. An approval is created together with its evidence row and its job, and an
/// Approved approval always has a job (Requirement 28.11).
/// </summary>
/// <remarks>
/// <see cref="ApproveAsync"/> is one atomic operation with the sequence: insert the approval as Pending, insert the
/// job, insert the evidence row, then move the approval to Approved. The sequence has no circular insert, and nothing
/// persists when any step fails. The store exposes no operation that deletes or reassigns the job of an approval.
/// </remarks>
public interface IPublishingApprovalStore
{
    /// <summary>
    /// Atomically creates the approval as Pending, creates its job and evidence row, and transitions the approval to
    /// Approved. All or nothing: a failure at any step leaves no approval, job or evidence row.
    /// </summary>
    /// <param name="approval">The approval to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The created approval, or a typed refusal.</returns>
    Task<ApproveResult> ApproveAsync(NewApproval approval, CancellationToken cancellationToken);

    /// <summary>
    /// Withdraws a live approval and cancels its job (through <see cref="PublishStatusMachine"/>) in one atomic
    /// operation. Refused when the job cannot be cancelled.
    /// </summary>
    /// <param name="approvalId">The approval.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The change result.</returns>
    Task<ApprovalChangeResult> WithdrawAsync(Guid approvalId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Invalidates a live approval and, in the same operation, holds a Scheduled job with
    /// <see cref="HoldReason.ApprovalInvalidated"/>. A job a worker is running is left to the worker, which re-reads the
    /// approval state before every content-creating call.
    /// </summary>
    /// <param name="approvalId">The approval.</param>
    /// <param name="trigger">What invalidated it.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The change result.</returns>
    Task<ApprovalChangeResult> InvalidateAsync(Guid approvalId, InvalidationTrigger trigger, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Reads an approval.</summary>
    /// <param name="approvalId">The approval id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The approval, or <see langword="null"/>.</returns>
    Task<ApprovalRecord?> GetAsync(Guid approvalId, CancellationToken cancellationToken);

    /// <summary>Reads the Pending or Approved approval of a draft and platform.</summary>
    /// <param name="draftId">The draft id.</param>
    /// <param name="platform">The platform.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The live approval, or <see langword="null"/>.</returns>
    Task<ApprovalRecord?> GetLiveAsync(Guid draftId, PublishingPlatform platform, CancellationToken cancellationToken);

    /// <summary>Reads every approval of a draft, newest first.</summary>
    /// <param name="draftId">The draft id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The approvals.</returns>
    Task<IReadOnlyList<ApprovalRecord>> ListByDraftAsync(Guid draftId, CancellationToken cancellationToken);
}
