using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// A request to settle a job whose lease expired. The caller read the job and its attempt, ran
/// <see cref="AttemptTakeoverPolicy"/> and now presents what it observed. The store applies the takeover only when the
/// job is still exactly as observed, so a decision made from a stale read cannot win after the original worker wrote
/// (for example after it committed a publish-call start).
/// </summary>
public sealed record TakeoverRequest
{
    /// <summary>Creates a takeover request.</summary>
    /// <param name="jobId">The job whose lease expired.</param>
    /// <param name="observedFencingToken">The fencing token the caller observed. It must be initialised.</param>
    /// <param name="observedAttemptId">The attempt id the caller observed. It must be initialised.</param>
    /// <param name="observedVersion">The job version the caller observed.</param>
    /// <param name="takeoverEvent"><see cref="PublishEvent.LeaseExpiredReRunSafe"/> or <see cref="PublishEvent.LeaseExpiredOutcomeUnknown"/>, from <see cref="AttemptTakeoverPolicy.ToEvent"/>.</param>
    /// <param name="nowUtc">The current instant, supplied by the caller's <see cref="TimeProvider"/>.</param>
    /// <exception cref="ArgumentException">An identifier is empty, the token is not positive, or the event is not a lease-expiry event.</exception>
    public TakeoverRequest(
        Guid jobId,
        long observedFencingToken,
        Guid observedAttemptId,
        StoreVersion observedVersion,
        PublishEvent takeoverEvent,
        DateTimeOffset nowUtc)
    {
        if (jobId == Guid.Empty)
        {
            throw new ArgumentException("The job id must not be empty.", nameof(jobId));
        }

        if (observedAttemptId == Guid.Empty)
        {
            throw new ArgumentException("The observed attempt id must not be empty.", nameof(observedAttemptId));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(observedFencingToken);
        if (takeoverEvent is not (PublishEvent.LeaseExpiredReRunSafe or PublishEvent.LeaseExpiredOutcomeUnknown))
        {
            throw new ArgumentException("A takeover uses LeaseExpiredReRunSafe or LeaseExpiredOutcomeUnknown.", nameof(takeoverEvent));
        }

        JobId = jobId;
        ObservedFencingToken = observedFencingToken;
        ObservedAttemptId = observedAttemptId;
        ObservedVersion = observedVersion;
        TakeoverEvent = takeoverEvent;
        NowUtc = nowUtc;
    }

    /// <summary>Gets the job.</summary>
    public Guid JobId { get; }

    /// <summary>Gets the fencing token the caller observed.</summary>
    public long ObservedFencingToken { get; }

    /// <summary>Gets the attempt id the caller observed.</summary>
    public Guid ObservedAttemptId { get; }

    /// <summary>Gets the job version the caller observed.</summary>
    public StoreVersion ObservedVersion { get; }

    /// <summary>Gets the lease-expiry event the caller decided on.</summary>
    public PublishEvent TakeoverEvent { get; }

    /// <summary>Gets the current instant.</summary>
    public DateTimeOffset NowUtc { get; }
}
