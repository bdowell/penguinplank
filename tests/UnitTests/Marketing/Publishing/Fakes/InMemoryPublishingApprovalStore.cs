using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>
/// An in-memory <see cref="IPublishingApprovalStore"/>. <see cref="ApproveAsync"/> runs the sequence insert Pending
/// approval, insert job, insert evidence, transition to Approved in one transaction, and the last step refuses an
/// approval that has no job or evidence row, as the database guard does.
/// </summary>
internal sealed class InMemoryPublishingApprovalStore : IPublishingApprovalStore
{
    private readonly InMemoryPublishingDatabase _database;

    public InMemoryPublishingApprovalStore(InMemoryPublishingDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public Task<ApproveResult> ApproveAsync(NewApproval approval, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return _database.TransactAsync(() => Approve(approval), result => result.IsApproved, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApprovalChangeResult> WithdrawAsync(Guid approvalId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        _database.TransactAsync(() => Withdraw(approvalId, nowUtc), result => result.IsChanged, cancellationToken);

    /// <inheritdoc />
    public Task<ApprovalChangeResult> InvalidateAsync(Guid approvalId, InvalidationTrigger trigger, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        _database.TransactAsync(() => Invalidate(approvalId, trigger, nowUtc), result => result.IsChanged, cancellationToken);

    /// <inheritdoc />
    public Task<ApprovalRecord?> GetAsync(Guid approvalId, CancellationToken cancellationToken) =>
        _database.ReadAsync(
            () => _database.Approvals.TryGetValue(approvalId, out ApprovalRecord? approval) ? _database.WithJob(approval) : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<ApprovalRecord?> GetLiveAsync(Guid draftId, PublishingPlatform platform, CancellationToken cancellationToken) =>
        _database.ReadAsync(
            () => FindLive(draftId, platform) is { } live ? _database.WithJob(live) : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<ApprovalRecord>> ListByDraftAsync(Guid draftId, CancellationToken cancellationToken) =>
        _database.ReadAsync<IReadOnlyList<ApprovalRecord>>(
            () =>
            [
                .. _database.Approvals.Values
                    .Where(approval => approval.DraftId == draftId)
                    .OrderByDescending(approval => approval.CreatedAtUtc)
                    .Select(_database.WithJob),
            ],
            cancellationToken);

    private ApproveResult Approve(NewApproval request)
    {
        if (_database.Approvals.ContainsKey(request.ApprovalId)
            || _database.Jobs.ContainsKey(request.JobId)
            || _database.Evidence.ContainsKey(request.ApprovalId))
        {
            return new ApproveResult(ApproveOutcome.DuplicateId, null);
        }

        PublishingPlatform platform = request.Snapshot.Content.Platform;
        if (FindLive(request.DraftId, platform) is not null)
        {
            return new ApproveResult(ApproveOutcome.LiveApprovalExists, null);
        }

        PreparedImageRef imageRef = request.Snapshot.Content.PreparedImage;
        if (!_database.Images.TryGetValue(imageRef.Id, out PreparedImageRecord? image)
            || image.IsPurged
            || !string.Equals(image.Sha256, imageRef.Sha256, StringComparison.Ordinal))
        {
            return new ApproveResult(ApproveOutcome.PreparedImageUnavailable, null);
        }

        // Evidence outlives the image (Requirement 12.15), so its facts come from the stored row; a caller that
        // supplies different facts has a bug and is refused instead of recorded.
        PublishEvidenceSeed seed = request.Evidence;
        if (seed.ImageWidth != image.Width
            || seed.ImageHeight != image.Height
            || seed.ImageSizeBytes != image.SizeBytes
            || !string.Equals(seed.MimeType, image.MimeType, StringComparison.OrdinalIgnoreCase))
        {
            return new ApproveResult(ApproveOutcome.EvidenceMismatch, null);
        }

        var pending = new ApprovalRecord(
            request.ApprovalId,
            request.DraftId,
            platform,
            ApprovalState.Pending,
            request.Snapshot,
            request.Schedule,
            request.CreatedBy,
            request.CreatedAtUtc,
            request.CreatedAtUtc,
            null,
            null,
            _database.NextVersion());
        _database.Faults.Step("approval.insertPending");
        _database.Approvals[pending.ApprovalId] = pending;

        _database.Faults.Step("approval.insertJob");
        _database.Jobs[request.JobId] = new PublishJobRecord(
            request.JobId,
            request.ApprovalId,
            platform,
            request.InitialJobStatus,
            request.InitialHoldReason,
            0,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            _database.NextVersion());

        _database.Faults.Step("approval.insertEvidence");
        _database.Evidence[request.ApprovalId] = new PublishEvidenceRecord(
            request.ApprovalId,
            platform,
            image.Sha256,
            image.Width,
            image.Height,
            image.SizeBytes,
            image.MimeType,
            request.Snapshot.ContentHash,
            null,
            null);

        _database.Faults.Step("approval.markApproved");
        if (_database.JobIdForApproval(request.ApprovalId) is null || !_database.Evidence.ContainsKey(request.ApprovalId))
        {
            throw new InvalidOperationException("The database guard refuses Approved without a job and evidence.");
        }

        ApprovalRecord approved = pending with { State = ApprovalState.Approved, Version = _database.NextVersion() };
        _database.Approvals[approved.ApprovalId] = approved;
        return new ApproveResult(ApproveOutcome.Approved, _database.WithJob(approved));
    }

    private ApprovalChangeResult Withdraw(Guid approvalId, DateTimeOffset nowUtc)
    {
        if (!_database.Approvals.TryGetValue(approvalId, out ApprovalRecord? approval))
        {
            return new ApprovalChangeResult(ApprovalChangeOutcome.NotFound, null, null);
        }

        if (!IsLive(approval))
        {
            return new ApprovalChangeResult(ApprovalChangeOutcome.NotLive, _database.WithJob(approval), null);
        }

        PublishJobRecord? job = _database.Jobs.Values.FirstOrDefault(candidate => candidate.ApprovalId == approvalId);
        PublishStatus? jobStatus = job?.Status;
        if (job is not null)
        {
            PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, PublishEvent.Cancel);
            if (transition.NewStatus is not { } cancelled)
            {
                return new ApprovalChangeResult(ApprovalChangeOutcome.JobNotCancellable, _database.WithJob(approval), job.Status);
            }

            _database.Faults.Step("withdraw.job");
            _database.Jobs[job.JobId] = job with
            {
                Status = cancelled,
                HoldReason = null,
                NextAttemptAtUtc = null,
                TerminalAtUtc = nowUtc,
                Version = _database.NextVersion(),
            };
            jobStatus = cancelled;
        }

        _database.Faults.Step("withdraw.approval");
        ApprovalRecord withdrawn = approval with
        {
            State = ApprovalState.Withdrawn,
            StateChangedAtUtc = nowUtc,
            Version = _database.NextVersion(),
        };
        _database.Approvals[approvalId] = withdrawn;
        return new ApprovalChangeResult(ApprovalChangeOutcome.Changed, _database.WithJob(withdrawn), jobStatus);
    }

    private ApprovalChangeResult Invalidate(Guid approvalId, InvalidationTrigger trigger, DateTimeOffset nowUtc)
    {
        if (!_database.Approvals.TryGetValue(approvalId, out ApprovalRecord? approval))
        {
            return new ApprovalChangeResult(ApprovalChangeOutcome.NotFound, null, null);
        }

        if (!IsLive(approval))
        {
            return new ApprovalChangeResult(ApprovalChangeOutcome.NotLive, _database.WithJob(approval), null);
        }

        PublishJobRecord? job = _database.Jobs.Values.FirstOrDefault(candidate => candidate.ApprovalId == approvalId);
        PublishStatus? jobStatus = job?.Status;
        if (job is { Status: PublishStatus.Scheduled })
        {
            PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, PublishEvent.Hold);
            if (transition.NewStatus is { } held)
            {
                _database.Faults.Step("invalidate.job");
                _database.Jobs[job.JobId] = job with
                {
                    Status = held,
                    HoldReason = HoldReason.ApprovalInvalidated,
                    NextAttemptAtUtc = null,
                    Version = _database.NextVersion(),
                };
                jobStatus = held;
            }
        }

        _database.Faults.Step("invalidate.approval");
        ApprovalRecord invalidated = approval with
        {
            State = ApprovalState.Invalidated,
            InvalidatedTrigger = trigger,
            StateChangedAtUtc = nowUtc,
            Version = _database.NextVersion(),
        };
        _database.Approvals[approvalId] = invalidated;
        return new ApprovalChangeResult(ApprovalChangeOutcome.Changed, _database.WithJob(invalidated), jobStatus);
    }

    private ApprovalRecord? FindLive(Guid draftId, PublishingPlatform platform) =>
        _database.Approvals.Values.FirstOrDefault(approval =>
            approval.DraftId == draftId && approval.Platform == platform && IsLive(approval));

    private static bool IsLive(ApprovalRecord approval) => approval.State is ApprovalState.Pending or ApprovalState.Approved;
}
