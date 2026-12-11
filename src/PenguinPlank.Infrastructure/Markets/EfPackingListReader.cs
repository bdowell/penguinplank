using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IPackingListReader"/>: parameterized, no-tracking reads of an Event's
/// packing lines, its allocations and the Workshop stock of each planned variant.
/// </summary>
/// <remarks>
/// <para>
/// Product lines of one Event that reference the same variant are combined into one line, because they draw on the
/// same allocation and stock. The combined line sums planned and packed quantities, is checked only when every
/// line is, and keeps the lowest line id. The allocated quantity is the Event's non-released allocations for the
/// variant. The eligible stock is what the Event's own reservations have not yet delivered plus the stock nobody has
/// reserved, as the dashboard and the allocation summary compute it.
/// </para>
/// <para>Only Event name, packing, allocation and stock columns are read; no fee or cost column is selected. It captures the scoped context, so it is registered scoped.</para>
/// </remarks>
public sealed class EfPackingListReader : IPackingListReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfPackingListReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<PackingListSource?> GetSourceAsync(Guid eventId, CancellationToken cancellationToken)
    {
        string? eventName = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => candidate.Id == eventId)
            .Select(candidate => candidate.Name)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (eventName is null)
        {
            return null;
        }

        List<EventPackingItem> items = await _dbContext.EventPackingItems
            .AsNoTracking()
            .Where(item => item.EventId == eventId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        PackingReferenceLabels labels = await PackingReferenceLabels
            .LoadAsync(_dbContext, items.Select(item => (item.ReferenceType, item.ReferenceId)), cancellationToken)
            .ConfigureAwait(false);

        (EventPackingItem Item, PackingItemKind Kind)[] typed =
        [
            .. items.Select(item => (
                item,
                PackingItemKindNames.TryParse(item.ReferenceType, out PackingItemKind kind) ? kind : PackingItemKind.Product)),
        ];

        Guid[] variantIds =
        [
            .. typed
                .Where(entry => entry.Kind == PackingItemKind.Product && entry.Item.ReferenceId is not null)
                // The Where above keeps only items with a reference.
                .Select(entry => entry.Item.ReferenceId!.Value)
                .Distinct(),
        ];
        VariantFacts facts = await ReadVariantFactsAsync(eventId, variantIds, cancellationToken).ConfigureAwait(false);

        PackingListSourceLine[] productLines =
        [
            .. typed
                .Where(entry => entry.Kind == PackingItemKind.Product)
                .GroupBy(entry => entry.Item.ReferenceId ?? entry.Item.Id)
                .Select(group => ToProductLine(group.Select(entry => entry.Item).OrderBy(item => item.Id).ToList(), labels, facts)),
        ];
        PackingListSourceLine[] otherLines =
        [
            .. typed
                .Where(entry => entry.Kind != PackingItemKind.Product)
                .Select(entry => new PackingListSourceLine
                {
                    Input = new PackingListLineInput(
                        entry.Item.Id,
                        entry.Kind,
                        entry.Item.PlannedQuantity,
                        AllocatedQuantity: 0,
                        entry.Item.ActualQuantity,
                        EligibleAvailableStock: 0,
                        entry.Item.IsChecked),
                    ReferenceId = entry.Item.ReferenceId,
                    Label = labels.LabelFor(entry.Kind, entry.Item.ReferenceId, entry.Item.DisplayName),
                    Instructions = entry.Item.Instructions,
                }),
        ];

        return new PackingListSource
        {
            EventId = eventId,
            EventName = eventName,
            Lines = [.. productLines, .. otherLines],
        };
    }

    private static PackingListSourceLine ToProductLine(List<EventPackingItem> lines, PackingReferenceLabels labels, VariantFacts facts)
    {
        EventPackingItem first = lines[0];
        Guid? variantId = first.ReferenceId;

        return new PackingListSourceLine
        {
            Input = new PackingListLineInput(
                first.Id,
                PackingItemKind.Product,
                lines.Sum(line => line.PlannedQuantity),
                variantId is Guid id ? facts.Allocated.GetValueOrDefault(id) : 0,
                lines.Sum(line => line.ActualQuantity),
                variantId is Guid eligibleId ? facts.Eligible.GetValueOrDefault(eligibleId) : 0,
                lines.All(line => line.IsChecked)),
            ReferenceId = variantId,
            Label = labels.LabelFor(PackingItemKind.Product, variantId, first.DisplayName),
            Instructions = lines.Select(line => line.Instructions).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text)),
        };
    }

    private async Task<VariantFacts> ReadVariantFactsAsync(Guid eventId, Guid[] variantIds, CancellationToken cancellationToken)
    {
        if (variantIds.Length == 0)
        {
            return VariantFacts.None;
        }

        Guid? workshopLocationId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        Dictionary<Guid, int> workshopQuantities = workshopLocationId is Guid locationId
            ? await _dbContext.InventoryBalances
                .AsNoTracking()
                .Where(balance => balance.LocationId == locationId && variantIds.Contains(balance.VariantId))
                .ToDictionaryAsync(balance => balance.VariantId, balance => balance.Quantity, cancellationToken)
                .ConfigureAwait(false)
            : [];

        // Grouped in memory: the active set is small and the per-variant sum stays a plain integer.
        var allocations = await _dbContext.InventoryAllocations
            .AsNoTracking()
            .Where(allocation => variantIds.Contains(allocation.VariantId) && allocation.State != AllocationState.Released)
            .Select(allocation => new
            {
                allocation.EventId,
                allocation.VariantId,
                allocation.State,
                allocation.AllocatedQuantity,
                allocation.FulfilledQuantity,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, int> allocated = [];
        Dictionary<Guid, int> eligible = [];
        foreach (Guid variantId in variantIds)
        {
            var rows = allocations.Where(row => row.VariantId == variantId).ToList();
            var reserved = rows.Where(row => row.State == AllocationState.Reserved).ToList();
            int reservedUndelivered = Math.Max(0, reserved.Sum(row => row.AllocatedQuantity - row.FulfilledQuantity));
            int ownUndelivered = Math.Max(0, reserved.Where(row => row.EventId == eventId).Sum(row => row.AllocatedQuantity - row.FulfilledQuantity));
            int unreserved = AvailableStockPolicy.CalculateAvailable(
                Math.Max(0, workshopQuantities.GetValueOrDefault(variantId)),
                reservedUndelivered);

            allocated[variantId] = rows.Where(row => row.EventId == eventId).Sum(row => row.AllocatedQuantity);
            eligible[variantId] = unreserved + ownUndelivered;
        }

        return new VariantFacts(allocated, eligible);
    }

    private sealed record VariantFacts(Dictionary<Guid, int> Allocated, Dictionary<Guid, int> Eligible)
    {
        public static VariantFacts None { get; } = new([], []);
    }
}
