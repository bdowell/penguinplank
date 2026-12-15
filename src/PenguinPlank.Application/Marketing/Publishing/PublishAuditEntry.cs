using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// One append-only publishing audit entry. The detail text is passed through <see cref="PublishingRedactor"/> when the
/// entry is created, so a value that reaches <see cref="IPublishAuditLog"/> is already redacted and bounded.
/// </summary>
public sealed record PublishAuditEntry
{
    /// <summary>The longest event type, in characters.</summary>
    public const int MaximumEventTypeLength = 64;

    /// <summary>The longest Owner authorization reference, in characters.</summary>
    public const int MaximumAuthorizationReferenceLength = 200;

    /// <summary>Creates an entry.</summary>
    /// <param name="entryId">The entry id.</param>
    /// <param name="occurredAtUtc">When the event happened.</param>
    /// <param name="actorType">Who caused it.</param>
    /// <param name="actorId">The actor id; required for <see cref="PublishAuditActorType.Owner"/>.</param>
    /// <param name="eventType">A short event name.</param>
    /// <param name="approvalId">The related approval, or <see langword="null"/>.</param>
    /// <param name="jobId">The related job, or <see langword="null"/>.</param>
    /// <param name="detail">Free text. It is redacted here.</param>
    /// <param name="ownerAuthorizationReference">The Owner authorization reference, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">A value is empty, blank or too long, or an Owner entry has no actor.</exception>
    public PublishAuditEntry(
        Guid entryId,
        DateTimeOffset occurredAtUtc,
        PublishAuditActorType actorType,
        Guid? actorId,
        string eventType,
        Guid? approvalId,
        Guid? jobId,
        string? detail,
        string? ownerAuthorizationReference = null)
    {
        if (entryId == Guid.Empty)
        {
            throw new ArgumentException("The entry id must not be empty.", nameof(entryId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        if (eventType.Length > MaximumEventTypeLength)
        {
            throw new ArgumentException("The event type is too long.", nameof(eventType));
        }

        if (actorType == PublishAuditActorType.Owner && (actorId is null || actorId == Guid.Empty))
        {
            throw new ArgumentException("An Owner entry needs an actor id.", nameof(actorId));
        }

        if (ownerAuthorizationReference is { Length: > MaximumAuthorizationReferenceLength })
        {
            throw new ArgumentException("The authorization reference is too long.", nameof(ownerAuthorizationReference));
        }

        EntryId = entryId;
        OccurredAtUtc = occurredAtUtc;
        ActorType = actorType;
        ActorId = actorId;
        EventType = eventType;
        ApprovalId = approvalId;
        JobId = jobId;
        DetailRedacted = PublishingRedactor.Redact(detail);
        OwnerAuthorizationReference = ownerAuthorizationReference;
    }

    /// <summary>Gets the entry id.</summary>
    public Guid EntryId { get; }

    /// <summary>Gets when the event happened.</summary>
    public DateTimeOffset OccurredAtUtc { get; }

    /// <summary>Gets who caused the event.</summary>
    public PublishAuditActorType ActorType { get; }

    /// <summary>Gets the actor id.</summary>
    public Guid? ActorId { get; }

    /// <summary>Gets the event name.</summary>
    public string EventType { get; }

    /// <summary>Gets the related approval.</summary>
    public Guid? ApprovalId { get; }

    /// <summary>Gets the related job.</summary>
    public Guid? JobId { get; }

    /// <summary>Gets the redacted, bounded detail text.</summary>
    public string DetailRedacted { get; }

    /// <summary>Gets the Owner authorization reference.</summary>
    public string? OwnerAuthorizationReference { get; }
}
