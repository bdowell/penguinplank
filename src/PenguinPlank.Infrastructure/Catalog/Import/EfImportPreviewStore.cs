using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// The EF Core implementation of <see cref="IImportPreviewStore"/> over the <see cref="PenguinPlankDbContext"/>.
/// It stores the preview header and its two compressed blobs (see <see cref="ImportPreviewBlobFormat"/>).
/// </summary>
/// <remarks>
/// <para>
/// The adapter makes no business decision. Expiry on read is the use cases' job; the store only guards the
/// state transitions that must be atomic: the claim for apply, the decisions save under the row version, and
/// the blob deletion. It never returns an EF entity, <c>DbContext</c>, or <c>IQueryable</c>, and it is
/// registered scoped because it captures the scoped context.
/// </para>
/// <para>
/// <see cref="TryClaimForApplyAsync"/> and <see cref="MarkAppliedAsync"/> run inside the apply transaction owned
/// by <c>ITransactionRunner</c>, so the status change and the blob deletion commit or roll back together.
/// </para>
/// </remarks>
public sealed class EfImportPreviewStore : IImportPreviewStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IConcurrentUpdateExecutor _concurrentUpdateExecutor;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the store over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="concurrentUpdateExecutor">The optimistic-concurrency executor honoring <c>If-Match</c>.</param>
    /// <param name="timeProvider">The clock that stamps header updates.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public EfImportPreviewStore(
        PenguinPlankDbContext dbContext,
        IConcurrentUpdateExecutor concurrentUpdateExecutor,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(concurrentUpdateExecutor);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _concurrentUpdateExecutor = concurrentUpdateExecutor;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<Guid> SaveAsync(NewImportPreview preview, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preview);

        var header = new ImportPreview
        {
            Id = preview.PreviewId,
            ConnectionId = preview.ConnectionId,
            Platform = preview.Platform,
            Account = preview.Account,
            CreatedByUserId = preview.CreatedByUserId,
            FileName = preview.FileName,
            FileSha256 = preview.FileSha256,
            FileSizeBytes = preview.FileSizeBytes,
            RecordCount = preview.RecordCount,
            ColumnCount = preview.ColumnCount,
            UnitOfMeasure = preview.UnitOfMeasure,
            DecisionsJson = ImportPreviewBlobFormat.WriteDecisions(preview.Decisions),
            OutcomeCountsJson = ImportPreviewBlobFormat.WriteOutcomeCounts(preview.Plan.OutcomeCounts),
            Status = ImportPreviewStatus.Active,
            ExpiresAtUtc = preview.ExpiresAtUtc,
            CreatedAtUtc = preview.CreatedAtUtc,
            UpdatedAtUtc = preview.CreatedAtUtc,
        };

        var content = new ImportPreviewContent
        {
            PreviewId = preview.PreviewId,
            RecordsBlob = ImportPreviewBlobFormat.WriteContent(preview.Content),
            PlanBlob = ImportPreviewBlobFormat.WritePlan(preview.Plan),
            FormatVersion = ImportPreviewBlobFormat.CurrentFormatVersion,
        };

        _dbContext.ImportPreviews.Add(header);
        _dbContext.ImportPreviewContents.Add(content);

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return preview.PreviewId;
    }

    /// <inheritdoc />
    public async Task<StoredImportPreview?> GetAsync(Guid previewId, CancellationToken cancellationToken)
    {
        ImportPreview? header = await _dbContext.ImportPreviews
            .AsNoTracking()
            .SingleOrDefaultAsync(preview => preview.Id == previewId, cancellationToken)
            .ConfigureAwait(false);

        return header is null ? null : ToStored(header);
    }

    /// <inheritdoc />
    public async Task<ImportContent?> GetContentAsync(Guid previewId, CancellationToken cancellationToken)
    {
        var stored = await _dbContext.ImportPreviewContents
            .AsNoTracking()
            .Where(content => content.PreviewId == previewId)
            .Select(content => new { content.RecordsBlob, content.FormatVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return stored is null
            ? null
            : ImportPreviewBlobFormat.ReadContent(stored.RecordsBlob, stored.FormatVersion);
    }

    /// <inheritdoc />
    public async Task<ImportPlan?> GetPlanAsync(Guid previewId, CancellationToken cancellationToken)
    {
        var stored = await _dbContext.ImportPreviewContents
            .AsNoTracking()
            .Where(content => content.PreviewId == previewId)
            .Select(content => new { content.PlanBlob, content.FormatVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return stored is null
            ? null
            : ImportPreviewBlobFormat.ReadPlan(stored.PlanBlob, stored.FormatVersion);
    }

    /// <inheritdoc />
    public async Task<Result> SaveDecisionsAsync(
        Guid previewId,
        string expectedVersion,
        ImportDecisions decisions,
        ImportPlan plan,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(plan);

        if (!ETag.TryParse(expectedVersion, out byte[] expectedRowVersion))
        {
            return Result.Failure(
                ErrorCode.StaleVersion,
                "The preview concurrency token is missing or malformed; refresh and retry.");
        }

        ImportPreview? header = await _dbContext.ImportPreviews
            .SingleOrDefaultAsync(preview => preview.Id == previewId, cancellationToken)
            .ConfigureAwait(false);

        ImportPreviewContent? content = header is null
            ? null
            : await _dbContext.ImportPreviewContents
                .SingleOrDefaultAsync(row => row.PreviewId == previewId, cancellationToken)
                .ConfigureAwait(false);

        if (header is null || content is null || header.Status != ImportPreviewStatus.Active)
        {
            return Result.Failure(
                ErrorCode.ImportPreviewNotFound,
                "The import preview was not found or is no longer active.");
        }

        header.DecisionsJson = ImportPreviewBlobFormat.WriteDecisions(decisions);
        header.OutcomeCountsJson = ImportPreviewBlobFormat.WriteOutcomeCounts(plan.OutcomeCounts);
        header.UpdatedAtUtc = _timeProvider.GetUtcNow();
        content.PlanBlob = ImportPreviewBlobFormat.WritePlan(plan);

        // Force the header UPDATE so the row-version check runs even when the decisions are unchanged.
        _dbContext.Entry(header).Property(preview => preview.UpdatedAtUtc).IsModified = true;

        return await _concurrentUpdateExecutor
            .ExecuteAsync(header, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> TryClaimForApplyAsync(Guid previewId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        int claimed = await _dbContext.ImportPreviews
            .Where(preview => preview.Id == previewId
                && preview.Status == ImportPreviewStatus.Active
                && preview.ExpiresAtUtc > nowUtc)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(preview => preview.Status, ImportPreviewStatus.Applying)
                    .SetProperty(preview => preview.UpdatedAtUtc, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);

        return claimed == 1;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The run row references the preview, so the header needs no run column; <paramref name="runId"/> is
    /// validated only. Throws <see cref="InvalidOperationException"/> when the preview was not claimed first.
    /// </remarks>
    public async Task MarkAppliedAsync(Guid previewId, Guid runId, CancellationToken cancellationToken)
    {
        if (runId == Guid.Empty)
        {
            throw new ArgumentException("The import run identifier is required.", nameof(runId));
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();

        int updated = await _dbContext.ImportPreviews
            .Where(preview => preview.Id == previewId && preview.Status == ImportPreviewStatus.Applying)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(preview => preview.Status, ImportPreviewStatus.Applied)
                    .SetProperty(preview => preview.UpdatedAtUtc, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);

        if (updated != 1)
        {
            throw new InvalidOperationException("The import preview must be claimed for apply before it is marked applied.");
        }

        await _dbContext.ImportPreviewContents
            .Where(content => content.PreviewId == previewId)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> PurgeExpiredAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        List<Guid> expiredIds = await _dbContext.ImportPreviews
            .AsNoTracking()
            .Where(preview => (preview.Status == ImportPreviewStatus.Active || preview.Status == ImportPreviewStatus.Applying)
                && preview.ExpiresAtUtc <= nowUtc)
            .OrderBy(preview => preview.ExpiresAtUtc)
            .Select(preview => preview.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (expiredIds.Count == 0)
        {
            return 0;
        }

        // Blobs go first. A crash between the two statements leaves the header still due, so the next call finishes it.
        await _dbContext.ImportPreviewContents
            .Where(content => expiredIds.Contains(content.PreviewId))
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        return await _dbContext.ImportPreviews
            .Where(preview => expiredIds.Contains(preview.Id)
                && (preview.Status == ImportPreviewStatus.Active || preview.Status == ImportPreviewStatus.Applying))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(preview => preview.Status, ImportPreviewStatus.Expired)
                    .SetProperty(preview => preview.UpdatedAtUtc, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static StoredImportPreview ToStored(ImportPreview header) => new(
        header.Id,
        header.ConnectionId,
        header.Platform,
        header.Account,
        header.CreatedByUserId,
        header.FileName,
        header.FileSha256,
        header.FileSizeBytes,
        header.RecordCount,
        header.ColumnCount,
        header.UnitOfMeasure,
        ImportPreviewBlobFormat.ReadDecisions(header.DecisionsJson),
        ImportPreviewBlobFormat.ReadOutcomeCounts(header.OutcomeCountsJson),
        header.Status,
        header.CreatedAtUtc,
        header.ExpiresAtUtc,
        ETag.Encode(header.RowVersion));
}
