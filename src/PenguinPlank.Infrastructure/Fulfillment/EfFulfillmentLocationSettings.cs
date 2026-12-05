using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Fulfillment;

/// <summary>Stores fulfillment selections on individual versioned location records.</summary>
public sealed class EfFulfillmentLocationSettings(
    PenguinPlankDbContext context, IConcurrentUpdateExecutor concurrency, TimeProvider clock) : IFulfillmentLocationSettings
{
    public async Task<IReadOnlyList<FulfillmentLocationSetting>> ListAsync(CancellationToken cancellationToken)
    {
        List<Location> locations = await context.Locations.AsNoTracking().Where(location => location.ActiveFlag)
            .OrderBy(location => location.Name).ThenBy(location => location.LocationCode)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. locations.Select(location => new FulfillmentLocationSetting(
            location.Id, location.Name, location.LocationCode, location.Type.ToString(), location.FulfillmentEnabled, ETag.Encode(location.RowVersion)))];
    }

    public async Task<Result> SetAsync(Guid id, bool enabled, byte[] version, CancellationToken cancellationToken)
    {
        Location? location = await context.Locations.SingleOrDefaultAsync(item => item.Id == id, cancellationToken).ConfigureAwait(false);
        if (location is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The location does not exist.");
        }

        if (!location.ActiveFlag)
        {
            return Result.Failure(ErrorCode.Validation, "Only active locations can be selected.");
        }

        location.FulfillmentEnabled = enabled;
        location.UpdatedAtUtc = clock.GetUtcNow();
        context.Entry(location).Property(item => item.UpdatedAtUtc).IsModified = true;
        return await concurrency.ExecuteAsync(location, version, cancellationToken).ConfigureAwait(false);
    }
}
