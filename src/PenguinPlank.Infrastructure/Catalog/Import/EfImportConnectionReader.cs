using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// The EF Core implementation of <see cref="IImportConnectionReader"/>. It projects only the platform and
/// account without tracking, so the import has no path to mutate a connection (requirement 11.5).
/// </summary>
public sealed class EfImportConnectionReader : IImportConnectionReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfImportConnectionReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public Task<ImportConnection?> GetAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        return _dbContext.IntegrationConnections
            .AsNoTracking()
            .Where(connection => connection.Id == connectionId)
            .Select(connection => new ImportConnection(connection.Id, connection.Platform, connection.Account))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
