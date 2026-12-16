using System.Globalization;
using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// Everything one atomic completion of a publication needs, already obtained: the store persists these values and makes
/// no external call. The store writes, in ONE database transaction, the job's move to Published (through
/// <see cref="PublishStatusMachine"/>, with <c>TerminalAtUtc</c>), the attempt outcome, the write-once remote
/// identifiers, the evidence publication fields, the audit entry and the lease release. See
/// <see cref="IPublishJobStore.CompletePublicationAsync"/>.
/// </summary>
/// <remarks>
/// URL-only resolution (Owner path): the Owner may know only a post URL. The job then becomes Published with
/// <c>RemotePostUrl</c> set and <c>RemotePostId</c> NULL, <c>TerminalAtUtc</c> is the confirmation time, and the evidence
/// publication fields stay NULL because the evidence pair needs a remote id AND an actual remote publication time and
/// neither is fabricated. The confirmation time is never used as <see cref="PublishedAtUtc"/>.
/// </remarks>
public sealed record PublicationCompletion
{
    /// <summary>Audit event type of a worker completion.</summary>
    public const string WorkerEventType = "PublicationCompleted";

    /// <summary>Audit event type of a reconciliation completion.</summary>
    public const string ReconciliationEventType = "PublicationReconciled";

    /// <summary>Audit event type of an Owner-confirmed completion.</summary>
    public const string OwnerEventType = "PublicationOwnerConfirmed";

    private PublicationCompletion(
        PublicationCompletionPath path,
        Guid jobId,
        PublishClaim? claim,
        StoreVersion? expectedVersion,
        DateTimeOffset completedAtUtc,
        RemoteIdWrite? remoteIds,
        string? remotePublicationId,
        DateTimeOffset? publishedAtUtc,
        Guid auditEntryId,
        PublishAuditActorType actorType,
        Guid? actorId,
        string? ownerAuthorizationReference)
    {
        if (auditEntryId == Guid.Empty)
        {
            throw new ArgumentException("The audit entry id must not be empty.", nameof(auditEntryId));
        }

        Path = path;
        JobId = jobId;
        Claim = claim;
        ExpectedVersion = expectedVersion;
        CompletedAtUtc = completedAtUtc.ToUniversalTime();
        RemoteIds = remoteIds;
        RemotePublicationId = remotePublicationId;
        PublishedAtUtc = publishedAtUtc?.ToUniversalTime();
        AuditEntryId = auditEntryId;
        ActorType = actorType;
        ActorId = actorId;
        OwnerAuthorizationReference = ownerAuthorizationReference;
    }

    /// <summary>Gets which of the three paths this completion takes.</summary>
    public PublicationCompletionPath Path { get; }

    /// <summary>Gets the job to complete.</summary>
    public Guid JobId { get; }

    /// <summary>Gets the claim of the worker path or the reconciliation claim; null for the Owner path.</summary>
    public PublishClaim? Claim { get; }

    /// <summary>Gets the job row version the Owner read; null for the worker paths.</summary>
    public StoreVersion? ExpectedVersion { get; }

    /// <summary>Gets the time the completion is recorded: the job's <c>TerminalAtUtc</c>, the attempt's outcome time, the Owner confirmation time.</summary>
    public DateTimeOffset CompletedAtUtc { get; }

    /// <summary>Gets the remote identifiers to merge write-once (container id, post id, post URL), or null when none is new.</summary>
    public RemoteIdWrite? RemoteIds { get; }

    /// <summary>Gets the remote publication id for the evidence row, or null when the evidence pair stays empty.</summary>
    public string? RemotePublicationId { get; }

    /// <summary>Gets the ACTUAL remote publication time for the evidence row (never the confirmation time), or null when unknown.</summary>
    public DateTimeOffset? PublishedAtUtc { get; }

    /// <summary>Gets the id of the audit entry this completion appends.</summary>
    public Guid AuditEntryId { get; }

    /// <summary>Gets who completed the publication.</summary>
    public PublishAuditActorType ActorType { get; }

