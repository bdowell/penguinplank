namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// An immutable record of one publish attempt, written durably before the content-creating call. An attempt with
/// <see cref="PublishCallStartedAtUtc"/> set and no <see cref="OutcomeRecordedAtUtc"/> is an outstanding publish call.
/// </summary>
/// <remarks>
/// The attempts passed to any retry, repeat or reconciliation policy must all belong to one job and one destination
/// (<see cref="JobId"/>, <see cref="Platform"/> and <see cref="Destination"/>); see <see cref="AttemptHistoryScope"/>.
/// An attempt with <see cref="PublishCallStartedAtUtc"/> null is a preparation (pre-send) attempt: no post can exist
/// for it. An attempt with the value set is a publication attempt.
/// </remarks>
/// <param name="AttemptId">The attempt identifier; a write is accepted only when it equals the job's current attempt id.</param>
/// <param name="JobId">The publish job this attempt belongs to. It must not be <see cref="Guid.Empty"/>.</param>
/// <param name="Platform">The platform this attempt belongs to.</param>
/// <param name="Destination">The destination account id (the Facebook Page id or the Instagram account id). It must not be blank.</param>
/// <param name="AttemptNumber">The one-based attempt number for the job.</param>
/// <param name="FencingToken">The fencing token of the claim that made this attempt.</param>
/// <param name="StartedAtUtc">When the attempt started.</param>
/// <param name="PublishCallStartedAtUtc">When a Facebook photo post or Instagram container publish was committed as started, or <see langword="null"/> for a preparation attempt.</param>
/// <param name="OutcomeRecordedAtUtc">When the outcome was recorded, or <see langword="null"/>.</param>
/// <param name="CompletedAtUtc">When the attempt completed, or <see langword="null"/>.</param>
/// <param name="Outcome">The recorded outcome.</param>
/// <param name="RemoteContainerId">The Instagram container id the platform returned, or <see langword="null"/>.</param>
/// <param name="RemotePostId">The post or media id the platform returned, or <see langword="null"/>.</param>
/// <exception cref="ArgumentException"><paramref name="JobId"/> is empty or <paramref name="Destination"/> is null, empty or blank (also when set through a <see langword="with"/> expression).</exception>
public sealed record PublishAttemptRecord(
    Guid AttemptId,
    Guid JobId,
    PublishingPlatform Platform,
    string Destination,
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
    /// <summary>Gets the publish job this attempt belongs to.</summary>
    public Guid JobId { get; init => field = RequireJobId(value); } = RequireJobId(JobId);

    /// <summary>Gets the destination account id this attempt published to.</summary>
    public string Destination { get; init => field = RequireDestination(value); } = RequireDestination(Destination);

    /// <summary>Gets a value indicating whether a publish call was started and has no recorded outcome.</summary>
    public bool HasOutstandingPublishCall => PublishCallStartedAtUtc.HasValue && !OutcomeRecordedAtUtc.HasValue;

    /// <summary>Gets a value indicating whether a publish call was sent, which makes this a publication attempt rather than a preparation attempt.</summary>
    public bool IsPublicationAttempt => PublishCallStartedAtUtc.HasValue;

    /// <summary>Gets a value indicating whether the platform returned any remote id for this attempt.</summary>
    public bool HasRemoteId => !string.IsNullOrWhiteSpace(RemoteContainerId) || !string.IsNullOrWhiteSpace(RemotePostId);

    private static Guid RequireJobId(Guid jobId) =>
        jobId == Guid.Empty ? throw new ArgumentException("The job id must not be empty.", nameof(jobId)) : jobId;

    private static string RequireDestination(string? destination) =>
        string.IsNullOrWhiteSpace(destination)
            ? throw new ArgumentException("The destination must not be null, empty or blank.", nameof(destination))
            : destination;
}
