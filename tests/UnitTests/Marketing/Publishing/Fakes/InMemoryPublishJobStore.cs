using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>
/// An in-memory <see cref="IPublishJobStore"/> that models the relational store's concurrency and failure semantics.
/// Claims, takeovers and claimed writes run atomically under one gate, the fencing token is incremented on every claim
/// and takeover, every status change goes through <see cref="PublishStatusMachine"/>, and a composite write that fails
/// part-way leaves nothing behind.
/// </summary>
internal sealed class InMemoryPublishJobStore : IPublishJobStore
{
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

    private readonly InMemoryPublishingDatabase _database;

    public InMemoryPublishJobStore(InMemoryPublishingDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public Task<ClaimResult> TryClaimAsync(ClaimRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _database.TransactAsync(() => Claim(request), result => result.IsClaimed, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ClaimResult> TryClaimForReconciliationAsync(ReconciliationClaimRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _database.TransactAsync(() => ClaimForReconciliation(request), result => result.IsClaimed, cancellationToken);
    }

    /// <inheritdoc />
    public Task<TakeoverResult> TryTakeOverExpiredLeaseAsync(TakeoverRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _database.TransactAsync(() => TakeOver(request), result => result.IsTakenOver, cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordPublishCallStartedAsync(PublishClaim claim, DateTimeOffset startedAtUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        return _database.TransactAsync(() => RecordCallStarted(claim, startedAtUtc), result => result.IsOk, cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordRemoteIdsAsync(PublishClaim claim, RemoteIdWrite remoteIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(remoteIds);
        return _database.TransactAsync(() => RecordRemoteIds(claim, remoteIds), result => result.IsOk, cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordOutcomeAsync(PublishClaim claim, OutcomeWrite outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(outcome);
        return _database.TransactAsync(() => RecordOutcome(claim, outcome), result => result.IsOk, cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> CompletePublicationAsync(PublicationCompletion completion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completion);
        return _database.TransactAsync(() => Complete(completion), result => result.IsOk, cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordReconciledNoMatchAsync(PublishClaim claim, ReconciledNoMatchWrite write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(write);
        return _database.TransactAsync(() => RecordNoMatch(claim, write), result => result.IsOk, cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> ApplyOwnerEventAsync(OwnerStatusChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        return _database.TransactAsync(() => ApplyOwnerEvent(change), result => result.IsOk, cancellationToken);
    }

    /// <inheritdoc />
    public Task<PublishJobRecord?> GetJobAsync(Guid jobId, CancellationToken cancellationToken) =>
        _database.ReadAsync(() => _database.Jobs.GetValueOrDefault(jobId), cancellationToken);

    /// <inheritdoc />
    public Task<PublishJobRecord?> GetJobByApprovalAsync(Guid approvalId, CancellationToken cancellationToken) =>
        _database.ReadAsync(() => _database.Jobs.Values.FirstOrDefault(job => job.ApprovalId == approvalId), cancellationToken);

    /// <inheritdoc />
    public Task<PublishAttemptRecord?> GetAttemptAsync(Guid jobId, Guid attemptId, CancellationToken cancellationToken) =>
        _database.ReadAsync(
            () => _database.Attempts.TryGetValue(attemptId, out PublishAttemptRecord? attempt) && attempt.JobId == jobId ? attempt : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<PublishAttemptRecord>> GetAttemptHistoryAsync(Guid jobId, string destination, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        return _database.ReadAsync<IReadOnlyList<PublishAttemptRecord>>(
            () =>
            [
                .. _database.Attempts.Values
                    .Where(attempt => attempt.JobId == jobId && string.Equals(attempt.Destination, destination, StringComparison.Ordinal))
                    .OrderBy(attempt => attempt.AttemptNumber),
            ],
            cancellationToken);
    }

    private ClaimResult Claim(ClaimRequest request)
    {
        if (!_database.Jobs.TryGetValue(request.JobId, out PublishJobRecord? job))
        {
            return ClaimResult.NotClaimed(ClaimOutcome.NotFound, null, "The job does not exist.");
        }

        if (job.LeaseExpiresAtUtc is { } leaseEnd && request.NowUtc < leaseEnd)
        {
            return ClaimResult.NotClaimed(ClaimOutcome.LeaseHeld, job.Status, "Another worker holds the lease.");
        }

        if (job.NextAttemptAtUtc is { } next && request.NowUtc < next)
        {
            return ClaimResult.NotClaimed(ClaimOutcome.NotDue, job.Status, "The next attempt time has not been reached.");
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, request.ClaimEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return ClaimResult.NotClaimed(ClaimOutcome.IllegalTransition, job.Status, transition.RejectionMessage ?? "Illegal transition.");
        }

        if (_database.Attempts.ContainsKey(request.NewAttemptId))
        {
            throw new InvalidOperationException("The attempt id is already in use.");
        }

        long token = job.FencingToken + 1;
        int attemptNumber = _database.Attempts.Values.Count(attempt => attempt.JobId == job.JobId) + 1;
        var attempt = new PublishAttemptRecord(
            request.NewAttemptId,
            job.JobId,
            job.Platform,
            request.Destination,
            attemptNumber,
            token,
            request.NowUtc,
            null,
            null,
            null,
            AttemptOutcome.Pending,
            null,
            null);
        _database.Faults.Step("claim.attempt");
        _database.Attempts[attempt.AttemptId] = attempt;
        _database.Faults.Step("claim.job");
        PublishJobRecord claimed = job with
        {
            Status = newStatus,
            HoldReason = null,
            FencingToken = token,
            CurrentAttemptId = request.NewAttemptId,
            ClaimedAtUtc = request.NowUtc,
            LeaseExpiresAtUtc = request.NowUtc + request.Lease,
            Version = _database.NextVersion(),
        };
        _database.Jobs[job.JobId] = claimed;
        var claim = new PublishClaim(job.JobId, request.NewAttemptId, token, request.NowUtc + request.Lease);
        return ClaimResult.Won(claim, attempt, newStatus);
    }

    private ClaimResult ClaimForReconciliation(ReconciliationClaimRequest request)
    {
        if (!_database.Jobs.TryGetValue(request.JobId, out PublishJobRecord? job))
        {
            return ClaimResult.NotClaimed(ClaimOutcome.NotFound, null, "The job does not exist.");
        }

        if (job.Status != PublishStatus.PublishingOutcomeUnknown || job.CurrentAttemptId is not { } attemptId
            || !_database.Attempts.TryGetValue(attemptId, out PublishAttemptRecord? attempt))
        {
            return ClaimResult.NotClaimed(ClaimOutcome.IllegalTransition, job.Status, "Only a job with an unknown outcome can be reconciled.");
        }

        if (job.LeaseExpiresAtUtc is { } leaseEnd && request.NowUtc < leaseEnd)
        {
            return ClaimResult.NotClaimed(ClaimOutcome.LeaseHeld, job.Status, "Another worker holds the lease.");
        }

        long token = job.FencingToken + 1;
        _database.Faults.Step("claim.job");
        _database.Jobs[job.JobId] = job with
        {
            FencingToken = token,
            ClaimedAtUtc = request.NowUtc,
            LeaseExpiresAtUtc = request.NowUtc + request.Lease,
            Version = _database.NextVersion(),
        };
        var claim = new PublishClaim(job.JobId, attemptId, token, request.NowUtc + request.Lease);
        return ClaimResult.Won(claim, attempt, job.Status);
    }

    private TakeoverResult TakeOver(TakeoverRequest request)
    {
        if (!_database.Jobs.TryGetValue(request.JobId, out PublishJobRecord? job))
        {
            return new TakeoverResult(TakeoverOutcome.NotFound, null, null, null, "The job does not exist.");
        }

        PublishAttemptRecord? attempt = job.CurrentAttemptId is { } id ? _database.Attempts.GetValueOrDefault(id) : null;
        if (attempt is null
            || job.FencingToken != request.ObservedFencingToken
            || job.CurrentAttemptId != request.ObservedAttemptId
            || job.Version != request.ObservedVersion)
        {
            return new TakeoverResult(TakeoverOutcome.StaleRead, attempt, job.Status, null, "The job changed since it was read.");
        }

        if (job.LeaseExpiresAtUtc is not { } leaseEnd || request.NowUtc < leaseEnd)
        {
            return new TakeoverResult(TakeoverOutcome.LeaseNotExpired, attempt, job.Status, null, "The lease has not expired.");
        }

        // The decision is re-made from the stored attempt, so a decision taken from an older read cannot pass.
        PublishEvent? storedDecision = AttemptTakeoverPolicy.ToEvent(AttemptTakeoverPolicy.Decide(attempt, leaseEnd, request.NowUtc));
        if (storedDecision != request.TakeoverEvent)
        {
            return new TakeoverResult(TakeoverOutcome.StaleRead, attempt, job.Status, null, "The attempt no longer supports the decided event.");
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, request.TakeoverEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return new TakeoverResult(TakeoverOutcome.IllegalTransition, attempt, job.Status, null, transition.RejectionMessage);
        }

        AttemptOutcome settled = request.TakeoverEvent == PublishEvent.LeaseExpiredReRunSafe
            ? AttemptOutcome.TransientFailure
            : AttemptOutcome.OutcomeUnknown;
        _database.Faults.Step("takeover.attempt");
        _database.Attempts[attempt.AttemptId] = attempt with
        {
            Outcome = settled,
            OutcomeRecordedAtUtc = request.NowUtc,
            CompletedAtUtc = request.NowUtc,
        };
        _database.Faults.Step("takeover.job");
        long newToken = job.FencingToken + 1;
        _database.Jobs[job.JobId] = job with
        {
            Status = newStatus,
            FencingToken = newToken,
            ClaimedAtUtc = null,
            LeaseExpiresAtUtc = null,
            Version = _database.NextVersion(),
        };
        return new TakeoverResult(TakeoverOutcome.TakenOver, attempt, newStatus, newToken, null);
    }

    private StoreWriteResult RecordCallStarted(PublishClaim claim, DateTimeOffset startedAtUtc)
    {
        StoreWriteResult? refusal = Authorise(claim, out PublishJobRecord job, out PublishAttemptRecord attempt);
        if (refusal is not null)
        {
            return refusal;
        }

        if (job.LeaseExpiresAtUtc is not { } leaseEnd || startedAtUtc >= leaseEnd)
        {
            return StoreWriteResult.LeaseLost();
        }

        if (attempt.PublishCallStartedAtUtc.HasValue || attempt.OutcomeRecordedAtUtc.HasValue)
        {
            return StoreWriteResult.Conflict("The attempt already started a publish call or recorded an outcome.");
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, PublishEvent.PublishStarted);
        if (transition.NewStatus is not { } newStatus)
        {
            return StoreWriteResult.IllegalTransition(transition);
        }

        _database.Faults.Step("callStart.attempt");
        _database.Attempts[attempt.AttemptId] = attempt with { PublishCallStartedAtUtc = startedAtUtc };
        _database.Faults.Step("callStart.job");
        _database.Jobs[job.JobId] = job with { Status = newStatus, Version = _database.NextVersion() };
        return StoreWriteResult.Ok(newStatus);
    }

    private StoreWriteResult RecordRemoteIds(PublishClaim claim, RemoteIdWrite remoteIds)
    {
        StoreWriteResult? refusal = Authorise(claim, out PublishJobRecord job, out PublishAttemptRecord attempt);
        if (refusal is not null)
        {
            return refusal;
        }

        if (attempt.OutcomeRecordedAtUtc.HasValue)
        {
            return StoreWriteResult.Conflict("The attempt already recorded an outcome.");
        }

        return ApplyRemoteIds(job, attempt, remoteIds, out _, out _);
    }

    private StoreWriteResult RecordOutcome(PublishClaim claim, OutcomeWrite write)
    {
        StoreWriteResult? refusal = Authorise(claim, out PublishJobRecord job, out PublishAttemptRecord attempt);
        if (refusal is not null)
        {
            return refusal;
        }

        if (write.StatusEvent is PublishEvent.RemoteIdConfirmed or PublishEvent.ReconcileMatched)
        {
            return StoreWriteResult.Invalid("A publication is completed with CompletePublicationAsync, which writes the evidence and the audit entry with it.");
        }

        if (!s_claimedEvents.Contains(write.StatusEvent))
        {
            return StoreWriteResult.Invalid("This event is not applied through an outcome write.");
        }

        // The pair is re-checked against the STORED attempt, so a write built for another state cannot move the job.
        bool hasRemotePostId = write.RemoteIds?.PostId is not null || attempt.RemotePostId is not null || job.RemotePostId is not null;
        if (!OutcomeEventPairing.IsAllowed(write.Outcome, write.StatusEvent, attempt.PublishCallStartedAtUtc.HasValue, hasRemotePostId))
        {
            return StoreWriteResult.Invalid("The status event is not allowed with this outcome for the stored attempt.");
        }

        bool resolvesUncertainty = write.StatusEvent == PublishEvent.ReconcileMatched
            && attempt.OutcomeRecordedAtUtc.HasValue
            && s_uncertainOutcomes.Contains(attempt.Outcome);
        if (attempt.OutcomeRecordedAtUtc.HasValue && !resolvesUncertainty)
        {
            return StoreWriteResult.Conflict("The attempt already recorded an outcome.");
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, write.StatusEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return StoreWriteResult.IllegalTransition(transition);
        }

        HoldReason? holdReason = null;
        if (newStatus == PublishStatus.Held)
        {
            holdReason = write.HoldReason
                ?? PublishStatusMachine.ImpliedHoldReason(write.StatusEvent)
                ?? (write.StatusEvent == PublishEvent.Invalidated ? HoldReason.ApprovalInvalidated : null);
            if (holdReason is null)
            {
                return StoreWriteResult.Invalid("A hold needs a reason.");
            }
        }

        PublishJobRecord updatedJob = job;
        PublishAttemptRecord updatedAttempt = attempt;
        if (write.RemoteIds is not null)
        {
            StoreWriteResult idResult = ApplyRemoteIds(job, attempt, write.RemoteIds, out updatedJob, out updatedAttempt);
            if (!idResult.IsOk)
            {
                return idResult;
            }
        }

        if (newStatus == PublishStatus.Published && updatedJob.RemotePostId is null && updatedJob.RemotePostUrl is null)
        {
            return StoreWriteResult.Invalid("A Published job needs a remote post id or post URL.");
        }

        _database.Faults.Step("outcome.attempt");
        _database.Attempts[attempt.AttemptId] = updatedAttempt with
        {
            Outcome = write.Outcome,
            OutcomeRecordedAtUtc = write.RecordedAtUtc,
            CompletedAtUtc = write.RecordedAtUtc,
        };
        _database.Faults.Step("outcome.job");
        _database.Jobs[job.JobId] = ApplyStatus(updatedJob, newStatus, holdReason, write.RecordedAtUtc, write.NextAttemptAtUtc, write.DetailRedacted);
        return StoreWriteResult.Ok(newStatus);
    }

    private StoreWriteResult Complete(PublicationCompletion completion)
    {
        bool ownerPath = completion.Path == PublicationCompletionPath.OwnerConfirmed;
        PublishJobRecord job;
        PublishAttemptRecord? attempt;
        if (ownerPath)
        {
            if (!_database.Jobs.TryGetValue(completion.JobId, out PublishJobRecord? found))
            {
                return StoreWriteResult.NotFound("The job does not exist.");
            }

            job = found;
            if (job.Version != completion.ExpectedVersion)
            {
                return StoreWriteResult.Conflict("The job changed since it was read.");
            }

            if (job.LeaseExpiresAtUtc is { } leaseEnd && completion.CompletedAtUtc < leaseEnd)
            {
                return StoreWriteResult.Conflict("A worker holds the lease.");
            }

            attempt = job.CurrentAttemptId is { } currentId ? _database.Attempts.GetValueOrDefault(currentId) : null;
        }
        else
        {
            StoreWriteResult? refusal = Authorise(completion.Claim!, out job, out PublishAttemptRecord claimed);
            if (refusal is not null)
            {
                return refusal;
            }

            attempt = claimed;
        }

        if (!ownerPath)
        {
            bool hasRemotePostId = completion.RemoteIds?.PostId is not null || attempt!.RemotePostId is not null || job.RemotePostId is not null;
            if (!OutcomeEventPairing.IsAllowed(AttemptOutcome.Succeeded, completion.StatusEvent, attempt!.PublishCallStartedAtUtc.HasValue, hasRemotePostId))
            {
                return StoreWriteResult.Invalid("The completion event is not allowed for the stored attempt.");
            }

            bool resolvesUncertainty = completion.Path == PublicationCompletionPath.ReconciliationMatch
                && attempt.OutcomeRecordedAtUtc.HasValue
                && s_uncertainOutcomes.Contains(attempt.Outcome);
            if (attempt.OutcomeRecordedAtUtc.HasValue && !resolvesUncertainty)
            {
                return StoreWriteResult.Conflict("The attempt already recorded an outcome.");
            }
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, completion.StatusEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return StoreWriteResult.IllegalTransition(transition);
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
            return StoreWriteResult.Conflict("A different remote value is already stored.");
        }

        string? postId = ids?.PostId ?? job.RemotePostId;
        string? postUrl = ids?.PostUrl ?? job.RemotePostUrl;
        if (postId is null && postUrl is null)
        {
            return StoreWriteResult.Invalid("A Published job needs a remote post id or post URL.");
        }

        if (completion.RemotePublicationId is not null && postId is not null && !string.Equals(postId, completion.RemotePublicationId, StringComparison.Ordinal))
        {
            return StoreWriteResult.Conflict("The remote publication id differs from the stored post id.");
        }

        if (!_database.Evidence.TryGetValue(job.ApprovalId, out PublishEvidenceRecord? evidence))
        {
            return StoreWriteResult.Invalid("The evidence row does not exist.");
        }

        if (completion.RemotePublicationId is not null && evidence.HasPublicationFacts
            && (!string.Equals(evidence.RemotePublicationId, completion.RemotePublicationId, StringComparison.Ordinal) || evidence.PublishedAtUtc != completion.PublishedAtUtc))
        {
            return StoreWriteResult.Conflict("The publication facts are already recorded.");
        }

        PublishAuditEntry audit = completion.ToAuditEntry(job.ApprovalId);
        if (_database.Audit.Any(existing => existing.EntryId == audit.EntryId))
        {
            return StoreWriteResult.Conflict("The audit entry id already exists.");
        }

        _database.Faults.Step("complete.attempt");
        if (attempt is not null && (!ownerPath || !attempt.OutcomeRecordedAtUtc.HasValue || s_uncertainOutcomes.Contains(attempt.Outcome)))
        {
            _database.Attempts[attempt.AttemptId] = attempt with
            {
                Outcome = AttemptOutcome.Succeeded,
                OutcomeRecordedAtUtc = completion.CompletedAtUtc,
                CompletedAtUtc = completion.CompletedAtUtc,
                RemoteContainerId = ownerPath ? attempt.RemoteContainerId : ids?.ContainerId ?? attempt.RemoteContainerId,
                RemotePostId = ownerPath ? attempt.RemotePostId : postId,
            };
        }

        _database.Faults.Step("complete.job");
        PublishJobRecord target = job with
        {
            RemoteContainerId = ids?.ContainerId ?? job.RemoteContainerId,
            RemotePostId = postId,
            RemotePostUrl = postUrl,
            ContainerReadyAtUtc = ids?.ContainerReadyAtUtc ?? job.ContainerReadyAtUtc,
            FencingToken = ownerPath ? job.FencingToken + 1 : job.FencingToken,
        };
        _database.Jobs[job.JobId] = ApplyStatus(target, newStatus, null, completion.CompletedAtUtc, null, null);
        _database.Faults.Step("complete.evidence");
        if (completion.RemotePublicationId is not null)
        {
            _database.Evidence[job.ApprovalId] = evidence with { RemotePublicationId = completion.RemotePublicationId, PublishedAtUtc = completion.PublishedAtUtc };
        }

        _database.Faults.Step("complete.audit");
        _database.Audit.Add(audit);
        return StoreWriteResult.Ok(newStatus);
    }

    private StoreWriteResult RecordNoMatch(PublishClaim claim, ReconciledNoMatchWrite write)
    {
        StoreWriteResult? refusal = Authorise(claim, out PublishJobRecord job, out PublishAttemptRecord attempt);
        if (refusal is not null)
        {
            return refusal;
        }

        if (attempt.RemotePostId is not null || job.RemotePostId is not null)
        {
            return StoreWriteResult.Conflict("A stored remote post id means the post may exist, so no-match cannot be recorded.");
        }

        PublishAttemptRecord[] history =
        [
            .. _database.Attempts.Values.Where(other =>
                other.JobId == attempt.JobId
                && other.Platform == attempt.Platform
                && string.Equals(other.Destination, attempt.Destination, StringComparison.Ordinal)),
        ];
        RepeatAttemptDecision decision = RepeatAttemptPolicy.Decide(attempt.Platform, history);
        if (RepeatAttemptPolicy.ToEvent(decision) is not { } statusEvent)
        {
            return StoreWriteResult.RepeatBudgetSpent();
        }

        if (!s_uncertainOutcomes.Contains(attempt.Outcome) || !attempt.OutcomeRecordedAtUtc.HasValue)
        {
            return StoreWriteResult.Conflict("Only an attempt with an uncertain outcome can be reconciled.");
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, statusEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return StoreWriteResult.IllegalTransition(transition);
        }

        _database.Faults.Step("noMatch.attempt");
        _database.Attempts[attempt.AttemptId] = attempt with
        {
            Outcome = AttemptOutcome.ReconciledNoMatch,
            OutcomeRecordedAtUtc = write.RecordedAtUtc,
            CompletedAtUtc = write.RecordedAtUtc,
        };
        _database.Faults.Step("noMatch.job");
        _database.Jobs[job.JobId] = ApplyStatus(job, newStatus, null, write.RecordedAtUtc, write.NextAttemptAtUtc, write.DetailRedacted);
        return StoreWriteResult.Ok(newStatus);
    }

    private StoreWriteResult ApplyOwnerEvent(OwnerStatusChange change)
    {
        if (!_database.Jobs.TryGetValue(change.JobId, out PublishJobRecord? job))
        {
            return StoreWriteResult.NotFound("The job does not exist.");
        }

        if (job.Version != change.ExpectedVersion)
        {
            return StoreWriteResult.Conflict("The job changed since it was read.");
        }

        if (change.StatusEvent == PublishEvent.OwnerResolvedPublished)
        {
            return StoreWriteResult.Invalid("The Owner's confirmation of a publication goes through CompletePublicationAsync.");
        }

        if (!s_ownerEvents.Contains(change.StatusEvent))
        {
            return StoreWriteResult.Invalid("This event needs a claim.");
        }

        if (job.LeaseExpiresAtUtc is { } leaseEnd && change.NowUtc < leaseEnd)
        {
            return StoreWriteResult.Conflict("A worker holds the lease.");
        }

        if (change.StatusEvent == PublishEvent.Hold && (job.Status != PublishStatus.Scheduled || change.HoldReason is null))
        {
            return StoreWriteResult.Invalid("Only a Scheduled job is held without a claim, and a hold needs a reason.");
        }

        PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, change.StatusEvent);
        if (transition.NewStatus is not { } newStatus)
        {
            return StoreWriteResult.IllegalTransition(transition);
        }

        // An Owner event fences every outstanding claim, so a worker that read the job earlier cannot write afterwards.
        PublishJobRecord target = job with { FencingToken = job.FencingToken + 1 };
        _database.Faults.Step("owner.job");
        _database.Jobs[job.JobId] = ApplyStatus(
            target,
            newStatus,
            newStatus == PublishStatus.Held ? change.HoldReason : null,
            change.NowUtc,
            change.NextAttemptAtUtc,
            change.DetailRedacted);
        return StoreWriteResult.Ok(newStatus);
    }

    private PublishJobRecord ApplyStatus(
        PublishJobRecord job,
        PublishStatus newStatus,
        HoldReason? holdReason,
        DateTimeOffset nowUtc,
        DateTimeOffset? nextAttemptAtUtc,
        string? detailRedacted)
    {
        bool terminal = newStatus is PublishStatus.Published or PublishStatus.Cancelled;
        return job with
        {
            Status = newStatus,
            HoldReason = newStatus == PublishStatus.Held ? holdReason : null,
            ClaimedAtUtc = null,
            LeaseExpiresAtUtc = null,
            NextAttemptAtUtc = newStatus == PublishStatus.Scheduled ? nextAttemptAtUtc : null,
            FailedAtUtc = newStatus == PublishStatus.Failed ? nowUtc : null,
            TerminalAtUtc = terminal ? nowUtc : job.TerminalAtUtc,
            LastErrorRedacted = detailRedacted ?? job.LastErrorRedacted,
            Version = _database.NextVersion(),
        };
    }

    private StoreWriteResult ApplyRemoteIds(
        PublishJobRecord job,
        PublishAttemptRecord attempt,
        RemoteIdWrite write,
        out PublishJobRecord updatedJob,
        out PublishAttemptRecord updatedAttempt)
    {
        updatedJob = job;
        updatedAttempt = attempt;
        if (Differs(job.RemoteContainerId, write.ContainerId)
            || Differs(job.RemotePostId, write.PostId)
            || Differs(job.RemotePostUrl, write.PostUrl)
            || Differs(attempt.RemoteContainerId, write.ContainerId)
            || Differs(attempt.RemotePostId, write.PostId))
        {
            return StoreWriteResult.Conflict("A different remote value is already stored.");
        }

        updatedJob = job with
        {
            RemoteContainerId = write.ContainerId ?? job.RemoteContainerId,
            RemotePostId = write.PostId ?? job.RemotePostId,
            RemotePostUrl = write.PostUrl ?? job.RemotePostUrl,
            ContainerReadyAtUtc = write.ContainerReadyAtUtc ?? job.ContainerReadyAtUtc,
        };
        updatedAttempt = attempt with
        {
            RemoteContainerId = write.ContainerId ?? attempt.RemoteContainerId,
            RemotePostId = write.PostId ?? attempt.RemotePostId,
        };
        if (updatedJob != job || updatedAttempt != attempt)
        {
            _database.Faults.Step("remoteIds.attempt");
            _database.Attempts[attempt.AttemptId] = updatedAttempt;
            _database.Faults.Step("remoteIds.job");
            _database.Jobs[job.JobId] = updatedJob with { Version = _database.NextVersion() };
        }

        return StoreWriteResult.Ok(job.Status);
    }

    private static bool Differs(string? stored, string? written) => stored is not null && written is not null && !string.Equals(stored, written, StringComparison.Ordinal);

    private StoreWriteResult? Authorise(PublishClaim claim, out PublishJobRecord job, out PublishAttemptRecord attempt)
    {
        job = null!;
        attempt = null!;
        if (!claim.IsInitialised)
        {
            return StoreWriteResult.LeaseLost();
        }

        if (!_database.Jobs.TryGetValue(claim.JobId, out PublishJobRecord? current))
        {
            return StoreWriteResult.NotFound("The job does not exist.");
        }

        if (current.LeaseExpiresAtUtc is null
            || !FencingPolicy.Accept(current.FencingToken, current.CurrentAttemptId ?? Guid.Empty, claim.FencingToken, claim.AttemptId)
            || !_database.Attempts.TryGetValue(claim.AttemptId, out PublishAttemptRecord? currentAttempt)
            || currentAttempt.JobId != current.JobId)
        {
            return StoreWriteResult.LeaseLost();
        }

        job = current;
        attempt = currentAttempt;
        return null;
    }
}