    /// <summary>Gets the Owner's actor id; null for the worker paths.</summary>
    public Guid? ActorId { get; }

    /// <summary>Gets the Owner authorization reference recorded with the audit entry, if any.</summary>
    public string? OwnerAuthorizationReference { get; }

    /// <summary>Gets the status event applied through <see cref="PublishStatusMachine"/>.</summary>
    public PublishEvent StatusEvent => Path switch
    {
        PublicationCompletionPath.WorkerSuccess => PublishEvent.RemoteIdConfirmed,
        PublicationCompletionPath.ReconciliationMatch => PublishEvent.ReconcileMatched,
        _ => PublishEvent.OwnerResolvedPublished,
    };

    /// <summary>Gets the audit event type for the path.</summary>
    public string EventType => Path switch
    {
        PublicationCompletionPath.WorkerSuccess => WorkerEventType,
        PublicationCompletionPath.ReconciliationMatch => ReconciliationEventType,
        _ => OwnerEventType,
    };

    /// <summary>Creates the completion after a successful publish call (<c>RemoteIdConfirmed</c>, attempt outcome Succeeded).</summary>
    /// <param name="claim">The worker's claim; its fencing token and attempt id guard every write.</param>
    /// <param name="completedAtUtc">When the success was recorded.</param>
    /// <param name="remoteIds">New remote identifiers, or null when they were already stored with RecordRemoteIdsAsync.</param>
    /// <param name="remotePublicationId">The remote publication id for the evidence row (the post id).</param>
    /// <param name="publishedAtUtc">The publication time for the evidence row.</param>
    /// <param name="auditEntryId">The id of the audit entry.</param>
    /// <returns>The completion.</returns>
    public static PublicationCompletion ForWorkerSuccess(
        PublishClaim claim,
        DateTimeOffset completedAtUtc,
        RemoteIdWrite? remoteIds,
        string remotePublicationId,
        DateTimeOffset publishedAtUtc,
        Guid auditEntryId) =>
        ForClaimedPath(PublicationCompletionPath.WorkerSuccess, claim, completedAtUtc, remoteIds, remotePublicationId, publishedAtUtc, auditEntryId);

    /// <summary>Creates the completion after a reconciliation read matched the post (<c>ReconcileMatched</c>, attempt outcome resolved to Succeeded).</summary>
    /// <param name="claim">The reconciliation claim.</param>
    /// <param name="completedAtUtc">When the match was recorded.</param>
    /// <param name="remoteIds">The matched post's identifiers.</param>
    /// <param name="remotePublicationId">The matched post's id.</param>
    /// <param name="publishedAtUtc">The matched post's own publication time (from the read).</param>
    /// <param name="auditEntryId">The id of the audit entry.</param>
    /// <returns>The completion.</returns>
    public static PublicationCompletion ForReconciliationMatch(
        PublishClaim claim,
        DateTimeOffset completedAtUtc,
        RemoteIdWrite? remoteIds,
        string remotePublicationId,
        DateTimeOffset publishedAtUtc,
        Guid auditEntryId) =>
        ForClaimedPath(PublicationCompletionPath.ReconciliationMatch, claim, completedAtUtc, remoteIds, remotePublicationId, publishedAtUtc, auditEntryId);

