using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// Everything needed to create an approval, its evidence row and its job in one atomic operation. The caller supplies
/// every identifier and instant, so the store makes no clock or identifier decision.
/// </summary>
public sealed record NewApproval
{
    /// <summary>Creates the request.</summary>
    /// <param name="approvalId">The new approval id.</param>
    /// <param name="jobId">The new job id.</param>
    /// <param name="draftId">The planner draft.</param>
    /// <param name="createdBy">The Owner actor id.</param>
    /// <param name="snapshot">The immutable approval snapshot.</param>
    /// <param name="schedule">The scheduling display facts.</param>
    /// <param name="evidence">The image facts to record as evidence.</param>
    /// <param name="initialJobStatus"><see cref="PublishStatus.Scheduled"/> or <see cref="PublishStatus.Held"/>.</param>
    /// <param name="initialHoldReason">The hold reason; required exactly when the job starts Held.</param>
    /// <param name="createdAtUtc">The creation instant.</param>
    /// <exception cref="ArgumentException">An id is empty, the initial status or hold reason is inconsistent, or the evidence does not describe the snapshot's prepared image.</exception>
    public NewApproval(
        Guid approvalId,
        Guid jobId,
        Guid draftId,
        Guid createdBy,
        ApprovalSnapshot snapshot,
        ApprovalScheduleMetadata schedule,
        PublishEvidenceSeed evidence,
        PublishStatus initialJobStatus,
        HoldReason? initialHoldReason,
        DateTimeOffset createdAtUtc)
    {
        RequireId(approvalId, nameof(approvalId));
        RequireId(jobId, nameof(jobId));
        RequireId(draftId, nameof(draftId));
        RequireId(createdBy, nameof(createdBy));
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(evidence);
        if (initialJobStatus is not (PublishStatus.Scheduled or PublishStatus.Held))
        {
            throw new ArgumentException("A new job starts Scheduled or Held.", nameof(initialJobStatus));
        }

        if ((initialJobStatus == PublishStatus.Held) != initialHoldReason.HasValue)
        {
            throw new ArgumentException("A hold reason is required exactly when the job starts Held.", nameof(initialHoldReason));
        }

        if (!string.Equals(evidence.ImageSha256, snapshot.Content.PreparedImage.Sha256, StringComparison.Ordinal))
        {
            throw new ArgumentException("The evidence checksum must equal the snapshot's prepared image checksum.", nameof(evidence));
        }

        ApprovalId = approvalId;
        JobId = jobId;
        DraftId = draftId;
        CreatedBy = createdBy;
        Snapshot = snapshot;
        Schedule = schedule;
        Evidence = evidence;
        InitialJobStatus = initialJobStatus;
        InitialHoldReason = initialHoldReason;
        CreatedAtUtc = createdAtUtc;
    }

    /// <summary>Gets the approval id.</summary>
    public Guid ApprovalId { get; }

    /// <summary>Gets the job id.</summary>
    public Guid JobId { get; }

    /// <summary>Gets the planner draft id.</summary>
    public Guid DraftId { get; }

    /// <summary>Gets the Owner actor id.</summary>
    public Guid CreatedBy { get; }

    /// <summary>Gets the snapshot.</summary>
    public ApprovalSnapshot Snapshot { get; }

    /// <summary>Gets the scheduling display facts.</summary>
    public ApprovalScheduleMetadata Schedule { get; }

    /// <summary>Gets the evidence seed.</summary>
    public PublishEvidenceSeed Evidence { get; }

    /// <summary>Gets the initial job status.</summary>
    public PublishStatus InitialJobStatus { get; }

    /// <summary>Gets the initial hold reason.</summary>
    public HoldReason? InitialHoldReason { get; }

    /// <summary>Gets the creation instant.</summary>
    public DateTimeOffset CreatedAtUtc { get; }

    private static void RequireId(Guid value, string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("The identifier must not be empty.", parameterName);
        }
    }
}
