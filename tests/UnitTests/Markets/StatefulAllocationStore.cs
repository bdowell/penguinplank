using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// An in-memory <see cref="IAllocationStore"/> that keeps the allocations it is given, so a property test can run a
/// sequence of commands and read the effect of each on the facts the next decision sees. The store decides nothing:
/// it reports facts derived from its own rows, exactly as the SQL store does. It holds no inventory balance beyond the
/// fixed Workshop quantity, so any change of that quantity would have to come from outside the allocation use cases.
/// </summary>
internal sealed class StatefulAllocationStore : IAllocationStore
{
    private static readonly byte[] s_rowVersion = [1, 2, 3, 4, 5, 6, 7, 8];
    private readonly Dictionary<Guid, StoredPiece> _pieces = [];

    public StatefulAllocationStore(int workshopQuantity, TrackingMode trackingMode)
    {
        WorkshopQuantity = workshopQuantity;
        TrackingMode = trackingMode;
    }

    public int WorkshopQuantity { get; }

    public TrackingMode TrackingMode { get; }

    public List<StoredAllocation> Allocations { get; } = [];

    /// <summary>Gets or sets whether the variant is active; an archived variant refuses a new allocation.</summary>
    public bool VariantIsActive { get; set; } = true;

    /// <summary>Gets or sets whether every piece is active.</summary>
    public bool PiecesAreActive { get; set; } = true;

    /// <summary>Gets the quantity of Reserved allocations, which is what the next allocation decision sees as taken.</summary>
    public int ReservedQuantity => Allocations.Where(allocation => allocation.State == AllocationState.Reserved).Sum(allocation => allocation.Quantity);

    /// <summary>Gets the Available_Stock a new allocation would be measured against.</summary>
    public int AvailableQuantity => WorkshopQuantity - ReservedQuantity;

    public void AddPiece(Guid pieceId, Guid variantId, bool isSold) => _pieces[pieceId] = new StoredPiece(variantId, isSold);

    public Task<AllocationFacts> LockAndReadFactsAsync(Guid eventId, Guid variantId, Guid? pieceId, CancellationToken cancellationToken)
    {
        AllocationPieceFacts? piece = pieceId is Guid id && _pieces.TryGetValue(id, out StoredPiece? stored)
            ? new AllocationPieceFacts(
                stored.VariantId,
                PiecesAreActive,
                stored.IsSold,
                Allocations.Any(allocation => allocation.PieceId == id && allocation.State == AllocationState.Reserved))
            : null;
        return Task.FromResult(new AllocationFacts
        {
            EventStatus = EventStatus.Planned,
            Variant = new AllocationVariantFacts(VariantIsActive, TrackingMode),
            Piece = piece,
            WorkshopQuantity = WorkshopQuantity,
            ActiveAllocatedQuantity = ReservedQuantity,
        });
    }

    public Task AddAsync(NewAllocationRecord record, CancellationToken cancellationToken)
    {
        Allocations.Add(new StoredAllocation(record.AllocationId, record.EventId, record.PieceId, record.Quantity, AllocationState.Reserved));
        return Task.CompletedTask;
    }

    public Task<AllocationSnapshot?> GetSnapshotAsync(Guid allocationId, CancellationToken cancellationToken)
    {
        StoredAllocation? allocation = Allocations.Find(candidate => candidate.AllocationId == allocationId);
        return Task.FromResult(allocation is null ? null : new AllocationSnapshot(allocation.State, s_rowVersion));
    }

    public Task<Result<byte[]>> SaveReleaseAsync(AllocationReleaseRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken)
    {
        StoredAllocation? allocation = Allocations.Find(candidate => candidate.AllocationId == record.AllocationId);
        if (allocation is null)
        {
            return Task.FromResult(Result.Failure<byte[]>(ErrorCode.NotFound, "The allocation does not exist."));
        }

        allocation.State = AllocationState.Released;
        return Task.FromResult(Result.Success(s_rowVersion));
    }

    internal sealed class StoredAllocation
    {
        public StoredAllocation(Guid allocationId, Guid eventId, Guid? pieceId, int quantity, AllocationState state)
        {
            AllocationId = allocationId;
            EventId = eventId;
            PieceId = pieceId;
            Quantity = quantity;
            State = state;
        }

        public Guid AllocationId { get; }

        public Guid EventId { get; }

        public Guid? PieceId { get; }

        public int Quantity { get; }

        public AllocationState State { get; set; }
    }

    private sealed record StoredPiece(Guid VariantId, bool IsSold);
}
