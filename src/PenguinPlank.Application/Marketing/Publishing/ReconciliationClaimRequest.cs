namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// A request to claim a job in <c>PublishingOutcomeUnknown</c> so the reconciler can write under a fresh fencing
/// token. No status event applies and no new attempt is created: the claim points at the attempt being reconciled.
/// </summary>
public sealed record ReconciliationClaimRequest
{
    /// <summary>Creates a reconciliation claim request.</summary>
    /// <param name="jobId">The job to reconcile.</param>
    /// <param name="nowUtc">The current instant, supplied by the caller's <see cref="TimeProvider"/>.</param>
    /// <param name="lease">The lease length; must be positive.</param>
    /// <exception cref="ArgumentException">The job id is empty or the lease is not positive.</exception>
    public ReconciliationClaimRequest(Guid jobId, DateTimeOffset nowUtc, TimeSpan lease)
    {
        if (jobId == Guid.Empty)
        {
            throw new ArgumentException("The job id must not be empty.", nameof(jobId));
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);
        JobId = jobId;
        NowUtc = nowUtc;
        Lease = lease;
    }

    /// <summary>Gets the job to reconcile.</summary>
    public Guid JobId { get; }

    /// <summary>Gets the current instant.</summary>
    public DateTimeOffset NowUtc { get; }

    /// <summary>Gets the lease length.</summary>
    public TimeSpan Lease { get; }
}
