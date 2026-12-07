using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Costing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Costing;

/// <summary>Reads wood type prices by name with one parameterized, no-tracking query.</summary>
public sealed class EfWoodPriceReader : IWoodPriceReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader.</summary>
    /// <param name="dbContext">The scoped context.</param>
    public EfWoodPriceReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, decimal?>> GetPricesAsync(IReadOnlyCollection<string> woodNames, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(woodNames);
        string[] names = [.. woodNames.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
        var prices = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);
        if (names.Length == 0)
        {
            return prices;
        }

        var rows = await _dbContext.WoodSpecies.AsNoTracking()
            .Where(species => names.Contains(species.Name))
            .Select(species => new { species.Name, species.PricePerBoardFoot })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var row in rows)
        {
            prices.TryAdd(row.Name.Trim(), row.PricePerBoardFoot);
        }

        return prices;
    }
}
