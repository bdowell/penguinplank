using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IEventAllocationReader"/>: parameterized, no-tracking reads of an Event's
/// allocations, its product packing lines and the Workshop stock of each variant, summarized by
/// <see cref="EventAllocationSummaryCalculator"/>.
/// </summary>
/// <remarks>
/// The reader gathers facts and makes no calculation of its own. It captures the scoped context, so it is registered
/// scoped.
/// </remarks>
public sealed class EfEventAllocationReader : IEventAllocationReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfEventAllocationReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<EventAllocationsView?> ListAsync(Guid eventId, CancellationToken cancellationToken)
    {
        bool exists = await _dbContext.Events
            .AsNoTracking()
            .AnyAsync(candidate => candidate.Id == eventId, cancellationToken)
            .ConfigureAwait(false);
        if (!exists)
        {
            return null;
        }

        List<InventoryAllocation> allocations = await _dbContext.InventoryAllocations
            .AsNoTracking()
            .Where(allocation => allocation.EventId == eventId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        string productKind = PackingItemKindNames.ToStored(PackingItemKind.Product);
        VariantPlanFact[] plan = [.. (await _dbContext.EventPackingItems
            .AsNoTracking()
            .Where(item => item.EventId == eventId && item.ReferenceType == productKind && item.ReferenceId != null)
            .Select(item => new { item.ReferenceId, item.PlannedQuantity, item.ActualQuantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            // The query keeps only items with a reference.
            .Select(item => new VariantPlanFact(item.ReferenceId!.Value, item.PlannedQuantity, item.ActualQuantity))];

        Guid[] variantIds = [.. plan.Select(line => line.VariantId).Union(allocations.Select(allocation => allocation.VariantId))];
        VariantStockFact[] stock = await ReadStockAsync(variantIds, cancellationToken).ConfigureAwait(false);

        Dictionary<Guid, string> labels = variantIds.Length == 0
            ? []
            : await _dbContext.ProductVariants
                .AsNoTracking()
                .Where(variant => variantIds.Contains(variant.Id))
                .Select(variant => new { variant.Id, variant.Name, variant.Sku })
                .ToDictionaryAsync(variant => variant.Id, variant => variant.Name ?? variant.Sku, cancellationToken)
                .ConfigureAwait(false);

        IReadOnlyList<VariantAllocationSummary> summaries = EventAllocationSummaryCalculator.Summarize(
            plan,
            [.. allocations.Select(allocation => new EventAllocationFact(
                allocation.VariantId,
                allocation.State,
                allocation.AllocatedQuantity,
                allocation.FulfilledQuantity))],
            stock);

        return new EventAllocationsView
        {
            EventId = eventId,
            Variants =
            [
                .. summaries
                    .Select(summary => new EventAllocationVariantView
                    {
                        VariantId = summary.VariantId,
                        Label = labels.GetValueOrDefault(summary.VariantId),
                        PlannedQuantity = summary.PlannedQuantity,
                        AllocatedQuantity = summary.AllocatedQuantity,
                        PackedQuantity = summary.PackedQuantity,
                        ShortageQuantity = summary.ShortageQuantity,
                    })
                    .OrderBy(view => view.Label, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(view => view.VariantId),
            ],
            Allocations =
            [
                .. allocations
                    .OrderBy(allocation => allocation.CreatedAtUtc)
                    .ThenBy(allocation => allocation.Id)
                    .Select(allocation => new AllocationView
                    {
                        AllocationId = allocation.Id,
                        VariantId = allocation.VariantId,
                        PieceId = allocation.PieceId,
                        AllocatedQuantity = allocation.AllocatedQuantity,
                        FulfilledQuantity = allocation.FulfilledQuantity,
                        State = allocation.State,
                        ETagToken = ETag.Encode(allocation.RowVersion),
                    }),
            ],
        };
    }

    private async Task<VariantStockFact[]> ReadStockAsync(Guid[] variantIds, CancellationToken cancellationToken)
    {
        if (variantIds.Length == 0)
        {
            return [];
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
        Dictionary<Guid, int> activeAllocated = (await _dbContext.InventoryAllocations
            .AsNoTracking()
            .Where(allocation => variantIds.Contains(allocation.VariantId) && allocation.State == AllocationState.Reserved)
            .Select(allocation => new { allocation.VariantId, allocation.AllocatedQuantity, allocation.FulfilledQuantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .GroupBy(allocation => allocation.VariantId)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(allocation => allocation.AllocatedQuantity - allocation.FulfilledQuantity));

        return
        [
            .. variantIds.Select(variantId => new VariantStockFact(
                variantId,
                workshopQuantities.GetValueOrDefault(variantId),
                activeAllocated.GetValueOrDefault(variantId))),
        ];
    }
}
