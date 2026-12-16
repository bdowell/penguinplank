using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// An Owner or system status change that needs no claim: <see cref="PublishEvent.Resume"/>,
/// <see cref="PublishEvent.Hold"/> (a Scheduled job), <see cref="PublishEvent.Cancel"/>, <see cref="PublishEvent.OwnerRetry"/>,
/// and <see cref="PublishEvent.OwnerResolvedNotPublished"/>. <see cref="PublishEvent.OwnerResolvedPublished"/> is not
/// applied here: it goes through <see cref="IPublishJobStore.CompletePublicationAsync"/>. It
/// applies only while the job is still at the version the caller read, and never while a lease is held.
/// </summary>
public sealed record OwnerStatusChange
{
    /// <summary>Creates a status change.</summary>
    /// <param name="jobId">The job.</param>
    /// <param name="statusEvent">The event to apply.</param>
    /// <param name="expectedVersion">The job version the caller read.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="holdReason">The hold reason for a hold; required for <see cref="PublishEvent.Hold"/>.</param>
    /// <param name="nextAttemptAtUtc">The earliest next-attempt time after a resume or retry, or <see langword="null"/>.</param>
    /// <param name="detail">Free text. It is redacted here.</param>
    /// <exception cref="ArgumentException">The job id is empty.</exception>
    public OwnerStatusChange(
        Guid jobId,
        PublishEvent statusEvent,
        StoreVersion expectedVersion,
        DateTimeOffset nowUtc,
        HoldReason? holdReason = null,
        DateTimeOffset? nextAttemptAtUtc = null,
        string? detail = null)
    {
        if (jobId == Guid.Empty)
        {
            throw new ArgumentException("The job id must not be empty.", nameof(jobId));
        }

        JobId = jobId;
        StatusEvent = statusEvent;
        ExpectedVersion = expectedVersion;
        NowUtc = nowUtc;
        HoldReason = holdReason;
        NextAttemptAtUtc = nextAttemptAtUtc;
        DetailRedacted = detail is null ? null : PublishingRedactor.Redact(detail);
    }

    /// <summary>Gets the job.</summary>
    public Guid JobId { get; }

    /// <summary>Gets the event to apply.</summary>
    public PublishEvent StatusEvent { get; }

    /// <summary>Gets the job version the caller read.</summary>
    public StoreVersion ExpectedVersion { get; }

    /// <summary>Gets the current instant.</summary>
    public DateTimeOffset NowUtc { get; }

    /// <summary>Gets the hold reason.</summary>
    public HoldReason? HoldReason { get; }

    /// <summary>Gets the earliest next-attempt time.</summary>
    public DateTimeOffset? NextAttemptAtUtc { get; }

    /// <summary>Gets the redacted detail text.</summary>
    public string? DetailRedacted { get; }
}
