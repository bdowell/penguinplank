using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// The SQL Server implementation of <see cref="IPublishJobStore"/>. Every operation is one explicit transaction on its own
/// context. The first statement of a write locks the job row (<c>UPDLOCK, ROWLOCK</c>), so the decision is made on a
/// frozen row, and every update is a conditional <c>UPDATE</c> whose predicate repeats the fence (fencing token and attempt
/// id, or the row version the caller observed) and checks the affected row count, so a lost race rolls back and returns a
/// typed result. Status changes go through <see cref="PublishStatusMachine"/> only. No external call happens inside a
/// transaction: the operations persist data the caller already obtained.
/// </summary>
/// <remarks>
/// Lock order is job row, then its attempts, then evidence and audit (R2 of the schema review), and an attempt is inserted
/// before the job row that names it as its lease holder (<c>TR_PublishJobs_LeaseAttempt</c>). A unique violation on the
/// attempt number or fencing token of a claim is a lost race, never an exception. A trigger error (50001 to 50014) is a
/// defect in the caller or the store, rolls the transaction back and propagates unchanged.
/// </remarks>
public sealed class EfPublishJobStore : IPublishJobStore
{
    private const string AttemptNumberIndex = "UX_PublishAttempts_JobId_AttemptNumber";
    private const string AttemptTokenIndex = "UX_PublishAttempts_JobId_FencingToken";

    private static readonly AttemptOutcome[] s_uncertainOutcomes =
    [
        AttemptOutcome.TimeoutAfterSend,
        AttemptOutcome.ConnectionLostAfterSend,
        AttemptOutcome.OutcomeUnknown,
    ];

    private static readonly PublishEvent[] s_claimedEvents =
    [
        PublishEvent.ContainerReady,
        PublishEvent.PermanentFailure,
        PublishEvent.Hold,
        PublishEvent.Invalidated,
        PublishEvent.Uncertain,
        PublishEvent.PreparationRetry,
        PublishEvent.PublicationRefusedRetry,
        PublishEvent.PreparationRetriesExhausted,
        PublishEvent.PublicationRetriesExhausted,
    ];