    /// <summary>Creates the completion for a publication the Owner confirmed (<c>OwnerResolvedPublished</c>).</summary>
    /// <param name="jobId">The job.</param>
    /// <param name="expectedVersion">The row version the Owner read.</param>
    /// <param name="confirmedAtUtc">When the Owner confirmed; it becomes <c>TerminalAtUtc</c> and is never the publication time.</param>
    /// <param name="actorId">The Owner's actor id.</param>
    /// <param name="auditEntryId">The id of the audit entry.</param>
    /// <param name="postUrl">The https post URL the Owner provided, or null.</param>
    /// <param name="postId">The remote id the Owner provided, or null (URL-only resolution).</param>
    /// <param name="remotePublishedAtUtc">The ACTUAL remote publication time when known from a read, or null. Needs <paramref name="postId"/>.</param>
    /// <param name="ownerAuthorizationReference">An optional authorization reference for the audit entry.</param>
    /// <returns>The completion.</returns>
    public static PublicationCompletion ForOwnerConfirmed(
        Guid jobId,
        StoreVersion expectedVersion,
        DateTimeOffset confirmedAtUtc,
        Guid actorId,
        Guid auditEntryId,
        string? postUrl,
        string? postId,
        DateTimeOffset? remotePublishedAtUtc = null,
        string? ownerAuthorizationReference = null)
    {
        RequireJob(jobId);
        if (actorId == Guid.Empty)
        {
            throw new ArgumentException("An Owner completion needs an actor id.", nameof(actorId));
        }

        if (remotePublishedAtUtc.HasValue && postId is null)
        {
            throw new ArgumentException("A remote publication time needs the remote id it belongs to.", nameof(remotePublishedAtUtc));
        }

        RemoteIdWrite? remoteIds = postUrl is null && postId is null ? null : new RemoteIdWrite(null, postId, postUrl);
        return new PublicationCompletion(
            PublicationCompletionPath.OwnerConfirmed,
            jobId,
            null,
            expectedVersion,
            confirmedAtUtc,
            remoteIds,
            remotePublishedAtUtc.HasValue ? postId : null,
            remotePublishedAtUtc,
            auditEntryId,
            PublishAuditActorType.Owner,
            actorId,
            ownerAuthorizationReference);
    }

    /// <summary>Builds the audit entry the store appends in the same transaction.</summary>
    /// <param name="approvalId">The job's approval.</param>
    /// <returns>The entry. Its detail passes <see cref="PublishingRedactor"/>, which reduces the post URL to scheme and host.</returns>
    public PublishAuditEntry ToAuditEntry(Guid approvalId) =>
        new(AuditEntryId, CompletedAtUtc, ActorType, ActorId, EventType, approvalId, JobId, BuildDetail(), OwnerAuthorizationReference);

    private static PublicationCompletion ForClaimedPath(
        PublicationCompletionPath path,
        PublishClaim claim,
        DateTimeOffset completedAtUtc,
        RemoteIdWrite? remoteIds,
        string remotePublicationId,
        DateTimeOffset publishedAtUtc,
        Guid auditEntryId)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePublicationId);
        if (remotePublicationId.Length > RemoteIdWrite.MaximumIdLength)
        {
            throw new ArgumentException("The remote publication id must fit the column.", nameof(remotePublicationId));
        }

        if (remoteIds?.PostId is { } postId && !string.Equals(postId, remotePublicationId, StringComparison.Ordinal))
        {
            throw new ArgumentException("The remote publication id must equal the post id.", nameof(remotePublicationId));
        }

        return new PublicationCompletion(
            path,
            claim.JobId,
            claim,
            null,
            completedAtUtc,
            remoteIds,
            remotePublicationId,
            publishedAtUtc,
            auditEntryId,
            PublishAuditActorType.System,
            null,
            null);
    }

    private static void RequireJob(Guid jobId)
    {
        if (jobId == Guid.Empty)
        {
            throw new ArgumentException("The job id must not be empty.", nameof(jobId));
        }
    }

    private string BuildDetail()
    {
        if (Path != PublicationCompletionPath.OwnerConfirmed)
        {
            string how = Path == PublicationCompletionPath.WorkerSuccess ? "the publish call succeeded" : "a reconciliation read matched the post";
            return string.Create(CultureInfo.InvariantCulture, $"Publication completed: {how}. Remote id recorded. Published time recorded from the remote post.");
        }

        string idPart = RemoteIds?.PostId is null ? "URL only, no remote id" : "remote id provided";
        string timePart = PublishedAtUtc.HasValue ? "remote publication time known" : "remote publication time not known";
        string urlPart = RemoteIds?.PostUrl is { } url ? $" URL: {url}" : string.Empty;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Owner confirmed the publication at {CompletedAtUtc:O} ({idPart}; {timePart}).{urlPart}");
    }
}
