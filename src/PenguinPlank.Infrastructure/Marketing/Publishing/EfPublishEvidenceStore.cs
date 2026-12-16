using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// The SQL Server implementation of <see cref="IPublishEvidenceStore"/>: reads only. The evidence row is inserted by the approval
/// transaction and its publication fields are written by <see cref="IPublishJobStore.CompletePublicationAsync"/>.
/// </summary>
public sealed class EfPublishEvidenceStore : IPublishEvidenceStore
{
    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;

    /// <summary>Initializes the store.</summary>
    /// <param name="factory">Creates one context per operation.</param>
    public EfPublishEvidenceStore(IDbContextFactory<PenguinPlankDbContext> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <inheritdoc />
    public async Task<PublishEvidenceRecord?> GetAsync(Guid approvalId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await db.Set<StoredPublishEvidence>()
            .AsNoTracking()
            .Where(evidence => evidence.ApprovalId == approvalId)
            .Join(db.Set<StoredPublishApproval>(), evidence => evidence.ApprovalId, approval => approval.Id, (evidence, approval) => new { Evidence = evidence, approval.Platform })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : PublishingRowMapper.ToRecord(row.Evidence, row.Platform);
    }
}
