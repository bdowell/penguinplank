using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Integrations;

/// <summary>
/// The EF Core implementation of <see cref="IEntityMappingReader"/>: a read-only, parameterized,
/// paged list of mappings with optional exact filters, ordered by the unique
/// (platform, account, external id) triple so paging is stable.
/// </summary>
public sealed class EfEntityMappingReader : IEntityMappingReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    public EfEntityMappingReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<Page<EntityMappingRecord>> ListAsync(EntityMappingQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        PageRequest page = query.Page.Normalize();
        IQueryable<EntityMapping> filtered = _dbContext.EntityMappings.AsNoTracking();

        if (query.ConnectionId is Guid connectionId)
        {
            filtered = filtered.Where(mapping => mapping.ConnectionId == connectionId);
        }

        if (!string.IsNullOrWhiteSpace(query.Platform))
        {
            string platform = query.Platform;
            filtered = filtered.Where(mapping => mapping.Platform == platform);
        }

        if (!string.IsNullOrWhiteSpace(query.Account))
        {
            string account = query.Account;
            filtered = filtered.Where(mapping => mapping.Account == account);
        }

        if (!string.IsNullOrWhiteSpace(query.OwnerType))
        {
            string ownerType = query.OwnerType;
            filtered = filtered.Where(mapping => mapping.OwnerType == ownerType);
        }

        if (!string.IsNullOrWhiteSpace(query.ExternalId))
        {
            string externalId = query.ExternalId;
            filtered = filtered.Where(mapping => mapping.ExternalId == externalId);
        }

        long totalCount = await filtered.LongCountAsync(cancellationToken).ConfigureAwait(false);

        List<EntityMappingRecord> items = await filtered
            .OrderBy(mapping => mapping.Platform)
            .ThenBy(mapping => mapping.Account)
            .ThenBy(mapping => mapping.ExternalId)
            .Skip(page.Skip)
            .Take(page.Take)
            .Select(mapping => new EntityMappingRecord(
                mapping.Id,
                mapping.ConnectionId,
                mapping.Platform,
                mapping.Account,
                mapping.ExternalId,
                mapping.OwnerType,
                mapping.InternalId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return Page.Create(items, totalCount, page);
    }
}
