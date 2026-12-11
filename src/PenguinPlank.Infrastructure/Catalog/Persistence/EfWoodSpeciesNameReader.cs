using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Catalog.Persistence;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Catalog.Persistence;

/// <summary>
/// The EF Core implementation of <see cref="IWoodSpeciesNameReader"/>. It projects only the
/// identifier, name and active flag, so the price column is never read. Registered scoped because
/// it captures the scoped <see cref="PenguinPlankDbContext"/>.
/// </summary>
public sealed class EfWoodSpeciesNameReader : IWoodSpeciesNameReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfWoodSpeciesNameReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WoodSpeciesNameView>> ListAsync(CancellationToken cancellationToken)
    {
        List<WoodSpeciesNameView> rows = await _dbContext.WoodSpecies
            .AsNoTracking()
            .OrderBy(species => species.Name)
            .Select(species => new WoodSpeciesNameView(species.Id, species.Name, !species.ActiveFlag))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.AsReadOnly();
    }
}
