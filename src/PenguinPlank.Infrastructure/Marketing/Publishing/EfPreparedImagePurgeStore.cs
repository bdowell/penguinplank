using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// The SQL Server implementation of <see cref="IPreparedImagePurgeStore"/>. <see cref="TryPurgeAsync"/> runs one transaction:
/// it takes an exclusive row lock on the image (<c>XLOCK, ROWLOCK</c>), re-reads EVERY reference (approvals, their jobs
/// including Failed and PublishingOutcomeUnknown, unrevoked delivery links) inside that transaction, evaluates
/// <see cref="PreparedImagePurgePolicy"/>, runs the byte-delete callback while the lock is held, sets <c>PurgedAtUtc</c> once and
/// commits. A reference creator (<c>ApproveAsync</c>, link issue) takes <c>UPDLOCK</c> on the same row first, so it waits for
/// the purge and then sees the image purged.
/// </summary>
/// <remarks>
/// Failure semantics. A callback exception rolls back and propagates. A failed callback result rolls back
/// (<see cref="PurgeOutcome.DeleteFailed"/>). If the byte delete succeeded and the commit then fails, the record stays unpurged
/// while its bytes are gone: readers treat "unpurged record, missing bytes" as unavailable (fail closed) and
/// <see cref="MarkPurgedAsync"/> with <see cref="PurgeMarkMode.BytesConfirmedMissing"/> is the authoritative recovery. That mode
/// marks the record purged even when a reference was created after the failed commit (the bytes cannot come back, so the
/// reference protects nothing) and appends a system audit entry in the same transaction; the policy-checked mode would return
/// <see cref="PurgeOutcome.Retained"/> there. The transaction is held across the callback on purpose, so the callback must be a
/// bounded, cancellable local file delete (B4), never a network call: every reader of that image row queues behind it.
/// </remarks>
public sealed class EfPreparedImagePurgeStore : IPreparedImagePurgeStore
{
    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;

