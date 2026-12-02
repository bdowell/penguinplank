using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Domain.Markets;

/// <summary>The planned and packed quantity of one product line of an Event's packing plan.</summary>
/// <param name="VariantId">The planned product variant.</param>
/// <param name="PlannedQuantity">The planned whole-unit quantity.</param>
/// <param name="PackedQuantity">The packed whole-unit quantity.</param>
public sealed record VariantPlanFact(Guid VariantId, int PlannedQuantity, int PackedQuantity);

/// <summary>One allocation of an Event, reduced to the values the summary needs.</summary>
/// <param name="VariantId">The allocated variant.</param>
/// <param name="State">The allocation state.</param>
/// <param name="AllocatedQuantity">The allocated whole-unit quantity.</param>
/// <param name="FulfilledQuantity">The quantity already packed against the allocation.</param>
public sealed record EventAllocationFact(Guid VariantId, AllocationState State, int AllocatedQuantity, int FulfilledQuantity);

/// <summary>The Workshop stock position of one variant.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="WorkshopQuantity">The eligible Workshop balance.</param>
/// <param name="ActiveAllocatedQuantity">The unfulfilled quantity of active allocations across all Events.</param>
public sealed record VariantStockFact(Guid VariantId, int WorkshopQuantity, int ActiveAllocatedQuantity);

/// <summary>The planned, allocated and packed quantities of one variant for an Event, with its shortage.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="PlannedQuantity">The quantity the packing plan calls for.</param>
/// <param name="AllocatedQuantity">The quantity held by the Event's non-released allocations.</param>
/// <param name="PackedQuantity">The quantity already packed.</param>
/// <param name="ShortageQuantity">The quantity the plan still lacks, as <see cref="PackingShortagePolicy"/> defines it.</param>
public sealed record VariantAllocationSummary(
    Guid VariantId,
    int PlannedQuantity,
    int AllocatedQuantity,
    int PackedQuantity,
    int ShortageQuantity);

/// <summary>
/// Builds the per-variant planned, allocated, packed and shortage figures shown for an Event (requirement 7.10).
/// </summary>
/// <remarks>
/// The stock still available to pack for a variant is what the Event's own active allocations have not yet
/// delivered, plus the Available_Stock nobody has reserved (<see cref="AvailableStockPolicy"/>). The shortage is then
/// <see cref="PackingShortagePolicy.CalculateShortage"/> over the planned and packed quantities. The calculation is
/// pure: it reads no store and no clock.
/// </remarks>
public static class EventAllocationSummaryCalculator
{
    /// <summary>Summarizes every variant that the Event plans or allocates.</summary>
    /// <param name="plan">The product lines of the packing plan.</param>
    /// <param name="allocations">The Event's allocations in any state.</param>
    /// <param name="stock">The Workshop stock position of each variant. A variant without an entry has none.</param>
    /// <returns>One summary per variant, ordered by variant identifier.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static IReadOnlyList<VariantAllocationSummary> Summarize(
        IReadOnlyCollection<VariantPlanFact> plan,
        IReadOnlyCollection<EventAllocationFact> allocations,
        IReadOnlyCollection<VariantStockFact> stock)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(allocations);
        ArgumentNullException.ThrowIfNull(stock);

        Dictionary<Guid, VariantStockFact> stockByVariant = stock.ToDictionary(fact => fact.VariantId);
        Guid[] variantIds = [.. plan.Select(line => line.VariantId).Union(allocations.Select(item => item.VariantId)).Order()];

        return
        [
            .. variantIds.Select(variantId =>
            {
                int planned = plan.Where(line => line.VariantId == variantId).Sum(line => line.PlannedQuantity);
                int packed = plan.Where(line => line.VariantId == variantId).Sum(line => line.PackedQuantity);
                EventAllocationFact[] own = [.. allocations.Where(item => item.VariantId == variantId)];
                int allocated = own.Where(item => item.State != AllocationState.Released).Sum(item => item.AllocatedQuantity);
                int undelivered = own
                    .Where(item => item.State == AllocationState.Reserved)
                    .Sum(item => item.AllocatedQuantity - item.FulfilledQuantity);

                VariantStockFact position = stockByVariant.GetValueOrDefault(variantId) ?? new VariantStockFact(variantId, 0, 0);
                int unreserved = AvailableStockPolicy.CalculateAvailable(position.WorkshopQuantity, position.ActiveAllocatedQuantity);
                int shortage = PackingShortagePolicy.CalculateShortage(planned, packed, undelivered + unreserved);

                return new VariantAllocationSummary(variantId, planned, allocated, packed, shortage);
            }),
        ];
    }
}
