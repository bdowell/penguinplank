using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>
/// Persists packing changes that a use case has already decided. The store makes no business decision: it serializes
/// competing pack commands, reports the facts the decision needs, and writes the outcome. The stock transfer itself
/// is never written here; it goes through the stock command service.
/// </summary>
public interface IPackingStore
{
    /// <summary>
    /// Takes the update lock that serializes pack commands of one variant, then reads the facts a pack decision
    /// needs. It runs inside a transaction owned by the caller, and the lock is held until that transaction ends, so
    /// a competing pack command of the same variant waits here and then sees the committed packed quantities.
    /// </summary>
    /// <param name="itemId">The packing item to pack.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts as they stand once the lock is held, or <see langword="null"/> when the item does not exist.</returns>
    Task<PackFacts?> LockAndReadFactsAsync(Guid itemId, CancellationToken cancellationToken);

    /// <summary>
    /// Records a decided pack: raises the item's packed quantity and draws the allocations down. It runs inside the
    /// transaction that also holds the stock transfer, so all three commit or none do.
    /// </summary>
    /// <param name="record">The decided pack.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// Success, <see cref="ErrorCode.StaleVersion"/> when the item or an allocation changed since it was read, or
    /// <see cref="ErrorCode.NotFound"/> when one no longer exists.
    /// </returns>
    Task<Result> SavePackAsync(PackRecord record, CancellationToken cancellationToken);

    /// <summary>Gets the kind and row version of a packing item.</summary>
    /// <param name="itemId">The packing item identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The snapshot, or <see langword="null"/> when the item does not exist.</returns>
    Task<PackingItemSnapshot?> GetItemSnapshotAsync(Guid itemId, CancellationToken cancellationToken);

    /// <summary>
    /// Records a checklist state, and the packed quantity of a Consumable, requiring the stored row version to equal
    /// <paramref name="expectedRowVersion"/>. It writes no ledger entry and changes no balance.
    /// </summary>
    /// <param name="record">The decided checklist change.</param>
    /// <param name="expectedRowVersion">The decoded <c>If-Match</c> token.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new row version; <see cref="ErrorCode.StaleVersion"/> when the item changed since it was read; or
    /// <see cref="ErrorCode.NotFound"/> when it does not exist.
    /// </returns>
    Task<Result<byte[]>> SaveCheckAsync(
        PackingCheckRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

/// <summary>The facts a pack decision rests on, read while the variant's lock is held.</summary>
public sealed record PackFacts
{
    /// <summary>The Event the item belongs to.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event's status, or <see langword="null"/> when the Event does not exist.</summary>
    public EventStatus? EventStatus { get; init; }

    /// <summary>The kind of the packing item.</summary>
    public required PackingItemKind Kind { get; init; }

    /// <summary>The product variant the item references, if any.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>The planned whole-unit quantity of the item.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The whole-unit quantity already packed.</summary>
    public required int PackedQuantity { get; init; }

    /// <summary>The Event's Location, or <see langword="null"/> when none exists.</summary>
    public Guid? EventLocationId { get; init; }

    /// <summary>The active Workshop Location, or <see langword="null"/> when none exists.</summary>
    public Guid? WorkshopLocationId { get; init; }

    /// <summary>The variant as the decision sees it, or <see langword="null"/> when it does not exist.</summary>
    public PackVariantFacts? Variant { get; init; }

    /// <summary>The variant's quantity at the Workshop Location.</summary>
    public required int WorkshopQuantity { get; init; }

    /// <summary>The Event's Reserved allocations of the variant.</summary>
    public required IReadOnlyList<PackableAllocation> ReservedAllocations { get; init; }
}

/// <summary>A variant as a pack decision sees it.</summary>
/// <param name="IsActive">Whether the variant accepts new transactions.</param>
/// <param name="TrackingMode">How the variant's stock is tracked.</param>
public sealed record PackVariantFacts(bool IsActive, TrackingMode TrackingMode);

/// <summary>A decided pack of one packing item.</summary>
public sealed record PackRecord
{
    /// <summary>The packing item being packed.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>The whole-unit quantity added to the item's packed quantity.</summary>
    public required int Quantity { get; init; }

    /// <summary>The allocations drawn down, each by the quantity it supplies.</summary>
    public required IReadOnlyList<AllocationDraw> Draws { get; init; }

    /// <summary>The pack instant.</summary>
    public required DateTimeOffset UpdatedAtUtc { get; init; }
}

/// <summary>A decided checklist change of one packing item.</summary>
public sealed record PackingCheckRecord
{
    /// <summary>The packing item being checked.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>The new checklist state.</summary>
    public required bool IsChecked { get; init; }

    /// <summary>The packed quantity to record on a Consumable line, or <see langword="null"/> to leave it.</summary>
    public int? PackedQuantity { get; init; }

    /// <summary>The change instant.</summary>
    public required DateTimeOffset UpdatedAtUtc { get; init; }
}

/// <summary>The kind and version of a packing item.</summary>
/// <param name="Kind">The kind of the item.</param>
/// <param name="RowVersion">The stored row version.</param>
public sealed record PackingItemSnapshot(PackingItemKind Kind, byte[] RowVersion);
