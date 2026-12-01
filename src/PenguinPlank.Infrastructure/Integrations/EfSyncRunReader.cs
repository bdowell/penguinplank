using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Integrations;

/// <summary>
/// The EF Core implementation of <see cref="ISyncRunReader"/>: a read-only, parameterized, paged
/// list of sync runs ordered newest first with the run id as a stable tie-break.
/// </summary>
public sealed class EfSyncRunReader : ISyncRunReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    public EfSyncRunReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<Page<SyncRunView>> ListAsync(SyncRunQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        PageRequest page = query.Page.Normalize();
        IQueryable<SyncRun> filtered = _dbContext.SyncRuns.AsNoTracking();

        if (query.ConnectionId is Guid connectionId)
        {
            filtered = filtered.Where(run => run.ConnectionId == connectionId);
        }

        long totalCount = await filtered.LongCountAsync(cancellationToken).ConfigureAwait(false);

        List<SyncRunView> items = await filtered
            .OrderByDescending(run => run.StartedAtUtc)
            .ThenBy(run => run.Id)
            .Skip(page.Skip)
            .Take(page.Take)
            .Select(run => new SyncRunView(
                run.Id,
                run.ConnectionId,
                run.Resource,
                run.ProcessedCount,
                run.FailedCount,
                run.StartedAtUtc,
                run.CompletedAtUtc,
                run.LastSuccessAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return Page.Create(items, totalCount, page);
    }
}
