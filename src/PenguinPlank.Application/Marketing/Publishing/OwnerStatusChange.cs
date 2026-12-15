using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// An Owner or system status change that needs no claim: <see cref="PublishEvent.Resume"/>,
/// <see cref="PublishEvent.Hold"/> (a Scheduled job), <see cref="PublishEvent.Cancel"/>, <see cref="PublishEvent.OwnerRetry"/>,
/// <see cref="PublishEvent.OwnerResolvedPublished"/> and <see cref="PublishEvent.OwnerResolvedNotPublished"/>. It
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
    /// <param name="remotePostUrl">The https post URL the Owner supplied for <see cref="PublishEvent.OwnerResolvedPublished"/>.</param>
    /// <param name="detail">Free text. It is redacted here.</param>
    /// <exception cref="ArgumentException">The job id is empty.</exception>
    public OwnerStatusChange(
        Guid jobId,
        PublishEvent statusEvent,
        StoreVersion expectedVersion,
        DateTimeOffset nowUtc,
        HoldReason? holdReason = null,
        DateTimeOffset? nextAttemptAtUtc = null,
        string? remotePostUrl = null,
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
        RemotePostUrl = remotePostUrl is null ? null : new RemoteIdWrite(null, null, remotePostUrl).PostUrl;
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

    /// <summary>Gets the https post URL for a manual resolution.</summary>
    public string? RemotePostUrl { get; }

    /// <summary>Gets the redacted detail text.</summary>
    public string? DetailRedacted { get; }
}
