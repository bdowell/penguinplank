using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// The SQL Server implementation of <see cref="IPublishAuditLog"/>: insert and read only (the table's trigger refuses any update
/// or delete). A used entry id or an unknown approval or job id is a failure result. A caller that must record an event
/// atomically with a state change uses the composite store operation instead
/// (<see cref="IPublishJobStore.CompletePublicationAsync"/> appends its own entry in its transaction).
/// </summary>
public sealed class EfPublishAuditLog : IPublishAuditLog
{
    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;

    /// <summary>Initializes the log.</summary>
    /// <param name="factory">Creates one context per operation.</param>
    public EfPublishAuditLog(IDbContextFactory<PenguinPlankDbContext> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <inheritdoc />
    public async Task<Result> AppendAsync(PublishAuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Add(PublishingRowMapper.ToRow(entry));
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsUniqueViolation(exception))
        {
            return Result.Failure(ErrorCode.Validation, "The audit entry id already exists.");
        }
        catch (DbUpdateException exception) when (PublishingStoreSupport.IsForeignKeyViolation(exception))
        {
            return Result.Failure(ErrorCode.NotFound, "The approval or job of the audit entry does not exist.");
        }

        return Result.Success();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PublishAuditEntry>> ListForApprovalAsync(Guid approvalId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        List<StoredPublishAuditEntry> rows = await db.Set<StoredPublishAuditEntry>()
            .AsNoTracking()
            .Where(entry => entry.ApprovalId == approvalId)
            .OrderBy(entry => entry.OccurredAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(PublishingRowMapper.ToRecord)];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PublishAuditEntry>> ListForJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        List<StoredPublishAuditEntry> rows = await db.Set<StoredPublishAuditEntry>()
            .AsNoTracking()
            .Where(entry => entry.JobId == jobId)
            .OrderBy(entry => entry.OccurredAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(PublishingRowMapper.ToRecord)];
    }
}
