using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>
/// Persists allocations that a use case has already decided. The store makes no business decision: it serializes
/// competing allocations, reports the facts the decision needs, and writes the outcome. An allocation never writes a
/// ledger entry and never changes an inventory balance.
/// </summary>
public interface IAllocationStore
{
    /// <summary>
    /// Takes the update lock that serializes allocations of one variant, then reads the facts an allocation decision
    /// needs. It runs inside a transaction owned by the caller, and the lock is held until that transaction ends, so a
    /// competing allocation of the same variant waits here and then sees the committed allocations.
    /// </summary>
    /// <param name="eventId">The Event that would receive the allocation.</param>
    /// <param name="variantId">The variant to allocate.</param>
    /// <param name="pieceId">The piece to allocate, if any.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts as they stand once the lock is held.</returns>
    Task<AllocationFacts> LockAndReadFactsAsync(
        Guid eventId,
        Guid variantId,
        Guid? pieceId,
        CancellationToken cancellationToken);

    /// <summary>Adds a decided allocation in state Reserved.</summary>
    /// <param name="record">The decided allocation.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the allocation is saved.</returns>
    Task AddAsync(NewAllocationRecord record, CancellationToken cancellationToken);

    /// <summary>Gets the stored state and row version of an allocation.</summary>
    /// <param name="allocationId">The allocation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The snapshot, or <see langword="null"/> when the allocation does not exist.</returns>
    Task<AllocationSnapshot?> GetSnapshotAsync(Guid allocationId, CancellationToken cancellationToken);

    /// <summary>
    /// Sets an allocation to Released, requiring the stored row version to equal
    /// <paramref name="expectedRowVersion"/>.
    /// </summary>
    /// <param name="record">The decided release.</param>
    /// <param name="expectedRowVersion">The decoded <c>If-Match</c> token.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new row version; <see cref="ErrorCode.StaleVersion"/> when the allocation changed since it was read; or
    /// <see cref="ErrorCode.NotFound"/> when it does not exist.
    /// </returns>
    Task<Result<byte[]>> SaveReleaseAsync(
        AllocationReleaseRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

/// <summary>The facts an allocation decision rests on, read while the variant's lock is held.</summary>
public sealed record AllocationFacts
{
    /// <summary>The Event's status, or <see langword="null"/> when the Event does not exist.</summary>
    public EventStatus? EventStatus { get; init; }

    /// <summary>The variant, or <see langword="null"/> when it does not exist.</summary>
    public AllocationVariantFacts? Variant { get; init; }

    /// <summary>The requested piece, or <see langword="null"/> when none was requested or it does not exist.</summary>
    public AllocationPieceFacts? Piece { get; init; }

    /// <summary>The variant's quantity at the Workshop Location, excluding Quarantine.</summary>
    public required int WorkshopQuantity { get; init; }

    /// <summary>The unfulfilled quantity of active allocations of the variant across all Events.</summary>
    public required int ActiveAllocatedQuantity { get; init; }
}

/// <summary>A variant as an allocation decision sees it.</summary>
/// <param name="IsActive">Whether the variant accepts new transactions.</param>
/// <param name="TrackingMode">How the variant's stock is tracked.</param>
public sealed record AllocationVariantFacts(bool IsActive, TrackingMode TrackingMode);

/// <summary>A piece as an allocation decision sees it.</summary>
/// <param name="VariantId">The variant the piece belongs to.</param>
/// <param name="IsActive">Whether the piece accepts new transactions.</param>
/// <param name="IsSold">Whether the piece has an active Sold disposition.</param>
/// <param name="HasActiveAllocation">Whether an active allocation of any Event already holds the piece.</param>
public sealed record AllocationPieceFacts(Guid VariantId, bool IsActive, bool IsSold, bool HasActiveAllocation);

/// <summary>A decided new allocation.</summary>
public sealed record NewAllocationRecord
{
    /// <summary>The new allocation identifier.</summary>
    public required Guid AllocationId { get; init; }

    /// <summary>The Event that receives the allocation.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The allocated variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The allocated piece, if any.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The allocated whole-unit quantity.</summary>
    public required int Quantity { get; init; }

    /// <summary>The creation instant.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>A decided release of an allocation.</summary>
public sealed record AllocationReleaseRecord
{
    /// <summary>The allocation being released.</summary>
    public required Guid AllocationId { get; init; }

    /// <summary>The release instant.</summary>
    public required DateTimeOffset UpdatedAtUtc { get; init; }
}

/// <summary>The stored state and version of an allocation.</summary>
/// <param name="State">The stored state.</param>
/// <param name="RowVersion">The stored row version.</param>
public sealed record AllocationSnapshot(AllocationState State, byte[] RowVersion);
