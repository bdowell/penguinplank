namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// An immutable record of one publish attempt, written durably before the content-creating call. An attempt with
/// <see cref="PublishCallStartedAtUtc"/> set and no <see cref="OutcomeRecordedAtUtc"/> is an outstanding publish call.
/// </summary>
/// <param name="AttemptId">The attempt identifier; a write is accepted only when it equals the job's current attempt id.</param>
/// <param name="Platform">The platform this attempt belongs to. Attempts of one platform never influence the other.</param>
/// <param name="AttemptNumber">The one-based attempt number for the job.</param>
/// <param name="FencingToken">The fencing token of the claim that made this attempt.</param>
/// <param name="StartedAtUtc">When the attempt started.</param>
/// <param name="PublishCallStartedAtUtc">When a Facebook photo post or Instagram container publish was committed as started, or <see langword="null"/>.</param>
/// <param name="OutcomeRecordedAtUtc">When the outcome was recorded, or <see langword="null"/>.</param>
/// <param name="CompletedAtUtc">When the attempt completed, or <see langword="null"/>.</param>
/// <param name="Outcome">The recorded outcome.</param>
/// <param name="RemoteContainerId">The Instagram container id the platform returned, or <see langword="null"/>.</param>
/// <param name="RemotePostId">The post or media id the platform returned, or <see langword="null"/>.</param>
public sealed record PublishAttemptRecord(
    Guid AttemptId,
    PublishingPlatform Platform,
    int AttemptNumber,
    long FencingToken,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? PublishCallStartedAtUtc,
    DateTimeOffset? OutcomeRecordedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    AttemptOutcome Outcome,
    string? RemoteContainerId,
    string? RemotePostId)
{
    /// <summary>Gets a value indicating whether a publish call was started and has no recorded outcome.</summary>
    public bool HasOutstandingPublishCall => PublishCallStartedAtUtc.HasValue && !OutcomeRecordedAtUtc.HasValue;

    /// <summary>Gets a value indicating whether the platform returned any remote id for this attempt.</summary>
    public bool HasRemoteId => !string.IsNullOrWhiteSpace(RemoteContainerId) || !string.IsNullOrWhiteSpace(RemotePostId);
}
