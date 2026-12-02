using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// Finds the Workshop Location whose stock is Available_Stock for allocations (requirement 7.2).
/// </summary>
/// <remarks>
/// The seeded Workshop Location is the canonical one. Only when it is missing or archived does the resolver fall back
/// to the oldest active Location of type Workshop, so the choice stays stable if another Workshop-typed Location is
/// ever added.
/// </remarks>
internal static class WorkshopLocationResolver
{
    /// <summary>Gets the identifier of the active Workshop Location.</summary>
    /// <param name="dbContext">The context to read with.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Location identifier, or <see langword="null"/> when no active Workshop Location exists.</returns>
    public static async Task<Guid?> GetAsync(PenguinPlankDbContext dbContext, CancellationToken cancellationToken)
    {
        Guid canonicalId = PhaseBReferenceData.WorkshopLocationId;

        return await dbContext.Locations
            .AsNoTracking()
            .Where(location => location.Type == LocationType.Workshop && location.ActiveFlag)
            .OrderByDescending(location => location.Id == canonicalId)
            .ThenBy(location => location.CreatedAtUtc)
            .ThenBy(location => location.Id)
            .Select(location => (Guid?)location.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
