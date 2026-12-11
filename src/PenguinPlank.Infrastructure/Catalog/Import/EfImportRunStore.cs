using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// The EF Core implementation of <see cref="IImportRunStore"/>. <see cref="AddAsync"/> adds the run to the
/// tracked context and does not save; the apply transaction owner calls <c>SaveChanges</c>, so the run commits
/// or rolls back with the rest of the apply. The unique indexes on preview and idempotency key enforce a single
/// run per preview.
/// </summary>
public sealed class EfImportRunStore : IImportRunStore
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the store over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfImportRunStore(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public Task AddAsync(NewImportRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        cancellationToken.ThrowIfCancellationRequested();

        _dbContext.ImportRuns.Add(new ImportRun
        {
            Id = run.RunId,
            PreviewId = run.PreviewId,
            ConnectionId = run.ConnectionId,
            AppliedByUserId = run.AppliedByUserId,
            PreviewCreatedByUserId = run.PreviewCreatedByUserId,
            FileName = run.FileName,
            FileSha256 = run.FileSha256,
            IdempotencyKey = run.IdempotencyKey,
            ProductsCreated = run.ProductsCreated,
            VariantsCreated = run.VariantsCreated,
            ProductsUpdated = run.ProductsUpdated,
            VariantsUpdated = run.VariantsUpdated,
            RowsUnchanged = run.RowsUnchanged,
            RowsNotSelected = run.RowsNotSelected,
            MappingsCreated = run.MappingsCreated,
            ExternalRefsCreated = run.ExternalRefsCreated,
            AppliedAtUtc = run.AppliedAtUtc,
            CreatedAtUtc = run.AppliedAtUtc,
            UpdatedAtUtc = run.AppliedAtUtc,
        });

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ImportRunRecord?> GetAsync(Guid runId, CancellationToken cancellationToken)
    {
        return QueryRuns(run => run.Id == runId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<ImportRunRecord?> FindByPreviewAsync(Guid previewId, CancellationToken cancellationToken)
    {
        return QueryRuns(run => run.PreviewId == previewId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<ImportRunRecord?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        return QueryRuns(run => run.IdempotencyKey == idempotencyKey)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<DateTimeOffset?> FindLastAppliedAsync(
        Guid connectionId,
        string fileSha256,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileSha256);

        return await _dbContext.ImportRuns
            .AsNoTracking()
            .Where(run => run.ConnectionId == connectionId && run.FileSha256 == fileSha256)
            .Select(run => (DateTimeOffset?)run.AppliedAtUtc)
            .OrderByDescending(appliedAtUtc => appliedAtUtc)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    // The filter is applied to the entity before the projection: EF Core cannot translate a Where over the constructor
    // projection into ImportRunRecord.
    private IQueryable<ImportRunRecord> QueryRuns(Expression<Func<ImportRun, bool>> filter)
    {
        return _dbContext.ImportRuns
            .AsNoTracking()
            .Where(filter)
            .Select(run => new ImportRunRecord(
                run.Id,
                run.PreviewId,
                run.ConnectionId,
                run.AppliedByUserId,
                run.PreviewCreatedByUserId,
                run.FileName,
                run.FileSha256,
                run.IdempotencyKey,
                run.ProductsCreated,
                run.VariantsCreated,
                run.ProductsUpdated,
                run.VariantsUpdated,
                run.RowsUnchanged,
                run.RowsNotSelected,
                run.MappingsCreated,
                run.ExternalRefsCreated,
                run.AppliedAtUtc));
    }
}
