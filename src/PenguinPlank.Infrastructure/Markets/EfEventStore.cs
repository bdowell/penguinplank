using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IEventStore"/>. It maps decided records onto <see cref="Event"/> and
/// <see cref="Location"/> rows and makes no business decision.
/// </summary>
/// <remarks>
/// An Event and its Event Location are added and saved together in one <c>SaveChanges</c>, which is one
/// transaction, so a failure leaves neither. Edits and status changes commit through
/// <see cref="IConcurrentUpdateExecutor"/>, guarded by the caller's row version. The store never touches
/// <c>InventoryBalances</c>. It captures the scoped context, so it is registered scoped.
/// </remarks>
public sealed class EfEventStore : IEventStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IConcurrentUpdateExecutor _concurrentUpdateExecutor;

    /// <summary>Creates the store over the scoped context and the concurrency executor.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="concurrentUpdateExecutor">The optimistic-concurrency executor.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public EfEventStore(PenguinPlankDbContext dbContext, IConcurrentUpdateExecutor concurrentUpdateExecutor)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(concurrentUpdateExecutor);

        _dbContext = dbContext;
        _concurrentUpdateExecutor = concurrentUpdateExecutor;
    }

    /// <inheritdoc />
    public async Task CreateEventAsync(NewEventRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        var marketEvent = new Event
        {
            Id = record.EventId,
            Status = EventStatusNames.ToStored(record.Status),
            PublicationState = PublicationState.Draft,
            CreatedAtUtc = record.CreatedAtUtc,
            UpdatedAtUtc = record.CreatedAtUtc,
        };
        ApplyDetails(marketEvent, record.Details);
        _dbContext.Events.Add(marketEvent);

        _dbContext.Locations.Add(new Location
        {
            Id = record.LocationId,
            LocationCode = record.LocationCode,
            Name = record.Details.Name,
            Type = LocationType.Event,
            EventId = record.EventId,
            ActiveFlag = true,
            CreatedAtUtc = record.CreatedAtUtc,
            UpdatedAtUtc = record.CreatedAtUtc,
        });

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<EventStatusSnapshot?> GetStatusSnapshotAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var row = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => candidate.Id == eventId)
            .Select(candidate => new { candidate.Status, candidate.RowVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return row is null ? null : new EventStatusSnapshot(EventStatusNames.FromStored(row.Status), row.RowVersion);
    }

    /// <inheritdoc />
    public async Task<Result<byte[]>> SaveEditAsync(
        EventEditRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        Event? marketEvent = await _dbContext.Events
            .SingleOrDefaultAsync(candidate => candidate.Id == record.EventId, cancellationToken)
            .ConfigureAwait(false);
        if (marketEvent is null)
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The event does not exist.");
        }

        ApplyDetails(marketEvent, record.Details);
        marketEvent.UpdatedAtUtc = record.UpdatedAtUtc;

        return await SaveAsync(marketEvent, expectedRowVersion, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<byte[]>> SaveStatusAsync(
        EventStatusChangeRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        Event? marketEvent = await _dbContext.Events
            .SingleOrDefaultAsync(candidate => candidate.Id == record.EventId, cancellationToken)
            .ConfigureAwait(false);
        if (marketEvent is null)
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The event does not exist.");
        }

        marketEvent.Status = EventStatusNames.ToStored(record.Status);
        marketEvent.UpdatedAtUtc = record.UpdatedAtUtc;

        return await SaveAsync(marketEvent, expectedRowVersion, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<byte[]>> SaveAsync(
        Event marketEvent,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        Result saved = await _concurrentUpdateExecutor
            .ExecuteAsync(marketEvent, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
        return saved.IsFailure ? Result.Failure<byte[]>(saved.Error) : Result.Success(marketEvent.RowVersion);
    }

    private static void ApplyDetails(Event marketEvent, EventDetails details)
    {
        marketEvent.Name = details.Name;
        marketEvent.Venue = details.Venue;
        marketEvent.Address = details.Address;
        marketEvent.Timezone = details.Timezone;
        marketEvent.StartDate = details.Start;
        marketEvent.EndDate = details.End;
        marketEvent.SetupTime = details.Setup;
        marketEvent.LoadOutTime = details.LoadOut;
        marketEvent.ApplicationStatus = details.ApplicationStatus;
        marketEvent.ApplicationFee = details.ApplicationFee;
        marketEvent.BoothFee = details.BoothFee;
        marketEvent.Notes = details.Notes;
        marketEvent.InternalDescription = details.InternalDescription;
        marketEvent.PublicDescription = details.PublicDescription;
    }
}
