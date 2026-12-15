using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// The SQL Server implementation of <see cref="IPublishingApprovalStore"/>. <see cref="ApproveAsync"/> is the D3 sequence in
/// ONE transaction: lock the prepared image row (<c>UPDLOCK</c>, which serialises it with the purge), insert the Pending
/// approval, the job and the evidence row, then move the approval to Approved (the trigger refuses that move without a job and
/// evidence). A failure at any step rolls everything back. Withdraw and invalidate change the approval and its job together.
/// </summary>
/// <remarks>
/// A foreign key violation on <c>DraftId</c> means the draft does not exist. The port has no outcome for it, so it is
/// an invariant violation raised as <see cref="InvalidOperationException"/> (the caller approves only an existing draft).
/// </remarks>
public sealed class EfPublishingApprovalStore : IPublishingApprovalStore
{
    private const string LiveApprovalIndex = "UX_PublishApprovals_Live";

    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;

    /// <summary>Initializes the store.</summary>
    /// <param name="factory">Creates one context per operation.</param>
    public EfPublishingApprovalStore(IDbContextFactory<PenguinPlankDbContext> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <inheritdoc />
    public Task<ApproveResult> ApproveAsync(NewApproval approval, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => ApproveInTransactionAsync(db, approval, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApprovalChangeResult> WithdrawAsync(Guid approvalId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        PublishingStoreSupport.RunAsync(_factory, (db, token) => ChangeAsync(db, approvalId, nowUtc, null, token), cancellationToken);

    /// <inheritdoc />
    public Task<ApprovalChangeResult> InvalidateAsync(Guid approvalId, InvalidationTrigger trigger, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        PublishingStoreSupport.RunAsync(_factory, (db, token) => ChangeAsync(db, approvalId, nowUtc, trigger, token), cancellationToken);

    /// <inheritdoc />
    public async Task<ApprovalRecord?> GetAsync(Guid approvalId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        StoredPublishApproval? row = await db.Set<StoredPublishApproval>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == approvalId, cancellationToken).ConfigureAwait(false);
        return row is null ? null : PublishingRowMapper.ToRecord(row, await JobIdAsync(db, row.Id, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<ApprovalRecord?> GetLiveAsync(Guid draftId, PublishingPlatform platform, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        StoredPublishApproval? row = await db.Set<StoredPublishApproval>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.DraftId == draftId && item.Platform == platform && (item.State == ApprovalState.Pending || item.State == ApprovalState.Approved),
                cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : PublishingRowMapper.ToRecord(row, await JobIdAsync(db, row.Id, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ApprovalRecord>> ListByDraftAsync(Guid draftId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        List<StoredPublishApproval> rows = await db.Set<StoredPublishApproval>()
            .AsNoTracking()
            .Where(item => item.DraftId == draftId)
            .OrderByDescending(item => item.CreatedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var result = new List<ApprovalRecord>(rows.Count);
        foreach (StoredPublishApproval row in rows)
        {
            result.Add(PublishingRowMapper.ToRecord(row, await JobIdAsync(db, row.Id, cancellationToken).ConfigureAwait(false)));
        }

        return result;
    }

    private static async Task<TransactionOutcome<ApproveResult>> ApproveInTransactionAsync(PenguinPlankDbContext db, NewApproval request, CancellationToken cancellationToken)
    {
        PublishingPlatform platform = request.Snapshot.Content.Platform;
        PreparedImageRef imageRef = request.Snapshot.Content.PreparedImage;

        // Step 1: the image row lock, first, so the approval serialises with a purge of the same image (schema review C7).
        StoredPreparedImage? image = await db.Set<StoredPreparedImage>()
            .FromSql($"SELECT * FROM [PreparedImages] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {imageRef.Id}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        bool duplicate = await db.Set<StoredPublishApproval>().AnyAsync(item => item.Id == request.ApprovalId, cancellationToken).ConfigureAwait(false)
            || await db.Set<StoredPublishJob>().AnyAsync(item => item.Id == request.JobId, cancellationToken).ConfigureAwait(false)
            || await db.Set<StoredPublishEvidence>().AnyAsync(item => item.ApprovalId == request.ApprovalId, cancellationToken).ConfigureAwait(false);
        if (duplicate)
        {
            return TransactionOutcome<ApproveResult>.RolledBack(new ApproveResult(ApproveOutcome.DuplicateId, null));
        }

        if (await LiveApprovalExistsAsync(db, request.DraftId, platform, cancellationToken).ConfigureAwait(false))
        {
            return TransactionOutcome<ApproveResult>.RolledBack(new ApproveResult(ApproveOutcome.LiveApprovalExists, null));
        }

        if (image is null || image.PurgedAtUtc.HasValue || !string.Equals(image.Sha256, imageRef.Sha256, StringComparison.Ordinal))
        {
            return TransactionOutcome<ApproveResult>.RolledBack(new ApproveResult(ApproveOutcome.PreparedImageUnavailable, null));
        }

        // The evidence outlives the image (Requirement 12.15), so its facts come from the stored row; a caller that supplies
        // different facts has a bug and is refused instead of recorded.
        PublishEvidenceSeed seed = request.Evidence;
        if (seed.ImageWidth != image.Width
            || seed.ImageHeight != image.Height
            || seed.ImageSizeBytes != image.SizeBytes
            || !string.Equals(seed.MimeType, image.MimeType, StringComparison.OrdinalIgnoreCase))
        {
            return TransactionOutcome<ApproveResult>.RolledBack(new ApproveResult(ApproveOutcome.EvidenceMismatch, null));
        }

        // Steps 2 to 4: Pending approval, job and evidence in one SaveChanges (EF orders the inserts by foreign key).
        StoredPublishApproval pending = PublishingRowMapper.ToRow(request);
        db.Add(pending);
        db.Add(new StoredPublishJob
        {
            Id = request.JobId,
            CreatedAtUtc = request.CreatedAtUtc,
            UpdatedAtUtc = request.CreatedAtUtc,
            ApprovalId = request.ApprovalId,
            Status = request.InitialJobStatus,
            HoldReason = request.InitialHoldReason,
            FencingToken = 0,
        });
        db.Add(new StoredPublishEvidence
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = request.CreatedAtUtc,
            UpdatedAtUtc = request.CreatedAtUtc,
            ApprovalId = request.ApprovalId,
            ImageSha256 = image.Sha256,
            ImageWidth = image.Width,
            ImageHeight = image.Height,
            ImageSizeBytes = image.SizeBytes,
            ImageMimeType = image.MimeType,
            ApprovedContentHash = request.Snapshot.ContentHash,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsUniqueViolation(exception, LiveApprovalIndex))
        {
            return TransactionOutcome<ApproveResult>.RolledBack(new ApproveResult(ApproveOutcome.LiveApprovalExists, null));
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsUniqueViolation(exception))
        {
            return TransactionOutcome<ApproveResult>.RolledBack(new ApproveResult(ApproveOutcome.DuplicateId, null));
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsForeignKeyViolation(exception, "FK_PublishApprovals_SocialDrafts_DraftId"))
        {
            throw new InvalidOperationException("The approval's draft does not exist.", exception);
        }

        // Step 5: Pending to Approved. The trigger checks that the job and the evidence row exist.
        Guid approvalId = request.ApprovalId;
        DateTimeOffset approvedAt = request.Snapshot.ApprovedAtUtc;
        DateTimeOffset createdAt = request.CreatedAtUtc;
        int rows = await db.Set<StoredPublishApproval>()
            .Where(item => item.Id == approvalId && item.State == ApprovalState.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.State, ApprovalState.Approved)
                    .SetProperty(item => item.ApprovedAtUtc, (DateTimeOffset?)approvedAt)
                    .SetProperty(item => item.StateChangedAtUtc, createdAt)
                    .SetProperty(item => item.UpdatedAtUtc, createdAt),
                cancellationToken)
            .ConfigureAwait(false);
        if (rows != 1)
        {
            throw new InvalidOperationException("The approval row could not be moved to Approved.");
        }

        StoredPublishApproval approved = await db.Set<StoredPublishApproval>().AsNoTracking().SingleAsync(item => item.Id == approvalId, cancellationToken).ConfigureAwait(false);
        return TransactionOutcome<ApproveResult>.Committed(new ApproveResult(ApproveOutcome.Approved, PublishingRowMapper.ToRecord(approved, request.JobId)));
    }

    private static async Task<TransactionOutcome<ApprovalChangeResult>> ChangeAsync(
        PenguinPlankDbContext db,
        Guid approvalId,
        DateTimeOffset nowUtc,
        InvalidationTrigger? trigger,
        CancellationToken cancellationToken)
    {
        bool withdraw = trigger is null;

        // Lock order: approval row, then its job row.
        StoredPublishApproval? approval = await db.Set<StoredPublishApproval>()
            .FromSql($"SELECT * FROM [PublishApprovals] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {approvalId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (approval is null)
        {
            return TransactionOutcome<ApprovalChangeResult>.RolledBack(new ApprovalChangeResult(ApprovalChangeOutcome.NotFound, null, null));
        }

        StoredPublishJob? job = await db.Set<StoredPublishJob>()
            .FromSql($"SELECT * FROM [PublishJobs] WITH (UPDLOCK, ROWLOCK) WHERE [ApprovalId] = {approvalId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        Guid? jobId = job?.Id;
        if (approval.State is not (ApprovalState.Pending or ApprovalState.Approved))
        {
            return TransactionOutcome<ApprovalChangeResult>.RolledBack(new ApprovalChangeResult(ApprovalChangeOutcome.NotLive, PublishingRowMapper.ToRecord(approval, jobId), null));
        }

        PublishStatus? jobStatus = job?.Status;
        if (withdraw && job is not null)
        {
            PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, PublishEvent.Cancel);
            if (transition.NewStatus is not { } cancelled)
            {
                return TransactionOutcome<ApprovalChangeResult>.RolledBack(new ApprovalChangeResult(ApprovalChangeOutcome.JobNotCancellable, PublishingRowMapper.ToRecord(approval, jobId), job.Status));
            }

            byte[] version = job.RowVersion;
            Guid lockedJobId = job.Id;
            int jobRows = await db.Set<StoredPublishJob>()
                .Where(item => item.Id == lockedJobId && item.RowVersion == version)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(item => item.Status, cancelled)
                        .SetProperty(item => item.HoldReason, (HoldReason?)null)
                        .SetProperty(item => item.NextAttemptAtUtc, (DateTimeOffset?)null)
                        .SetProperty(item => item.TerminalAtUtc, (DateTimeOffset?)nowUtc)
                        .SetProperty(item => item.UpdatedAtUtc, nowUtc),
                    cancellationToken)
                .ConfigureAwait(false);
            if (jobRows != 1)
            {
                throw new InvalidOperationException("The job row changed while it was locked.");
            }

            jobStatus = cancelled;
        }
        else if (!withdraw && job is { Status: PublishStatus.Scheduled })
        {
            PublishTransitionResult transition = PublishStatusMachine.Apply(job.Status, PublishEvent.Hold);
            if (transition.NewStatus is { } held)
            {
                byte[] version = job.RowVersion;
                Guid lockedJobId = job.Id;
                int jobRows = await db.Set<StoredPublishJob>()
                    .Where(item => item.Id == lockedJobId && item.RowVersion == version)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(item => item.Status, held)
                            .SetProperty(item => item.HoldReason, (HoldReason?)HoldReason.ApprovalInvalidated)
                            .SetProperty(item => item.NextAttemptAtUtc, (DateTimeOffset?)null)
                            .SetProperty(item => item.UpdatedAtUtc, nowUtc),
                        cancellationToken)
                    .ConfigureAwait(false);
                if (jobRows != 1)
                {
                    throw new InvalidOperationException("The job row changed while it was locked.");
                }

                jobStatus = held;
            }
        }

        byte[] approvalVersion = approval.RowVersion;
        int approvalRows = await db.Set<StoredPublishApproval>()
            .Where(item => item.Id == approvalId && item.RowVersion == approvalVersion)
            .ExecuteUpdateAsync(
                setters =>
                {
                    setters
                        .SetProperty(item => item.State, withdraw ? ApprovalState.Withdrawn : ApprovalState.Invalidated)
                        .SetProperty(item => item.StateChangedAtUtc, nowUtc)
                        .SetProperty(item => item.UpdatedAtUtc, nowUtc);
                    if (trigger is { } invalidation)
                    {
                        setters.SetProperty(item => item.InvalidatedTrigger, (InvalidationTrigger?)invalidation);
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
        if (approvalRows != 1)
        {
            throw new InvalidOperationException("The approval row changed while it was locked.");
        }

        StoredPublishApproval changed = await db.Set<StoredPublishApproval>().AsNoTracking().SingleAsync(item => item.Id == approvalId, cancellationToken).ConfigureAwait(false);
        return TransactionOutcome<ApprovalChangeResult>.Committed(new ApprovalChangeResult(ApprovalChangeOutcome.Changed, PublishingRowMapper.ToRecord(changed, jobId), jobStatus));
    }

    private static Task<bool> LiveApprovalExistsAsync(PenguinPlankDbContext db, Guid draftId, PublishingPlatform platform, CancellationToken cancellationToken) =>
        db.Set<StoredPublishApproval>().AnyAsync(
            item => item.DraftId == draftId && item.Platform == platform && (item.State == ApprovalState.Pending || item.State == ApprovalState.Approved),
            cancellationToken);

    private static Task<Guid?> JobIdAsync(PenguinPlankDbContext db, Guid approvalId, CancellationToken cancellationToken) =>
        db.Set<StoredPublishJob>().Where(job => job.ApprovalId == approvalId).Select(job => (Guid?)job.Id).SingleOrDefaultAsync(cancellationToken);
}
