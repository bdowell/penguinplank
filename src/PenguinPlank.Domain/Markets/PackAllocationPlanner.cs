using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>A Reserved allocation of an Event that a pack command may draw down.</summary>
/// <param name="AllocationId">The allocation identifier.</param>
/// <param name="PieceId">The piece the allocation holds, or <see langword="null"/> for a variant-level allocation.</param>
/// <param name="AllocatedQuantity">The allocated whole-unit quantity.</param>
/// <param name="FulfilledQuantity">The quantity already packed against the allocation.</param>
/// <param name="CreatedAtUtc">When the allocation was created, which orders variant-level draws.</param>
public sealed record PackableAllocation(
    Guid AllocationId,
    Guid? PieceId,
    int AllocatedQuantity,
    int FulfilledQuantity,
    DateTimeOffset CreatedAtUtc)
{
    /// <summary>Gets the quantity not yet packed against the allocation.</summary>
    public int RemainingQuantity => Math.Max(0, AllocatedQuantity - FulfilledQuantity);
}

/// <summary>The quantity a pack command draws from one allocation.</summary>
/// <param name="AllocationId">The allocation drawn down.</param>
/// <param name="Quantity">The positive whole-unit quantity drawn.</param>
public sealed record AllocationDraw(Guid AllocationId, int Quantity);

/// <summary>
/// Decides which Reserved allocations a pack command draws down, so packing deducts an allocation exactly once
/// (requirement 8.2).
/// </summary>
/// <remarks>
/// A piece-level allocation can only be drawn by its own piece. A variant-level allocation (no piece) is a pool that
/// quantity-tracked packing and any serialized piece without its own allocation draw from, oldest first. The
/// calculation is pure: it reads no store and no clock.
/// </remarks>
public static class PackAllocationPlanner
{
    /// <summary>Calculates how much of a pack command the allocations can cover.</summary>
    /// <param name="reserved">The Event's Reserved allocations of the variant.</param>
    /// <param name="pieceIds">The pieces being packed, empty for a quantity-tracked variant.</param>
    /// <param name="requestedQuantity">The quantity being packed.</param>
    /// <returns>The quantity of the command that the allocations can cover, never more than requested.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a collection is <see langword="null"/>.</exception>
    public static int CalculateCoverable(
        IReadOnlyCollection<PackableAllocation> reserved,
        IReadOnlyCollection<Guid> pieceIds,
        int requestedQuantity)
    {
        ArgumentNullException.ThrowIfNull(reserved);
        ArgumentNullException.ThrowIfNull(pieceIds);

        int pool = reserved.Where(allocation => allocation.PieceId is null).Sum(allocation => allocation.RemainingQuantity);
        if (pieceIds.Count == 0)
        {
            return Math.Min(requestedQuantity, pool);
        }

        int ownCovered = pieceIds.Count(pieceId => reserved.Any(allocation => allocation.PieceId == pieceId && allocation.RemainingQuantity > 0));
        return Math.Min(requestedQuantity, ownCovered + Math.Min(pieceIds.Count - ownCovered, pool));
    }

    /// <summary>Plans the draws for a pack command the allocations can fully cover.</summary>
    /// <param name="reserved">The Event's Reserved allocations of the variant.</param>
    /// <param name="pieceIds">The pieces being packed, empty for a quantity-tracked variant.</param>
    /// <param name="requestedQuantity">The quantity being packed.</param>
    /// <returns>
    /// The draws, one per allocation, or an <see cref="ErrorCode.AllocationExceedsAvailability"/> failure when the
    /// allocations cannot cover the quantity.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when a collection is <see langword="null"/>.</exception>
    public static Result<IReadOnlyList<AllocationDraw>> Plan(
        IReadOnlyCollection<PackableAllocation> reserved,
        IReadOnlyCollection<Guid> pieceIds,
        int requestedQuantity)
    {
        ArgumentNullException.ThrowIfNull(reserved);
        ArgumentNullException.ThrowIfNull(pieceIds);

        if (CalculateCoverable(reserved, pieceIds, requestedQuantity) < requestedQuantity)
        {
            return Result.Failure<IReadOnlyList<AllocationDraw>>(
                ErrorCode.AllocationExceedsAvailability,
                "The pack quantity exceeds the remaining allocation.");
        }

        var draws = new Dictionary<Guid, int>();
        int fromPool = requestedQuantity;

        foreach (Guid pieceId in pieceIds)
        {
            PackableAllocation? own = reserved.FirstOrDefault(allocation => allocation.PieceId == pieceId && allocation.RemainingQuantity > 0);
            if (own is null)
            {
                continue;
            }

            draws[own.AllocationId] = draws.GetValueOrDefault(own.AllocationId) + 1;
            fromPool--;
        }

        foreach (PackableAllocation pool in reserved
            .Where(allocation => allocation.PieceId is null && allocation.RemainingQuantity > 0)
            .OrderBy(allocation => allocation.CreatedAtUtc)
            .ThenBy(allocation => allocation.AllocationId))
        {
            if (fromPool == 0)
            {
                break;
            }

            int taken = Math.Min(fromPool, pool.RemainingQuantity);
            draws[pool.AllocationId] = draws.GetValueOrDefault(pool.AllocationId) + taken;
            fromPool -= taken;
        }

        return Result.Success<IReadOnlyList<AllocationDraw>>(
            [.. draws.Select(draw => new AllocationDraw(draw.Key, draw.Value))]);
    }
}