    private static readonly PublishEvent[] s_ownerEvents =
    [
        PublishEvent.Resume,
        PublishEvent.Hold,
        PublishEvent.Cancel,
        PublishEvent.OwnerRetry,
        PublishEvent.OwnerResolvedNotPublished,
    ];

    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes the store.</summary>
    /// <param name="factory">Creates one context per operation.</param>
    /// <param name="timeProvider">Supplies the update time of writes whose port method carries no time (<c>RecordRemoteIdsAsync</c>).</param>
    public EfPublishJobStore(IDbContextFactory<PenguinPlankDbContext> factory, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _factory = factory;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public Task<ClaimResult> TryClaimAsync(ClaimRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => ClaimAsync(db, request, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<ClaimResult> TryClaimForReconciliationAsync(ReconciliationClaimRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => ClaimForReconciliationAsync(db, request, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<TakeoverResult> TryTakeOverExpiredLeaseAsync(TakeoverRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => TakeOverAsync(db, request, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordPublishCallStartedAsync(PublishClaim claim, DateTimeOffset startedAtUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => RecordCallStartedAsync(db, claim, startedAtUtc, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordRemoteIdsAsync(PublishClaim claim, RemoteIdWrite remoteIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(remoteIds);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => MergeIdsAsync(db, claim, remoteIds, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordOutcomeAsync(PublishClaim claim, OutcomeWrite outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(outcome);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => RecordOutcomeAsync(db, claim, outcome, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> CompletePublicationAsync(PublicationCompletion completion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completion);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => CompleteAsync(db, completion, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordReconciledNoMatchAsync(PublishClaim claim, ReconciledNoMatchWrite write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(write);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => RecordNoMatchAsync(db, claim, write, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> ApplyOwnerEventAsync(OwnerStatusChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => ApplyOwnerAsync(db, change, token), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<PublishJobRecord?> GetJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await ReadJobAsync(db, db.Set<StoredPublishJob>().AsNoTracking().Where(job => job.Id == jobId), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PublishJobRecord?> GetJobByApprovalAsync(Guid approvalId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await ReadJobAsync(db, db.Set<StoredPublishJob>().AsNoTracking().Where(job => job.ApprovalId == approvalId), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PublishAttemptRecord?> GetAttemptAsync(Guid jobId, Guid attemptId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        StoredPublishAttempt? attempt = await db.Set<StoredPublishAttempt>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == attemptId && row.JobId == jobId, cancellationToken)
            .ConfigureAwait(false);
        return attempt is null ? null : PublishingRowMapper.ToRecord(attempt, await PlatformOfJobAsync(db, jobId, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PublishAttemptRecord>> GetAttemptHistoryAsync(Guid jobId, string destination, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        List<StoredPublishAttempt> attempts = await db.Set<StoredPublishAttempt>()
            .AsNoTracking()
            .Where(row => row.JobId == jobId && row.Destination == destination)
            .OrderBy(row => row.AttemptNumber)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (attempts.Count == 0)
        {
            return [];
        }

        PublishingPlatform platform = await PlatformOfJobAsync(db, jobId, cancellationToken).ConfigureAwait(false);
        return [.. attempts.Select(attempt => PublishingRowMapper.ToRecord(attempt, platform))];
    }

    private static async Task<TransactionOutcome<ClaimResult>> ClaimAsync(PenguinPlankDbContext db, ClaimRequest request, CancellationToken cancellationToken)
    {
        StoredPublishJob? job = await LockJobAsync(db, request.JobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.NotFound, null, "The job does not exist."));
        }

        if (job.LeaseExpiresAtUtc is { } leaseEnd && request.NowUtc < leaseEnd)
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.LeaseHeld, job.Status, "Another worker holds the lease."));
        }

        if (job.NextAttemptAtUtc is { } next && request.NowUtc < next)
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.NotDue, job.Status, "The next attempt time has not been reached."));
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, request.ClaimEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.IllegalTransition, job.Status, transition.RejectionMessage ?? "Illegal transition."));
        }

        PublishingPlatform platform = await PlatformOfApprovalAsync(db, job.ApprovalId, cancellationToken).ConfigureAwait(false);
        int attemptNumber = ((await db.Set<StoredPublishAttempt>()
            .Where(row => row.JobId == job.Id)
            .MaxAsync(row => (int?)row.AttemptNumber, cancellationToken)
            .ConfigureAwait(false)) ?? 0) + 1;
        long newToken = job.FencingToken + 1;
        DateTimeOffset leaseExpires = request.NowUtc + request.Lease;
        var attempt = new StoredPublishAttempt
        {
            Id = request.NewAttemptId,
            JobId = job.Id,
            Destination = request.Destination,
            AttemptNumber = attemptNumber,
            FencingToken = newToken,
            StartedAtUtc = request.NowUtc,
            Outcome = AttemptOutcome.Pending,
            CreatedAtUtc = request.NowUtc,
            UpdatedAtUtc = request.NowUtc,
        };

        // SaveChanges #1: the attempt row first, because a job that holds a lease must name an existing attempt (trigger 5b).
        db.Add(attempt);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsUniqueViolation(exception, AttemptNumberIndex)
            || PublishingStoreSupport.IsUniqueViolation(exception, AttemptTokenIndex))
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.LeaseHeld, job.Status, "Another worker claimed the job at the same moment."));
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsUniqueViolation(exception))
        {
            throw new InvalidOperationException("The attempt id is already in use.", exception);
        }

        // Statement #2: the conditional job update. It commits only when exactly one row was affected.
        long observedToken = job.FencingToken;
        byte[] observedVersion = job.RowVersion;
        int rows = await db.Set<StoredPublishJob>()
            .Where(row => row.Id == job.Id && row.FencingToken == observedToken && row.RowVersion == observedVersion)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, newStatus)
                    .SetProperty(row => row.HoldReason, (HoldReason?)null)
                    .SetProperty(row => row.FencingToken, row => row.FencingToken + 1)
                    .SetProperty(row => row.CurrentAttemptId, (Guid?)request.NewAttemptId)
                    .SetProperty(row => row.ClaimedAtUtc, (DateTimeOffset?)request.NowUtc)
                    .SetProperty(row => row.LeaseExpiresAtUtc, (DateTimeOffset?)leaseExpires)
                    .SetProperty(row => row.UpdatedAtUtc, request.NowUtc),
                cancellationToken)
            .ConfigureAwait(false);
        if (rows != 1)
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.LeaseHeld, job.Status, "Another worker claimed the job at the same moment."));
        }

        var claim = new PublishClaim(job.Id, request.NewAttemptId, newToken, leaseExpires);
        return TransactionOutcome<ClaimResult>.Committed(ClaimResult.Won(claim, PublishingRowMapper.ToRecord(attempt, platform), newStatus));
    }

    private static async Task<TransactionOutcome<ClaimResult>> ClaimForReconciliationAsync(PenguinPlankDbContext db, ReconciliationClaimRequest request, CancellationToken cancellationToken)
    {
        StoredPublishJob? job = await LockJobAsync(db, request.JobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.NotFound, null, "The job does not exist."));
        }

        StoredPublishAttempt? attempt = job.CurrentAttemptId is { } attemptId ? await ReadAttemptAsync(db, job.Id, attemptId, cancellationToken).ConfigureAwait(false) : null;
        if (job.Status != PublishStatus.PublishingOutcomeUnknown || attempt is null)
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.IllegalTransition, job.Status, "Only a job with an unknown outcome can be reconciled."));
        }

        if (job.LeaseExpiresAtUtc is { } leaseEnd && request.NowUtc < leaseEnd)
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.LeaseHeld, job.Status, "Another worker holds the lease."));
        }

        long newToken = job.FencingToken + 1;
        DateTimeOffset leaseExpires = request.NowUtc + request.Lease;
        long observedToken = job.FencingToken;
        byte[] observedVersion = job.RowVersion;
        int rows = await db.Set<StoredPublishJob>()
            .Where(row => row.Id == job.Id
                && row.Status == PublishStatus.PublishingOutcomeUnknown
                && row.FencingToken == observedToken
                && row.RowVersion == observedVersion)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.FencingToken, row => row.FencingToken + 1)
                    .SetProperty(row => row.ClaimedAtUtc, (DateTimeOffset?)request.NowUtc)
                    .SetProperty(row => row.LeaseExpiresAtUtc, (DateTimeOffset?)leaseExpires)
                    .SetProperty(row => row.UpdatedAtUtc, request.NowUtc),
                cancellationToken)
            .ConfigureAwait(false);
        if (rows != 1)
        {
            return TransactionOutcome<ClaimResult>.RolledBack(ClaimResult.NotClaimed(ClaimOutcome.LeaseHeld, job.Status, "Another worker holds the lease."));
        }

        PublishingPlatform platform = await PlatformOfApprovalAsync(db, job.ApprovalId, cancellationToken).ConfigureAwait(false);
        var claim = new PublishClaim(job.Id, attempt.Id, newToken, leaseExpires);
        return TransactionOutcome<ClaimResult>.Committed(ClaimResult.Won(claim, PublishingRowMapper.ToRecord(attempt, platform), job.Status));
    }

    private static async Task<TransactionOutcome<TakeoverResult>> TakeOverAsync(PenguinPlankDbContext db, TakeoverRequest request, CancellationToken cancellationToken)
    {
        StoredPublishJob? job = await LockJobAsync(db, request.JobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return TransactionOutcome<TakeoverResult>.RolledBack(new TakeoverResult(TakeoverOutcome.NotFound, null, null, null, "The job does not exist."));
        }

        PublishingPlatform platform = await PlatformOfApprovalAsync(db, job.ApprovalId, cancellationToken).ConfigureAwait(false);
        StoredPublishAttempt? stored = job.CurrentAttemptId is { } id ? await ReadAttemptAsync(db, job.Id, id, cancellationToken).ConfigureAwait(false) : null;
        PublishAttemptRecord? attempt = stored is null ? null : PublishingRowMapper.ToRecord(stored, platform);
        if (attempt is null
            || job.FencingToken != request.ObservedFencingToken
            || job.CurrentAttemptId != request.ObservedAttemptId
            || PublishingStoreSupport.ToVersion(job.RowVersion) != request.ObservedVersion)
        {
            return TransactionOutcome<TakeoverResult>.RolledBack(new TakeoverResult(TakeoverOutcome.StaleRead, attempt, job.Status, null, "The job changed since it was read."));
        }

        if (job.LeaseExpiresAtUtc is not { } leaseEnd || request.NowUtc < leaseEnd)
        {
            return TransactionOutcome<TakeoverResult>.RolledBack(new TakeoverResult(TakeoverOutcome.LeaseNotExpired, attempt, job.Status, null, "The lease has not expired."));
        }

        // The decision is re-made from the stored attempt, so a decision taken from an older read cannot pass.
        PublishEvent? storedDecision = AttemptTakeoverPolicy.ToEvent(AttemptTakeoverPolicy.Decide(attempt, leaseEnd, request.NowUtc));
        if (storedDecision != request.TakeoverEvent)
        {
            return TransactionOutcome<TakeoverResult>.RolledBack(new TakeoverResult(TakeoverOutcome.StaleRead, attempt, job.Status, null, "The attempt no longer supports the decided event."));
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, request.TakeoverEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return TransactionOutcome<TakeoverResult>.RolledBack(new TakeoverResult(TakeoverOutcome.IllegalTransition, attempt, job.Status, null, transition.RejectionMessage));
        }

        AttemptOutcome settled = request.TakeoverEvent == PublishEvent.LeaseExpiredReRunSafe
            ? AttemptOutcome.TransientFailure
            : AttemptOutcome.OutcomeUnknown;
        long observedToken = request.ObservedFencingToken;
        Guid observedAttempt = request.ObservedAttemptId;
        byte[] observedVersion = PublishingStoreSupport.ToRowVersion(request.ObservedVersion);
        DateTimeOffset now = request.NowUtc;
        int jobRows = await db.Set<StoredPublishJob>()
            .Where(row => row.Id == job.Id
                && row.FencingToken == observedToken
                && row.CurrentAttemptId == observedAttempt
                && row.RowVersion == observedVersion
                && row.LeaseExpiresAtUtc <= now)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, newStatus)
                    .SetProperty(row => row.FencingToken, row => row.FencingToken + 1)
                    .SetProperty(row => row.ClaimedAtUtc, (DateTimeOffset?)null)
                    .SetProperty(row => row.LeaseExpiresAtUtc, (DateTimeOffset?)null)
                    .SetProperty(row => row.UpdatedAtUtc, now),
                cancellationToken)
            .ConfigureAwait(false);
        int attemptRows = jobRows != 1
            ? 0
            : await db.Set<StoredPublishAttempt>()
                .Where(row => row.Id == observedAttempt && row.JobId == job.Id && row.OutcomeRecordedAtUtc == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Outcome, settled)
                        .SetProperty(row => row.OutcomeRecordedAtUtc, (DateTimeOffset?)now)
                        .SetProperty(row => row.CompletedAtUtc, (DateTimeOffset?)now)
                        .SetProperty(row => row.UpdatedAtUtc, now),
                    cancellationToken)
                .ConfigureAwait(false);
        if (jobRows != 1 || attemptRows != 1)
        {
            return TransactionOutcome<TakeoverResult>.RolledBack(new TakeoverResult(TakeoverOutcome.StaleRead, attempt, job.Status, null, "The job changed since it was read."));
        }

        return TransactionOutcome<TakeoverResult>.Committed(new TakeoverResult(TakeoverOutcome.TakenOver, attempt, newStatus, job.FencingToken + 1, null));
    }

    private static async Task<TransactionOutcome<StoreWriteResult>> RecordCallStartedAsync(PenguinPlankDbContext db, PublishClaim claim, DateTimeOffset startedAtUtc, CancellationToken cancellationToken)
    {
        Authorisation auth = await AuthoriseAsync(db, claim, cancellationToken).ConfigureAwait(false);
        if (auth.Refusal is not null)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(auth.Refusal);
        }

        StoredPublishJob job = auth.Job!;
        StoredPublishAttempt attempt = auth.Attempt!;
        if (job.LeaseExpiresAtUtc is not { } leaseEnd || startedAtUtc >= leaseEnd)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.LeaseLost());
        }

        if (attempt.PublishCallStartedAtUtc.HasValue || attempt.OutcomeRecordedAtUtc.HasValue)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The attempt already started a publish call or recorded an outcome."));
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, PublishEvent.PublishStarted);
        if (transition.NewStatus is not { } newStatus)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.IllegalTransition(transition));
        }

        int attemptRows = await db.Set<StoredPublishAttempt>()
            .Where(row => row.Id == attempt.Id && row.JobId == job.Id && row.PublishCallStartedAtUtc == null && row.OutcomeRecordedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.PublishCallStartedAtUtc, (DateTimeOffset?)startedAtUtc)
                    .SetProperty(row => row.UpdatedAtUtc, startedAtUtc),
                cancellationToken)
            .ConfigureAwait(false);
        if (attemptRows != 1)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The attempt already started a publish call or recorded an outcome."));
        }

        int jobRows = await Fenced(db, claim)
            .Where(row => row.Status == PublishStatus.Preparing && row.LeaseExpiresAtUtc > startedAtUtc)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.Status, newStatus).SetProperty(row => row.UpdatedAtUtc, startedAtUtc),
                cancellationToken)
            .ConfigureAwait(false);
        return jobRows == 1
            ? TransactionOutcome<StoreWriteResult>.Committed(StoreWriteResult.Ok(newStatus))
            : TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.LeaseLost());
    }

    private async Task<TransactionOutcome<StoreWriteResult>> MergeIdsAsync(PenguinPlankDbContext db, PublishClaim claim, RemoteIdWrite remoteIds, CancellationToken cancellationToken)
    {
        Authorisation auth = await AuthoriseAsync(db, claim, cancellationToken).ConfigureAwait(false);
        if (auth.Refusal is not null)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(auth.Refusal);
        }

        if (auth.Attempt!.OutcomeRecordedAtUtc.HasValue)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The attempt already recorded an outcome."));
        }

        StoreWriteResult result = await MergeRemoteIdsAsync(db, claim, auth.Job!, auth.Attempt, remoteIds, _timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return result.IsOk
            ? TransactionOutcome<StoreWriteResult>.Committed(result)
            : TransactionOutcome<StoreWriteResult>.RolledBack(result);
    }

    private static async Task<TransactionOutcome<StoreWriteResult>> RecordOutcomeAsync(PenguinPlankDbContext db, PublishClaim claim, OutcomeWrite write, CancellationToken cancellationToken)
    {
        Authorisation auth = await AuthoriseAsync(db, claim, cancellationToken).ConfigureAwait(false);
        if (auth.Refusal is not null)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(auth.Refusal);
        }

        StoredPublishJob job = auth.Job!;
        StoredPublishAttempt attempt = auth.Attempt!;
        if (write.StatusEvent is PublishEvent.RemoteIdConfirmed or PublishEvent.ReconcileMatched)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("A publication is completed with CompletePublicationAsync, which writes the evidence and the audit entry with it."));
        }

        if (!s_claimedEvents.Contains(write.StatusEvent))
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("This event is not applied through an outcome write."));
        }

        // The pair is re-checked against the STORED attempt, so a write built for another state cannot move the job.
        bool hasRemotePostId = write.RemoteIds?.PostId is not null || attempt.RemotePostId is not null || job.RemotePostId is not null;
        if (!OutcomeEventPairing.IsAllowed(write.Outcome, write.StatusEvent, attempt.PublishCallStartedAtUtc.HasValue, hasRemotePostId))
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("The status event is not allowed with this outcome for the stored attempt."));
        }

        if (attempt.OutcomeRecordedAtUtc.HasValue)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The attempt already recorded an outcome."));
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, write.StatusEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.IllegalTransition(transition));
        }

        HoldReason? holdReason = null;
        if (newStatus == PublishStatus.Held)
        {
            holdReason = write.HoldReason
                ?? PublishStatusMachine.ImpliedHoldReason(write.StatusEvent)
                ?? (write.StatusEvent == PublishEvent.Invalidated ? HoldReason.ApprovalInvalidated : null);
            if (holdReason is null)
            {
                return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("A hold needs a reason."));
            }
        }

        RemoteIdWrite? ids = write.RemoteIds;
        if (ids is not null && Conflicts(job, attempt, ids))
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("A different remote value is already stored."));
        }

        DateTimeOffset now = write.RecordedAtUtc;
        string? detail = write.DetailRedacted;
        int attemptRows = await db.Set<StoredPublishAttempt>()
            .Where(row => row.Id == attempt.Id && row.JobId == job.Id && row.OutcomeRecordedAtUtc == null)
            .ExecuteUpdateAsync(
                setters =>
                {
                    setters
                        .SetProperty(row => row.Outcome, write.Outcome)
                        .SetProperty(row => row.OutcomeRecordedAtUtc, (DateTimeOffset?)now)
                        .SetProperty(row => row.CompletedAtUtc, (DateTimeOffset?)now)
                        .SetProperty(row => row.UpdatedAtUtc, now);
                    if (detail is not null)
                    {
                        setters.SetProperty(row => row.DetailRedacted, detail);
                    }

                    if (ids?.ContainerId is { } container)
                    {
                        setters.SetProperty(row => row.RemoteContainerId, container);
                    }

                    if (ids?.PostId is { } post)
                    {
                        setters.SetProperty(row => row.RemotePostId, post);
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
        if (attemptRows != 1)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The attempt already recorded an outcome."));
        }

        int jobRows = await Fenced(db, claim)
            .ExecuteUpdateAsync(
                setters =>
                {
                    ApplyStatus(setters, newStatus, holdReason, now, write.NextAttemptAtUtc, detail);
                    ApplyJobRemoteIds(setters, ids);
                },
                cancellationToken)
            .ConfigureAwait(false);
        return jobRows == 1
            ? TransactionOutcome<StoreWriteResult>.Committed(StoreWriteResult.Ok(newStatus))
            : TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.LeaseLost());
    }

    private static async Task<TransactionOutcome<StoreWriteResult>> CompleteAsync(PenguinPlankDbContext db, PublicationCompletion completion, CancellationToken cancellationToken)
    {
        bool ownerPath = completion.Path == PublicationCompletionPath.OwnerConfirmed;
        StoredPublishJob job;
        StoredPublishAttempt? attempt;
        if (ownerPath)
        {
            StoredPublishJob? found = await LockJobAsync(db, completion.JobId, cancellationToken).ConfigureAwait(false);
            if (found is null)
            {
                return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.NotFound("The job does not exist."));
            }

            job = found;
            if (PublishingStoreSupport.ToVersion(job.RowVersion) != completion.ExpectedVersion)
            {
                return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The job changed since it was read."));
            }

            if (job.LeaseExpiresAtUtc is { } leaseEnd && completion.CompletedAtUtc < leaseEnd)
            {
                return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("A worker holds the lease."));
            }

            attempt = job.CurrentAttemptId is { } currentId ? await ReadAttemptAsync(db, job.Id, currentId, cancellationToken).ConfigureAwait(false) : null;
        }
        else
        {
            Authorisation auth = await AuthoriseAsync(db, completion.Claim!, cancellationToken).ConfigureAwait(false);
            if (auth.Refusal is not null)
            {
                return TransactionOutcome<StoreWriteResult>.RolledBack(auth.Refusal);
            }

            job = auth.Job!;
            attempt = auth.Attempt;
        }

        if (!ownerPath)
        {
            bool hasRemotePostId = completion.RemoteIds?.PostId is not null || attempt!.RemotePostId is not null || job.RemotePostId is not null;
            if (!OutcomeEventPairing.IsAllowed(AttemptOutcome.Succeeded, completion.StatusEvent, attempt!.PublishCallStartedAtUtc.HasValue, hasRemotePostId))
            {
                return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("The completion event is not allowed for the stored attempt."));
            }

            bool resolvesUncertainty = completion.Path == PublicationCompletionPath.ReconciliationMatch
                && attempt.OutcomeRecordedAtUtc.HasValue
                && s_uncertainOutcomes.Contains(attempt.Outcome);
            if (attempt.OutcomeRecordedAtUtc.HasValue && !resolvesUncertainty)
            {
                return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The attempt already recorded an outcome."));
            }
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, completion.StatusEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.IllegalTransition(transition));
        }

        // A worker path stores the publication id as the post id too, so a Published job always carries a reference.
        RemoteIdWrite? ids = completion.RemoteIds;
        if (!ownerPath && ids?.PostId is null)
        {
            ids = new RemoteIdWrite(ids?.ContainerId, completion.RemotePublicationId, ids?.PostUrl, ids?.ContainerReadyAtUtc);
        }

        if (ids is not null && (Differs(job.RemoteContainerId, ids.ContainerId) || Differs(job.RemotePostId, ids.PostId) || Differs(job.RemotePostUrl, ids.PostUrl)
            || (!ownerPath && (Differs(attempt!.RemoteContainerId, ids.ContainerId) || Differs(attempt.RemotePostId, ids.PostId)))
            || (ownerPath && attempt is not null && Differs(attempt.RemotePostId, ids.PostId))))
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("A different remote value is already stored."));
        }

        string? postId = ids?.PostId ?? job.RemotePostId;
        string? postUrl = ids?.PostUrl ?? job.RemotePostUrl;
        if (postId is null && postUrl is null)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("A Published job needs a remote post id or post URL."));
        }

        if (completion.RemotePublicationId is not null && postId is not null && !string.Equals(postId, completion.RemotePublicationId, StringComparison.Ordinal))
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The remote publication id differs from the stored post id."));
        }

        StoredPublishEvidence? evidence = await db.Set<StoredPublishEvidence>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.ApprovalId == job.ApprovalId, cancellationToken)
            .ConfigureAwait(false);
        if (evidence is null)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("The evidence row does not exist."));
        }

        bool evidenceComplete = evidence.RemotePublicationId is not null && evidence.PublishedAtUtc.HasValue;
        if (completion.RemotePublicationId is not null && evidenceComplete
            && (!string.Equals(evidence.RemotePublicationId, completion.RemotePublicationId, StringComparison.Ordinal) || evidence.PublishedAtUtc != completion.PublishedAtUtc))
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The publication facts are already recorded."));
        }

        PublishAuditEntry audit = completion.ToAuditEntry(job.ApprovalId);
        DateTimeOffset now = completion.CompletedAtUtc;

        // Statement 1: the attempt outcome. A worker path resolves an uncertain or pending outcome once; the Owner path
        // resolves a pending or uncertain attempt and leaves a definite outcome untouched.
        if (attempt is not null && (!ownerPath || !attempt.OutcomeRecordedAtUtc.HasValue || s_uncertainOutcomes.Contains(attempt.Outcome)))
        {
            string? container = ownerPath ? null : ids?.ContainerId;
            string? attemptPost = ownerPath ? null : postId;
            int attemptRows = await db.Set<StoredPublishAttempt>()
                .Where(row => row.Id == attempt.Id
                    && row.JobId == job.Id
                    && (row.OutcomeRecordedAtUtc == null
                        || row.Outcome == AttemptOutcome.TimeoutAfterSend
                        || row.Outcome == AttemptOutcome.ConnectionLostAfterSend
                        || row.Outcome == AttemptOutcome.OutcomeUnknown))
                .ExecuteUpdateAsync(
                    setters =>
                    {
                        setters
                            .SetProperty(row => row.Outcome, AttemptOutcome.Succeeded)
                            .SetProperty(row => row.OutcomeRecordedAtUtc, (DateTimeOffset?)now)
                            .SetProperty(row => row.CompletedAtUtc, (DateTimeOffset?)now)
                            .SetProperty(row => row.UpdatedAtUtc, now);
                        if (container is not null && attempt.RemoteContainerId is null)
                        {
                            setters.SetProperty(row => row.RemoteContainerId, container);
                        }

                        if (attemptPost is not null && attempt.RemotePostId is null)
                        {
                            setters.SetProperty(row => row.RemotePostId, attemptPost);
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            if (attemptRows != 1)
            {
                return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The attempt already recorded an outcome."));
            }
        }

        // Statement 2: the job, conditional on the fence (worker paths) or on the row version and a free lease (Owner path).
        IQueryable<StoredPublishJob> jobTarget = ownerPath
            ? OwnerTarget(db, job, now)
            : Fenced(db, completion.Claim!);
        int jobRows = await jobTarget
            .ExecuteUpdateAsync(
                setters =>
                {
                    ApplyStatus(setters, newStatus, null, now, null, null);
                    ApplyJobRemoteIds(setters, ids);
                    if (ownerPath)
                    {
                        setters.SetProperty(row => row.FencingToken, row => row.FencingToken + 1);
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
        if (jobRows != 1)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(ownerPath ? StoreWriteResult.Conflict("The job changed since it was read.") : StoreWriteResult.LeaseLost());
        }

        // Statement 3: the evidence publication pair, write-once. The pair is set only when both values are known.
        if (completion.RemotePublicationId is not null && completion.PublishedAtUtc is { } publishedAt)
        {
            string publicationId = completion.RemotePublicationId;
            int evidenceRows = await db.Set<StoredPublishEvidence>()
                .Where(row => row.ApprovalId == job.ApprovalId
                    && ((row.RemotePublicationId == null && row.PublishedAtUtc == null)
                        || (row.RemotePublicationId == publicationId && row.PublishedAtUtc == publishedAt)))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.RemotePublicationId, publicationId)
                        .SetProperty(row => row.PublishedAtUtc, (DateTimeOffset?)publishedAt)
                        .SetProperty(row => row.UpdatedAtUtc, now),
                    cancellationToken)
                .ConfigureAwait(false);
            if (evidenceRows != 1)
            {
                return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The publication facts are already recorded."));
            }
        }

        // Statement 4: the audit entry. A used entry id is a typed conflict that rolls everything back.
        db.Add(PublishingRowMapper.ToRow(audit));
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsUniqueViolation(exception))
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The audit entry id already exists."));
        }

        return TransactionOutcome<StoreWriteResult>.Committed(StoreWriteResult.Ok(newStatus));
    }

    private static async Task<TransactionOutcome<StoreWriteResult>> RecordNoMatchAsync(PenguinPlankDbContext db, PublishClaim claim, ReconciledNoMatchWrite write, CancellationToken cancellationToken)
    {
        Authorisation auth = await AuthoriseAsync(db, claim, cancellationToken).ConfigureAwait(false);
        if (auth.Refusal is not null)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(auth.Refusal);
        }

        StoredPublishJob job = auth.Job!;
        StoredPublishAttempt attempt = auth.Attempt!;
        if (attempt.RemotePostId is not null || job.RemotePostId is not null)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("A stored remote post id means the post may exist, so no-match cannot be recorded."));
        }

        PublishingPlatform platform = await PlatformOfApprovalAsync(db, job.ApprovalId, cancellationToken).ConfigureAwait(false);
        string destination = attempt.Destination;
        List<StoredPublishAttempt> sameScope = await db.Set<StoredPublishAttempt>()
            .AsNoTracking()
            .Where(row => row.JobId == job.Id && row.Destination == destination)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        PublishAttemptRecord[] history = [.. sameScope.Select(row => PublishingRowMapper.ToRecord(row, platform))];
        RepeatAttemptDecision decision = RepeatAttemptPolicy.Decide(platform, history);
        if (RepeatAttemptPolicy.ToEvent(decision) is not { } statusEvent)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.RepeatBudgetSpent());
        }

        if (!s_uncertainOutcomes.Contains(attempt.Outcome) || !attempt.OutcomeRecordedAtUtc.HasValue)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("Only an attempt with an uncertain outcome can be reconciled."));
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, statusEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.IllegalTransition(transition));
        }

        DateTimeOffset now = write.RecordedAtUtc;
        string? detail = write.DetailRedacted;
        int attemptRows = await db.Set<StoredPublishAttempt>()
            .Where(row => row.Id == attempt.Id
                && row.JobId == job.Id
                && (row.Outcome == AttemptOutcome.TimeoutAfterSend
                    || row.Outcome == AttemptOutcome.ConnectionLostAfterSend
                    || row.Outcome == AttemptOutcome.OutcomeUnknown))
            .ExecuteUpdateAsync(
                setters =>
                {
                    setters
                        .SetProperty(row => row.Outcome, AttemptOutcome.ReconciledNoMatch)
                        .SetProperty(row => row.OutcomeRecordedAtUtc, (DateTimeOffset?)now)
                        .SetProperty(row => row.CompletedAtUtc, (DateTimeOffset?)now)
                        .SetProperty(row => row.UpdatedAtUtc, now);
                    if (detail is not null)
                    {
                        setters.SetProperty(row => row.DetailRedacted, detail);
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
        if (attemptRows != 1)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("Only an attempt with an uncertain outcome can be reconciled."));
        }

        int jobRows = await Fenced(db, claim)
            .ExecuteUpdateAsync(setters => ApplyStatus(setters, newStatus, null, now, write.NextAttemptAtUtc, detail), cancellationToken)
            .ConfigureAwait(false);
        return jobRows == 1
            ? TransactionOutcome<StoreWriteResult>.Committed(StoreWriteResult.Ok(newStatus))
            : TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.LeaseLost());
    }

    private static async Task<TransactionOutcome<StoreWriteResult>> ApplyOwnerAsync(PenguinPlankDbContext db, OwnerStatusChange change, CancellationToken cancellationToken)
    {
        StoredPublishJob? job = await LockJobAsync(db, change.JobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.NotFound("The job does not exist."));
        }

        if (PublishingStoreSupport.ToVersion(job.RowVersion) != change.ExpectedVersion)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The job changed since it was read."));
        }

        if (change.StatusEvent == PublishEvent.OwnerResolvedPublished)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("The Owner's confirmation of a publication goes through CompletePublicationAsync."));
        }

        if (!s_ownerEvents.Contains(change.StatusEvent))
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("This event needs a claim."));
        }

        if (job.LeaseExpiresAtUtc is { } leaseEnd && change.NowUtc < leaseEnd)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("A worker holds the lease."));
        }

        if (change.StatusEvent == PublishEvent.Hold && (job.Status != PublishStatus.Scheduled || change.HoldReason is null))
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Invalid("Only a Scheduled job is held without a claim, and a hold needs a reason."));
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, change.StatusEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.IllegalTransition(transition));
        }

        // An Owner event fences every outstanding claim: the token increment makes an older worker's next write LeaseLost.
        DateTimeOffset now = change.NowUtc;
        int rows = await OwnerTarget(db, job, now)
            .ExecuteUpdateAsync(
                setters =>
                {
                    ApplyStatus(setters, newStatus, newStatus == PublishStatus.Held ? change.HoldReason : null, now, change.NextAttemptAtUtc, change.DetailRedacted);
                    setters.SetProperty(row => row.FencingToken, row => row.FencingToken + 1);
                },
                cancellationToken)
            .ConfigureAwait(false);
        return rows == 1
            ? TransactionOutcome<StoreWriteResult>.Committed(StoreWriteResult.Ok(newStatus))
            : TransactionOutcome<StoreWriteResult>.RolledBack(StoreWriteResult.Conflict("The job changed since it was read."));
    }

    private static async Task<StoreWriteResult> MergeRemoteIdsAsync(
        PenguinPlankDbContext db,
        PublishClaim claim,
        StoredPublishJob job,
        StoredPublishAttempt attempt,
        RemoteIdWrite ids,
        DateTimeOffset stamp,
        CancellationToken cancellationToken)
    {
        if (Conflicts(job, attempt, ids))
        {
            return StoreWriteResult.Conflict("A different remote value is already stored.");
        }

        bool jobChanges = (ids.ContainerId is not null && job.RemoteContainerId is null)
            || (ids.PostId is not null && job.RemotePostId is null)
            || (ids.PostUrl is not null && job.RemotePostUrl is null)
            || (ids.ContainerReadyAtUtc is not null && ids.ContainerReadyAtUtc != job.ContainerReadyAtUtc);
        bool attemptChanges = (ids.ContainerId is not null && attempt.RemoteContainerId is null) || (ids.PostId is not null && attempt.RemotePostId is null);
        if (!jobChanges && !attemptChanges)
        {
            return StoreWriteResult.Ok(job.Status);
        }

        if (attemptChanges)
        {
            int attemptRows = await db.Set<StoredPublishAttempt>()
                .Where(row => row.Id == attempt.Id && row.JobId == job.Id && row.OutcomeRecordedAtUtc == null)
                .ExecuteUpdateAsync(
                    setters =>
                    {
                        setters.SetProperty(row => row.UpdatedAtUtc, stamp);
                        if (ids.ContainerId is { } container && attempt.RemoteContainerId is null)
                        {
                            setters.SetProperty(row => row.RemoteContainerId, container);
                        }

                        if (ids.PostId is { } post && attempt.RemotePostId is null)
                        {
                            setters.SetProperty(row => row.RemotePostId, post);
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            if (attemptRows != 1)
            {
                return StoreWriteResult.Conflict("The attempt already recorded an outcome.");
            }
        }

        // The job row is updated even when only the attempt changes, so its row version moves and a takeover decided from
        // an older read is refused as stale (design: takeover carries the observed row version).
        int jobRows = await Fenced(db, claim)
            .ExecuteUpdateAsync(
                setters =>
                {
                    setters.SetProperty(row => row.UpdatedAtUtc, stamp);
                    ApplyJobRemoteIds(setters, ids);
                },
                cancellationToken)
            .ConfigureAwait(false);
        return jobRows == 1 ? StoreWriteResult.Ok(job.Status) : StoreWriteResult.LeaseLost();
    }

    private static bool Conflicts(StoredPublishJob job, StoredPublishAttempt attempt, RemoteIdWrite write) =>
        Differs(job.RemoteContainerId, write.ContainerId)
        || Differs(job.RemotePostId, write.PostId)
        || Differs(job.RemotePostUrl, write.PostUrl)
        || Differs(attempt.RemoteContainerId, write.ContainerId)
        || Differs(attempt.RemotePostId, write.PostId);

    private static bool Differs(string? stored, string? written) =>
        stored is not null && written is not null && !string.Equals(stored, written, StringComparison.Ordinal);

    private static void ApplyStatus(
        UpdateSettersBuilder<StoredPublishJob> setters,
        PublishStatus newStatus,
        HoldReason? holdReason,
        DateTimeOffset nowUtc,
        DateTimeOffset? nextAttemptAtUtc,
        string? detailRedacted)
    {
        bool terminal = newStatus is PublishStatus.Published or PublishStatus.Cancelled;
        setters
            .SetProperty(row => row.Status, newStatus)
            .SetProperty(row => row.HoldReason, newStatus == PublishStatus.Held ? holdReason : null)
            .SetProperty(row => row.ClaimedAtUtc, (DateTimeOffset?)null)
            .SetProperty(row => row.LeaseExpiresAtUtc, (DateTimeOffset?)null)
            .SetProperty(row => row.NextAttemptAtUtc, newStatus == PublishStatus.Scheduled ? nextAttemptAtUtc : null)
            .SetProperty(row => row.FailedAtUtc, newStatus == PublishStatus.Failed ? (DateTimeOffset?)nowUtc : null)
            .SetProperty(row => row.UpdatedAtUtc, nowUtc);
        if (terminal)
        {
            setters.SetProperty(row => row.TerminalAtUtc, (DateTimeOffset?)nowUtc);
        }

        if (detailRedacted is not null)
        {
            setters.SetProperty(row => row.LastErrorRedacted, detailRedacted);
        }
    }

    private static void ApplyJobRemoteIds(UpdateSettersBuilder<StoredPublishJob> setters, RemoteIdWrite? ids)
    {
        if (ids is null)
        {
            return;
        }

        if (ids.ContainerId is { } container)
        {
            setters.SetProperty(row => row.RemoteContainerId, container);
        }

        if (ids.PostId is { } post)
        {
            setters.SetProperty(row => row.RemotePostId, post);
        }

        if (ids.PostUrl is { } url)
        {
            setters.SetProperty(row => row.RemotePostUrl, url);
        }

        if (ids.ContainerReadyAtUtc is { } ready)
        {
            setters.SetProperty(row => row.ContainerReadyAtUtc, (DateTimeOffset?)ready);
        }
    }

    /// <summary>The fence predicate F of the schema review: the job's current token and attempt must be the claim's, and both must be initialised.</summary>
    private static IQueryable<StoredPublishJob> Fenced(PenguinPlankDbContext db, PublishClaim claim)
    {
        long token = claim.FencingToken;
        Guid attemptId = claim.AttemptId;
        Guid jobId = claim.JobId;
        return db.Set<StoredPublishJob>().Where(row =>
            row.Id == jobId
            && row.FencingToken == token
            && row.CurrentAttemptId == attemptId
            && token > 0
            && attemptId != Guid.Empty);
    }

    /// <summary>The Owner predicate: the row version the Owner read, and no lease that is still held.</summary>
    private static IQueryable<StoredPublishJob> OwnerTarget(PenguinPlankDbContext db, StoredPublishJob observed, DateTimeOffset nowUtc)
    {
        Guid jobId = observed.Id;
        byte[] version = observed.RowVersion;
        return db.Set<StoredPublishJob>().Where(row =>
            row.Id == jobId
            && row.RowVersion == version
            && (row.LeaseExpiresAtUtc == null || row.LeaseExpiresAtUtc <= nowUtc));
    }

    private static Task<StoredPublishJob?> LockJobAsync(PenguinPlankDbContext db, Guid jobId, CancellationToken cancellationToken) =>
        db.Set<StoredPublishJob>()
            .FromSql($"SELECT * FROM [PublishJobs] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {jobId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

    private static Task<StoredPublishAttempt?> ReadAttemptAsync(PenguinPlankDbContext db, Guid jobId, Guid attemptId, CancellationToken cancellationToken) =>
        db.Set<StoredPublishAttempt>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == attemptId && row.JobId == jobId, cancellationToken);

    private static Task<PublishingPlatform> PlatformOfApprovalAsync(PenguinPlankDbContext db, Guid approvalId, CancellationToken cancellationToken) =>
        db.Set<StoredPublishApproval>().Where(row => row.Id == approvalId).Select(row => row.Platform).SingleAsync(cancellationToken);

    private static Task<PublishingPlatform> PlatformOfJobAsync(PenguinPlankDbContext db, Guid jobId, CancellationToken cancellationToken) =>
        db.Set<StoredPublishJob>()
            .Where(job => job.Id == jobId)
            .Join(db.Set<StoredPublishApproval>(), job => job.ApprovalId, approval => approval.Id, (job, approval) => approval.Platform)
            .SingleAsync(cancellationToken);

    private static async Task<PublishJobRecord?> ReadJobAsync(PenguinPlankDbContext db, IQueryable<StoredPublishJob> query, CancellationToken cancellationToken)
    {
        StoredPublishJob? job = await query.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return job is null
            ? null
            : PublishingRowMapper.ToRecord(job, await PlatformOfApprovalAsync(db, job.ApprovalId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Applies the fence to a claimed write: the row lock is taken first, then the stored fence is compared with the claim.</summary>
    private static async Task<Authorisation> AuthoriseAsync(PenguinPlankDbContext db, PublishClaim claim, CancellationToken cancellationToken)
    {
        if (!claim.IsInitialised)
        {
            return new Authorisation(StoreWriteResult.LeaseLost(), null, null);
        }

        StoredPublishJob? job = await LockJobAsync(db, claim.JobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return new Authorisation(StoreWriteResult.NotFound("The job does not exist."), null, null);
        }

        // A claim whose lease was released (an outcome, completion or takeover cleared it) is over, even though the token and
        // attempt id are unchanged: the worker that recorded an uncertain outcome must not reconcile with its old claim.
        if (job.LeaseExpiresAtUtc is null
            || !FencingPolicy.Accept(job.FencingToken, job.CurrentAttemptId ?? Guid.Empty, claim.FencingToken, claim.AttemptId))
        {
            return new Authorisation(StoreWriteResult.LeaseLost(), null, null);
        }

        StoredPublishAttempt? attempt = await ReadAttemptAsync(db, job.Id, claim.AttemptId, cancellationToken).ConfigureAwait(false);
        return attempt is null
            ? new Authorisation(StoreWriteResult.LeaseLost(), null, null)
            : new Authorisation(null, job, attempt);
    }

    private sealed record Authorisation(StoreWriteResult? Refusal, StoredPublishJob? Job, StoredPublishAttempt? Attempt);
}
