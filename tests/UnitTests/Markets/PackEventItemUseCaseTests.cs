using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="PackEventItemUseCase"/> with hand-written boundaries: a pack is one transfer plus one
/// allocation draw, an over-pack writes nothing, a retry replays, and a failed step rolls the transaction back
/// (requirements 8.2, 8.3, 8.4).
/// </summary>
public sealed class PackEventItemUseCaseTests
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_eventId = Guid.NewGuid();
    private static readonly Guid s_workshop = Guid.NewGuid();
    private static readonly Guid s_eventLocation = Guid.NewGuid();

    internal static PackFacts QuantityFacts(int planned = 6, int packed = 0, int workshop = 10, int allocated = 4) =>
        new()
        {
            EventId = s_eventId,
            EventStatus = EventStatus.Accepted,
            Kind = PackingItemKind.Product,
            VariantId = s_variantId,
            PlannedQuantity = planned,
            PackedQuantity = packed,
            EventLocationId = s_eventLocation,
            WorkshopLocationId = s_workshop,
            Variant = new PackVariantFacts(true, TrackingMode.Quantity),
            WorkshopQuantity = workshop,
            ReservedAllocations = [new PackableAllocation(Guid.NewGuid(), null, allocated, 0, s_now)],
        };

    [Fact]
    public async Task PackAsync_WithinPlanAllocationAndStock_TransfersOnceAndDrawsTheAllocationOnceAsync()
    {
        var harness = new Harness(QuantityFacts());

        Result<Guid> result = await harness.Pack(3, key: "k1");

        Assert.True(result.IsSuccess);
        Assert.Equal(harness.Stock.MovementId, result.Value);
        TransferStockRequestAssertions(harness, 3);
        PackRecord record = Assert.Single(harness.Store.Packs);
        Assert.Equal(3, record.Quantity);
        Assert.Equal(3, Assert.Single(record.Draws).Quantity);
        Assert.Equal(1, harness.Runner.Committed);
    }

    [Fact]
    public async Task PackAsync_RetryWithTheSameKeyAndPayload_ReplaysWithoutASecondTransferAsync()
    {
        var harness = new Harness(QuantityFacts());

        Result<Guid> first = await harness.Pack(3, key: "k1");
        Result<Guid> retry = await harness.Pack(3, key: "k1");

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Stock.Transfers);
        Assert.Single(harness.Store.Packs);
    }

    [Fact]
    public async Task PackAsync_SameKeyWithAChangedQuantity_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness(QuantityFacts());
        await harness.Pack(3, key: "k1");

        Result<Guid> changed = await harness.Pack(2, key: "k1");

        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Single(harness.Stock.Transfers);
    }

    [Fact]
    public async Task PackAsync_MoreThanThePlannedRemainder_RejectsAndWritesNothingAsync()
    {
        var harness = new Harness(QuantityFacts(planned: 4, packed: 3, allocated: 10));

        Result<Guid> result = await harness.Pack(2, key: "k1");

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Stock.Transfers);
        Assert.Empty(harness.Store.Packs);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task PackAsync_MoreThanTheRemainingAllocation_RejectsAndWritesNothingAsync()
    {
        var harness = new Harness(QuantityFacts(planned: 9, allocated: 2));

        Result<Guid> result = await harness.Pack(3, key: "k1");

        Assert.Equal(ErrorCode.AllocationExceedsAvailability, result.Error.Code);
        Assert.Empty(harness.Stock.Transfers);
        Assert.Empty(harness.Store.Packs);
    }

    [Fact]
    public async Task PackAsync_MoreThanTheWorkshopStock_RejectsAndWritesNothingAsync()
    {
        var harness = new Harness(QuantityFacts(planned: 9, workshop: 1, allocated: 5));

        Result<Guid> result = await harness.Pack(2, key: "k1");

        Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
        Assert.Empty(harness.Stock.Transfers);
        Assert.Empty(harness.Store.Packs);
    }

    [Fact]
    public async Task PackAsync_RejectedRequestIsReplayedOnRetryWithoutTouchingTheStoreAgainAsync()
    {
        var harness = new Harness(QuantityFacts(planned: 9, workshop: 1, allocated: 5));
        await harness.Pack(2, key: "k1");

        Result<Guid> retry = await harness.Pack(2, key: "k1");

        Assert.Equal(ErrorCode.InsufficientStock, retry.Error.Code);
        Assert.Equal(1, harness.Store.LockCount);
    }

    [Fact]
    public async Task PackAsync_TransferFails_DoesNotRecordThePackAndRollsBackAsync()
    {
        var harness = new Harness(QuantityFacts());
        harness.Stock.TransferFailure = ErrorCode.InsufficientStock;

        Result<Guid> result = await harness.Pack(3, key: "k1");

        Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
        Assert.Empty(harness.Store.Packs);
        Assert.Equal(1, harness.Runner.RolledBack);
        Assert.Equal(0, harness.Runner.Committed);
    }

    [Fact]
    public async Task PackAsync_RecordingThePackFailsAfterTheTransfer_ReturnsTheFailureSoTheTransferRollsBackAsync()
    {
        var harness = new Harness(QuantityFacts());
        harness.Store.SavePackFailure = ErrorCode.StaleVersion;

        Result<Guid> result = await harness.Pack(3, key: "k1");

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Single(harness.Stock.Transfers);
        Assert.Equal(1, harness.Runner.RolledBack);
        Assert.Equal(0, harness.Runner.Committed);
    }

    [Theory]
    [InlineData(PackingItemKind.Equipment)]
    [InlineData(PackingItemKind.Consumable)]
    public async Task PackAsync_EquipmentOrConsumableLine_IsRejectedAndNeverMovesStockAsync(PackingItemKind kind)
    {
        var harness = new Harness(QuantityFacts() with { Kind = kind, VariantId = null, Variant = null });

        Result<Guid> result = await harness.Pack(1, key: "k1");

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Stock.Transfers);
    }

    [Theory]
    [InlineData(EventStatus.Closed, ErrorCode.EventClosed)]
    [InlineData(EventStatus.Canceled, ErrorCode.IllegalStateTransition)]
    public async Task PackAsync_ClosedOrCanceledEvent_IsRejectedAsync(EventStatus status, ErrorCode expected)
    {
        var harness = new Harness(QuantityFacts() with { EventStatus = status });

        Result<Guid> result = await harness.Pack(1, key: "k1");

        Assert.Equal(expected, result.Error.Code);
        Assert.Empty(harness.Stock.Transfers);
    }

    [Fact]
    public async Task PackAsync_ArchivedVariant_IsRejectedAsync()
    {
        var harness = new Harness(QuantityFacts() with { Variant = new PackVariantFacts(false, TrackingMode.Quantity) });

        Result<Guid> result = await harness.Pack(1, key: "k1");

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
    }

    [Fact]
    public async Task PackAsync_SerializedVariantWithoutPieces_IsRejectedAsync()
    {
        var harness = new Harness(QuantityFacts() with { Variant = new PackVariantFacts(true, TrackingMode.Serialized) });

        Result<Guid> result = await harness.Pack(1, key: "k1");

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Stock.Transfers);
    }

    [Fact]
    public async Task PackAsync_SerializedPieces_TransfersEachPieceAndDrawsItsOwnAllocationAsync()
    {
        var pieceA = Guid.NewGuid();
        var pieceB = Guid.NewGuid();
        var allocationA = new PackableAllocation(Guid.NewGuid(), pieceA, 1, 0, s_now);
        var allocationB = new PackableAllocation(Guid.NewGuid(), pieceB, 1, 0, s_now);
        var harness = new Harness(QuantityFacts(planned: 2) with
        {
            Variant = new PackVariantFacts(true, TrackingMode.Serialized),
            ReservedAllocations = [allocationA, allocationB],
        });

        Result<Guid> result = await harness.Pack(2, key: "k1", pieceIds: [pieceA, pieceB]);

        Assert.True(result.IsSuccess);
        PenguinPlank.Application.Inventory.TransferStockRequest transfer = Assert.Single(harness.Stock.Transfers);
        Assert.Equal([pieceA, pieceB], transfer.Lines.Select(line => line.PieceId!.Value));
        Assert.All(transfer.Lines, line => Assert.Equal(1, line.Quantity));
        PackRecord record = Assert.Single(harness.Store.Packs);
        Assert.Equal(2, record.Draws.Count);
    }

    [Fact]
    public async Task PackAsync_InvalidRequests_AreRejectedBeforeAnyStoreAccessAsync()
    {
        var harness = new Harness(QuantityFacts());

        Result<Guid> noKey = await harness.Pack(1, key: null);
        Result<Guid> zero = await harness.Pack(0, key: "k1");
        Result<Guid> mismatchedPieces = await harness.Pack(2, key: "k2", pieceIds: [Guid.NewGuid()]);
        Result<Guid> noItem = await harness.UseCase.PackAsync(
            new PackItemRequest(Guid.Empty, 1, []),
            "k3",
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, noKey.Error.Code);
        Assert.Equal(ErrorCode.Validation, zero.Error.Code);
        Assert.Equal(ErrorCode.Validation, mismatchedPieces.Error.Code);
        Assert.Equal(ErrorCode.Validation, noItem.Error.Code);
        Assert.Equal(0, harness.Store.LockCount);
    }

    [Fact]
    public async Task PackAsync_UnknownItem_ReturnsNotFoundAsync()
    {
        var harness = new Harness(facts: null);

        Result<Guid> result = await harness.Pack(1, key: "k1");

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    private static void TransferStockRequestAssertions(Harness harness, int quantity)
    {
        PenguinPlank.Application.Inventory.TransferStockRequest transfer = Assert.Single(harness.Stock.Transfers);
        Assert.Equal(s_workshop, transfer.SourceLocationId);
        Assert.Equal(s_eventLocation, transfer.DestinationLocationId);
        PenguinPlank.Application.Inventory.StockLineRequest line = Assert.Single(transfer.Lines);
        Assert.Equal(s_variantId, line.VariantId);
        Assert.Equal(quantity, line.Quantity);
        Assert.Null(line.PieceId);
    }

    internal sealed class Harness
    {
        private static readonly Guid s_itemId = Guid.NewGuid();

        public Harness(PackFacts? facts)
        {
            Store = new FakePackingStore { Facts = facts };
            UseCase = new PackEventItemUseCase(
                Store,
                Stock,
                Runner,
                new IdempotencyPipeline(new StockTestIdempotencyStore()),
                new StockTestClock(s_now));
        }

        public FakePackingStore Store { get; }

        public RecordingStockCommandService Stock { get; } = new();

        public RollbackRecordingRunner Runner { get; } = new();

        public PackEventItemUseCase UseCase { get; }

        public Task<Result<Guid>> Pack(int quantity, string? key, IReadOnlyList<Guid>? pieceIds = null) =>
            UseCase.PackAsync(new PackItemRequest(s_itemId, quantity, pieceIds ?? []), key, s_staff, CancellationToken.None);
    }
}
