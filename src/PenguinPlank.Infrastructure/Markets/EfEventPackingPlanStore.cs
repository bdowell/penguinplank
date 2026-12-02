using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IEventPackingPlanStore"/>. It adds the decided plan lines to an Event
/// and guards the one-plan-per-Event rule against concurrent requests.
/// </summary>
/// <remarks>
/// The caller owns the transaction. The store first takes the Event row's update lock, so two requests for the same
/// Event queue instead of both seeing an empty plan, then reads the Event's state and existing lines, and saves the
/// new lines in one <c>SaveChanges</c>. Lines are copies and carry no template identifier. The store never touches
/// <c>InventoryBalances</c> or allocations. It captures the scoped context, so it is registered scoped.
/// </remarks>
public sealed class EfEventPackingPlanStore : IEventPackingPlanStore
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the store over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfEventPackingPlanStore(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<Result> CreatePlanAsync(NewPackingPlanRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"SELECT [Id] FROM [Events] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {record.EventId}",
                cancellationToken)
            .ConfigureAwait(false);

        // The row is wrapped so an Event with a null stored status is told apart from a missing Event.
        var stored = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => candidate.Id == record.EventId)
            .Select(candidate => new { candidate.Status })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (stored is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The event does not exist.");
        }

        EventStatus eventStatus = EventStatusNames.FromStored(stored.Status);
        if (eventStatus == EventStatus.Closed)
        {
            return Result.Failure(ErrorCode.EventClosed, "The event is closed, so it cannot receive a packing plan.");
        }

        if (eventStatus == EventStatus.Canceled)
        {
            return Result.Failure(ErrorCode.IllegalStateTransition, "The event is canceled, so it cannot receive a packing plan.");
        }

        bool hasPlan = await _dbContext.EventPackingItems
            .AnyAsync(item => item.EventId == record.EventId, cancellationToken)
            .ConfigureAwait(false);
        if (hasPlan)
        {
            return Result.Failure(ErrorCode.IllegalStateTransition, "The event already has a packing plan.");
        }

        foreach (NewPackingPlanLineRecord entry in record.Lines)
        {
            PackingPlanLine line = entry.Line;
            _dbContext.EventPackingItems.Add(new EventPackingItem
            {
                Id = entry.LineId,
                EventId = record.EventId,
                ReferenceType = PackingItemKindNames.ToStored(line.Kind),
                ReferenceId = line.ReferenceId,
                DisplayName = line.DisplayName,
                Instructions = line.Instructions,
                PlannedQuantity = line.PlannedQuantity,
                ActualQuantity = line.ActualQuantity,
                IsChecked = line.IsChecked,
                CreatedAtUtc = record.CreatedAtUtc,
                UpdatedAtUtc = record.CreatedAtUtc,
            });
        }

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}
