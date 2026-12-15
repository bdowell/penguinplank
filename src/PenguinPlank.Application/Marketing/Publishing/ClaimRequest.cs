using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// A request to claim a Scheduled job for preparation or publication. The caller decides, with the eligibility
/// policies and <see cref="TimeProvider"/>, which claim event applies; the store applies it through
/// <see cref="PublishStatusMachine"/> and never chooses a status itself.
/// </summary>
public sealed record ClaimRequest
{
    /// <summary>Creates a claim request.</summary>
    /// <param name="jobId">The job to claim.</param>
    /// <param name="claimEvent"><see cref="PublishEvent.ClaimForPreparation"/> or <see cref="PublishEvent.ClaimForPublish"/>.</param>
    /// <param name="destination">The destination account id (Page id or Instagram account id) in force at claim time.</param>
    /// <param name="newAttemptId">The identifier for the attempt this claim starts.</param>
    /// <param name="nowUtc">The current instant, supplied by the caller's <see cref="TimeProvider"/>.</param>
    /// <param name="lease">The lease length; must be positive.</param>
    /// <exception cref="ArgumentException">An identifier is empty, the destination is blank, the event is not a claim event, or the lease is not positive.</exception>
    public ClaimRequest(Guid jobId, PublishEvent claimEvent, string destination, Guid newAttemptId, DateTimeOffset nowUtc, TimeSpan lease)
    {
        if (jobId == Guid.Empty)
        {
            throw new ArgumentException("The job id must not be empty.", nameof(jobId));
        }

        if (newAttemptId == Guid.Empty)
        {
            throw new ArgumentException("The attempt id must not be empty.", nameof(newAttemptId));
        }

        if (claimEvent is not (PublishEvent.ClaimForPreparation or PublishEvent.ClaimForPublish))
        {
            throw new ArgumentException("A claim uses ClaimForPreparation or ClaimForPublish.", nameof(claimEvent));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);
        JobId = jobId;
        ClaimEvent = claimEvent;
        Destination = destination;
        NewAttemptId = newAttemptId;
        NowUtc = nowUtc;
        Lease = lease;
    }

    /// <summary>Gets the job to claim.</summary>
    public Guid JobId { get; }

    /// <summary>Gets the claim event.</summary>
    public PublishEvent ClaimEvent { get; }

    /// <summary>Gets the destination account id.</summary>
    public string Destination { get; }

    /// <summary>Gets the identifier of the attempt the claim starts.</summary>
    public Guid NewAttemptId { get; }

    /// <summary>Gets the current instant.</summary>
    public DateTimeOffset NowUtc { get; }

    /// <summary>Gets the lease length.</summary>
    public TimeSpan Lease { get; }
}