    /// <summary>Initializes the store.</summary>
    /// <param name="factory">Creates one context per operation.</param>
    public EfPreparedImagePurgeStore(IDbContextFactory<PenguinPlankDbContext> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListCandidatesAsync(int limit, Guid? afterImageId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        IQueryable<StoredPreparedImage> unpurged = db.Set<StoredPreparedImage>().AsNoTracking().Where(image => image.PurgedAtUtc == null);
        if (afterImageId is { } cursorId)
        {
            // Keyset cursor on (CreatedAtUtc, Id). Rows are never deleted, so the cursor image still exists even once purged.
            DateTimeOffset? cursorCreatedAt = await db.Set<StoredPreparedImage>()
                .AsNoTracking()
                .Where(image => image.Id == cursorId)
                .Select(image => (DateTimeOffset?)image.CreatedAtUtc)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (cursorCreatedAt is not { } createdAt)
            {
                return [];
            }

            unpurged = db.Set<StoredPreparedImage>()
                .FromSql($"SELECT * FROM [PreparedImages] WHERE [PurgedAtUtc] IS NULL AND ([CreatedAtUtc] > {createdAt} OR ([CreatedAtUtc] = {createdAt} AND [Id] > {cursorId}))")
                .AsNoTracking();
        }

        return await unpurged
            .OrderBy(image => image.CreatedAtUtc)
            .ThenBy(image => image.Id)
            .Take(limit)
            .Select(image => image.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PurgeInput?> LoadPurgeInputAsync(Guid imageId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        StoredPreparedImage? image = await db.Set<StoredPreparedImage>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == imageId, cancellationToken).ConfigureAwait(false);
        return image is null ? null : await LoadAsync(db, image, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<PurgeResult> TryPurgeAsync(PurgeRequest request, Func<CancellationToken, Task<Result>> deleteBytesAsync, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(deleteBytesAsync);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => PurgeAsync(db, request, deleteBytesAsync, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<PurgeResult> MarkPurgedAsync(PurgeRequest request, PurgeMarkMode mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        switch (mode)
        {
            case PurgeMarkMode.PolicyChecked:
                return PublishingStoreSupport.RunAsync(_factory, (db, token) => PurgeAsync(db, request, null, token), cancellationToken);
            case PurgeMarkMode.BytesConfirmedMissing:
                if (request.AuditEntryId == Guid.Empty)
                {
                    throw new ArgumentException("The bytes-missing mark needs an audit entry id.", nameof(request));
                }

                return PublishingStoreSupport.RunAsync(_factory, (db, token) => MarkBytesMissingAsync(db, request, token), cancellationToken);
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown purge mark mode.");
        }
    }

    private static async Task<TransactionOutcome<PurgeResult>> MarkBytesMissingAsync(PenguinPlankDbContext db, PurgeRequest request, CancellationToken cancellationToken)
    {
        StoredPreparedImage? image = await LockImageAsync(db, request.ImageId, cancellationToken).ConfigureAwait(false);
        if (image is null)
        {
            return TransactionOutcome<PurgeResult>.RolledBack(new PurgeResult(PurgeOutcome.NotFound, []));
        }

        // The references are read only to record what the mark overrides; they do not decide it (the bytes are gone).
        PurgeInput input = await LoadAsync(db, image, cancellationToken).ConfigureAwait(false);
        PreparedImagePurgeResult decision = PreparedImagePurgePolicy.Evaluate(input.Image, input.References, request.NowUtc, request.Retention);
        if (image.PurgedAtUtc is not null)
        {
            return TransactionOutcome<PurgeResult>.RolledBack(new PurgeResult(PurgeOutcome.Retained, decision.Reasons));
        }

        await SetPurgedAsync(db, request, cancellationToken).ConfigureAwait(false);
        db.Add(PublishingRowMapper.ToRow(request.ToBytesMissingAuditEntry(decision.Reasons)));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return TransactionOutcome<PurgeResult>.Committed(new PurgeResult(PurgeOutcome.Purged, []));
    }

    private static Task<StoredPreparedImage?> LockImageAsync(PenguinPlankDbContext db, Guid imageId, CancellationToken cancellationToken) =>
        db.Set<StoredPreparedImage>()
            .FromSql($"SELECT * FROM [PreparedImages] WITH (XLOCK, ROWLOCK) WHERE [Id] = {imageId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task SetPurgedAsync(PenguinPlankDbContext db, PurgeRequest request, CancellationToken cancellationToken)
    {
        Guid imageId = request.ImageId;
        DateTimeOffset now = request.NowUtc;
        int rows = await db.Set<StoredPreparedImage>()
            .Where(row => row.Id == imageId && row.PurgedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.PurgedAtUtc, (DateTimeOffset?)now).SetProperty(row => row.UpdatedAtUtc, now),
                cancellationToken)
            .ConfigureAwait(false);
        if (rows != 1)
        {
            throw new InvalidOperationException("The prepared image row could not be marked purged while it was locked.");
        }
    }
    private static async Task<TransactionOutcome<PurgeResult>> PurgeAsync(
        PenguinPlankDbContext db,
        PurgeRequest request,
        Func<CancellationToken, Task<Result>>? deleteBytesAsync,
        CancellationToken cancellationToken)
    {
        StoredPreparedImage? image = await LockImageAsync(db, request.ImageId, cancellationToken).ConfigureAwait(false);
        if (image is null)
        {
            return TransactionOutcome<PurgeResult>.RolledBack(new PurgeResult(PurgeOutcome.NotFound, []));
        }

        PurgeInput input = await LoadAsync(db, image, cancellationToken).ConfigureAwait(false);
        PreparedImagePurgeResult decision = PreparedImagePurgePolicy.Evaluate(input.Image, input.References, request.NowUtc, request.Retention);
        if (!decision.IsPurgeable)
        {
            return TransactionOutcome<PurgeResult>.RolledBack(new PurgeResult(PurgeOutcome.Retained, decision.Reasons));
        }

        if (deleteBytesAsync is not null)
        {
            Result deleted = await deleteBytesAsync(cancellationToken).ConfigureAwait(false);
            if (deleted.IsFailure)
            {
                return TransactionOutcome<PurgeResult>.RolledBack(new PurgeResult(PurgeOutcome.DeleteFailed, []));
            }
        }

        await SetPurgedAsync(db, request, cancellationToken).ConfigureAwait(false);
        return TransactionOutcome<PurgeResult>.Committed(new PurgeResult(PurgeOutcome.Purged, []));
    }

    private static async Task<PurgeInput> LoadAsync(PenguinPlankDbContext db, StoredPreparedImage image, CancellationToken cancellationToken)
    {
        Guid imageId = image.Id;
        var references = new List<ImageReference>();
        var approvals = await db.Set<StoredPublishApproval>()
            .AsNoTracking()
            .Where(approval => approval.PreparedImageId == imageId)
            .Select(approval => new
            {
                approval.Id,
                approval.State,
                Job = db.Set<StoredPublishJob>()
                    .Where(job => job.ApprovalId == approval.Id)
                    .Select(job => new { job.Status, job.TerminalAtUtc })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var approval in approvals)
        {
            references.Add(ImageReference.ForApproval(approval.State, approval.Job is not null));
            if (approval.Job is { } job)
            {
                references.Add(ImageReference.ForJob(job.Status, job.TerminalAtUtc));
            }
        }

        // A revoked link can no longer serve the image, so it does not protect it.
        List<DateTimeOffset> expiries = await db.Set<StoredDeliveryLink>()
            .AsNoTracking()
            .Where(link => link.PreparedImageId == imageId && link.RevokedAtUtc == null)
            .Select(link => link.ExpiresAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        references.AddRange(expiries.Select(ImageReference.ForDeliveryLink));
        return new PurgeInput(new PreparedImageFacts(image.Id, image.PurgedAtUtc), references);
    }
}
