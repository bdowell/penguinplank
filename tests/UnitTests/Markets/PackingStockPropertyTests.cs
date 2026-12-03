using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Property 34 (requirements 8.1, 8.5, 8.6): a checklist toggle of any kind of line records line state only.
/// Property 35 (requirements 8.2, 8.3): a pack command makes exactly one transfer and draws its allocations down by
/// exactly the packed quantity, once; a pack beyond the packable quantity changes nothing.
/// Property 36 (requirements 8.9, 8.10): canceling an Event releases its allocations, leaves the Event Location stock
/// alone, and reports exactly the stock still to return. The use cases are driven over the shared fakes in
/// <c>EventStockTestDoubles.cs</c>; the SQL side of Property 34 and 36 is covered by the
/// <c>EventStockApiTests</c> and <c>MarketScenarioTests</c> integration tests.
/// </summary>
public class PackingStockPropertyTests
{
    private const int Iterations = 1000;
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] s_version = [1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly Guid s_eventId = Guid.NewGuid();
    private static readonly Guid s_itemId = Guid.NewGuid();
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_workshop = Guid.NewGuid();
    private static readonly Guid s_eventLocation = Guid.NewGuid();

    // ---- Property 34: checklist toggles never move stock ----

    [Fact]
    public async Task CheckAsync_AnySequenceOfTogglesOnAnyKind_RecordsLineStateAndNeverPacksAsync()
    {
        await Gen.Select(Gen.Enum<PackingItemKind>(), Gen.Bool.List[1, 10], Gen.Int[0, 50]).SampleAsync(
            async sample =>
            {
                (PackingItemKind kind, List<bool> toggles, int consumableQuantity) = sample;
                var store = new FakePackingStore { Snapshot = new PackingItemSnapshot(kind, s_version) };
                var useCase = new CheckPackingItemUseCase(store, new StockTestClock(s_now));

                foreach (bool isChecked in toggles)
                {
                    int? packedQuantity = kind == PackingItemKind.Consumable ? consumableQuantity : null;
                    Result<byte[]> result = await useCase.CheckAsync(
                        new CheckPackingItemRequest(s_itemId, ETag.Encode(s_version), isChecked, packedQuantity),
                        s_staff,
                        CancellationToken.None);
                    Assert.True(result.IsSuccess);
                }

                Assert.Equal(toggles, store.Checks.Select(check => check.Record.IsChecked));
                Assert.All(store.Checks, check => Assert.Equal(s_itemId, check.Record.ItemId));
                Assert.Empty(store.Packs);
                Assert.Equal(0, store.LockCount);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CheckAsync_PackedQuantityOnAProductOrEquipmentLine_IsRefusedAndRecordsNothingAsync()
    {
        await Gen.Select(Gen.OneOfConst(PackingItemKind.Product, PackingItemKind.Equipment), Gen.Int[-5, 50]).SampleAsync(
            async sample =>
            {
                (PackingItemKind kind, int packedQuantity) = sample;
                var store = new FakePackingStore { Snapshot = new PackingItemSnapshot(kind, s_version) };
                var useCase = new CheckPackingItemUseCase(store, new StockTestClock(s_now));

                Result<byte[]> result = await useCase.CheckAsync(
                    new CheckPackingItemRequest(s_itemId, ETag.Encode(s_version), true, packedQuantity),
                    s_staff,
                    CancellationToken.None);

                Assert.Equal(ErrorCode.Validation, result.Error.Code);
                Assert.Empty(store.Checks);
                Assert.Empty(store.Packs);
            },
            iter: Iterations);
    }

    // ---- Property 35: packing transfers stock and draws down the allocation exactly once ----

    [Fact]
    public async Task PackAsync_AnyQuantityTrackedLine_TransfersAndDrawsDownExactlyOnceWhenPackableAsync()
    {
        await Gen.Select(
                Gen.Int[1, 12],
                Gen.Int[0, 12],
                Gen.Int[0, 15],
                Gen.Int[0, 8].List[0, 3],
                Gen.Int[1, 15])
            .SampleAsync(
                async sample =>
                {
                    (int planned, int packed, int workshop, List<int> poolQuantities, int quantity) = sample;
                    int packedClamped = Math.Min(packed, planned);
                    int remainingPlanned = planned - packedClamped;
                    PackFacts facts = Facts(
                        planned,
                        packedClamped,
                        workshop,
                        TrackingMode.Quantity,
                        [.. poolQuantities.Select((pool, index) => new PackableAllocation(Guid.NewGuid(), null, pool, 0, s_now.AddMinutes(index)))]);
                    int allocated = poolQuantities.Sum();
                    var harness = new PackHarness(facts);

                    Result<Guid> result = await harness.PackAsync(quantity, "key-1", []);

                    // Independent statement of requirement 8.3: the limits apply in the order plan, allocation, stock.
                    if (quantity > remainingPlanned)
                    {
                        Assert.Equal(ErrorCode.Validation, result.Error.Code);
                        AssertNothingWritten(harness);
                    }
                    else if (quantity > allocated)
                    {
                        Assert.Equal(ErrorCode.AllocationExceedsAvailability, result.Error.Code);
                        AssertNothingWritten(harness);
                    }
                    else if (quantity > workshop)
                    {
                        Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
                        AssertNothingWritten(harness);
                    }
                    else
                    {
                        Assert.True(result.IsSuccess);
                        TransferStockRequest transfer = Assert.Single(harness.Stock.Transfers);
                        Assert.Equal(s_workshop, transfer.SourceLocationId);
                        Assert.Equal(s_eventLocation, transfer.DestinationLocationId);
                        StockLineRequest line = Assert.Single(transfer.Lines);
                        Assert.Equal(s_variantId, line.VariantId);
                        Assert.Equal(quantity, line.Quantity);
                        PackRecord record = Assert.Single(harness.Store.Packs);
                        Assert.Equal(quantity, record.Quantity);
                        Assert.Equal(quantity, record.Draws.Sum(draw => draw.Quantity));
                        AssertDrawsWithinRemaining(facts.ReservedAllocations, record.Draws);
                    }
                },
                iter: Iterations);
    }

    [Fact]
    public async Task PackAsync_RetryOfAnyAcceptedPackWithTheSameKey_TransfersAndDrawsDownOnlyOnceAsync()
    {
        await Gen.Select(Gen.Int[1, 10], Gen.Int[0, 5]).SampleAsync(
            async sample =>
            {
                (int quantity, int surplus) = sample;
                var allocation = new PackableAllocation(Guid.NewGuid(), null, quantity + surplus, 0, s_now);
                var harness = new PackHarness(Facts(quantity + surplus, 0, quantity + surplus, TrackingMode.Quantity, [allocation]));

                Result<Guid> first = await harness.PackAsync(quantity, "key-1", []);
                Result<Guid> retry = await harness.PackAsync(quantity, "key-1", []);

                Assert.True(first.IsSuccess);
                Assert.Equal(first.Value, retry.Value);
                Assert.Single(harness.Stock.Transfers);
                Assert.Single(harness.Store.Packs);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task PackAsync_AnySerializedPieces_DrawsEachPieceFromItsOwnAllocationOrThePoolOnceAsync()
    {
        await Gen.Select(Gen.Bool.List[1, 6], Gen.Int[0, 6], Gen.Int[0, 12], Gen.Int[0, 8]).SampleAsync(
            async sample =>
            {
                (List<bool> ownAllocation, int poolQuantity, int workshop, int plannedSurplus) = sample;
                Guid[] pieceIds = [.. ownAllocation.Select(_ => Guid.NewGuid())];
                var reserved = new List<PackableAllocation>();
                for (int index = 0; index < pieceIds.Length; index++)
                {
                    if (ownAllocation[index])
                    {
                        reserved.Add(new PackableAllocation(Guid.NewGuid(), pieceIds[index], 1, 0, s_now));
                    }
                }

                reserved.Add(new PackableAllocation(Guid.NewGuid(), null, poolQuantity, 0, s_now.AddMinutes(1)));
                int quantity = pieceIds.Length;
                int ownCount = ownAllocation.Count(own => own);
                var harness = new PackHarness(Facts(quantity + plannedSurplus, 0, workshop, TrackingMode.Serialized, reserved));

                Result<Guid> result = await harness.PackAsync(quantity, "key-1", pieceIds);

                bool covered = quantity - ownCount <= poolQuantity;
                if (covered && quantity <= workshop)
                {
                    Assert.True(result.IsSuccess);
                    TransferStockRequest transfer = Assert.Single(harness.Stock.Transfers);
                    Assert.Equal(pieceIds.Order(), transfer.Lines.Select(line => line.PieceId!.Value).Order());
                    Assert.All(transfer.Lines, line => Assert.Equal(1, line.Quantity));
                    PackRecord record = Assert.Single(harness.Store.Packs);
                    Assert.Equal(quantity, record.Draws.Sum(draw => draw.Quantity));
                    AssertDrawsWithinRemaining(reserved, record.Draws);
                    foreach (AllocationDraw draw in record.Draws)
                    {
                        PackableAllocation source = reserved.Single(allocation => allocation.AllocationId == draw.AllocationId);
                        Assert.True(source.PieceId is null || draw.Quantity == 1);
                    }
                }
                else
                {
                    Assert.True(result.IsFailure);
                    AssertNothingWritten(harness);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Plan_AnyReservedAllocations_DrawsExactlyTheRequestedQuantityWithinEachRemainderOrFails()
    {
        Gen.Select(
                Gen.Select(Gen.Int[0, 6], Gen.Int[0, 6], Gen.Bool, (allocated, fulfilled, isPiece) => (allocated, fulfilled, isPiece)).List[0, 5],
                Gen.Int[0, 5],
                Gen.Int[1, 10])
            .Sample(
                sample =>
                {
                    (List<(int Allocated, int Fulfilled, bool IsPiece)> specs, int pieceCount, int quantity) = sample;
                    Guid[] pieceIds = [.. Enumerable.Range(0, pieceCount).Select(_ => Guid.NewGuid())];
                    PackableAllocation[] reserved =
                    [
                        .. specs.Select((spec, index) => new PackableAllocation(
                            Guid.NewGuid(),
                            spec.IsPiece && pieceCount > 0 ? pieceIds[index % pieceCount] : null,
                            spec.Allocated,
                            Math.Min(spec.Fulfilled, spec.Allocated),
                            s_now.AddMinutes(index))),
                    ];
                    int requested = pieceCount > 0 ? pieceCount : quantity;

                    int coverable = PackAllocationPlanner.CalculateCoverable(reserved, pieceIds, requested);
                    Result<IReadOnlyList<AllocationDraw>> plan = PackAllocationPlanner.Plan(reserved, pieceIds, requested);

                    Assert.InRange(coverable, 0, requested);
                    if (coverable < requested)
                    {
                        Assert.Equal(ErrorCode.AllocationExceedsAvailability, plan.Error.Code);
                        return;
                    }

                    Assert.True(plan.IsSuccess);
                    Assert.Equal(requested, plan.Value.Sum(draw => draw.Quantity));
                    Assert.Equal(plan.Value.Count, plan.Value.Select(draw => draw.AllocationId).Distinct().Count());
                    AssertDrawsWithinRemaining(reserved, plan.Value);
                },
                iter: Iterations);
    }

    // ---- Property 36: cancel releases allocations and never alters Event Location stock ----

    [Fact]
    public async Task CancelAsync_AnyEventAndHeldStock_ReleasesOnceReportsExactlyTheHeldStockAndKeepsItAsync()
    {
        await Gen.Select(
                Gen.OneOfConst(EventStatus.Planned, EventStatus.Applied, EventStatus.Accepted, EventStatus.InProgress),
                Gen.Int[1, 9].List[0, 4])
            .SampleAsync(
                async sample =>
                {
                    (EventStatus status, List<int> heldQuantities) = sample;
                    var events = new FakeEventStatusStore();
                    var stock = new FakeEventStockStore
                    {
                        Context = new EventStockContext(status, s_version, s_eventLocation, s_workshop),
                    };
                    stock.Stock.AddRange(heldQuantities.Select(quantity => new EventStockLine
                    {
                        VariantId = Guid.NewGuid(),
                        TrackingMode = TrackingMode.Quantity,
                        Quantity = quantity,
                        PieceIds = [],
                    }));
                    EventStockLine[] heldBefore = [.. stock.Stock];
                    var useCase = new CancelEventUseCase(
                        events,
                        stock,
                        new RollbackRecordingRunner(),
                        new IdempotencyPipeline(new StockTestIdempotencyStore()),
                        new StockTestClock(s_now));

                    Result<EventCancellationOutcome> result = await useCase.CancelAsync(
                        new CancelEventRequest(s_eventId),
                        "key-1",
                        s_owner,
                        CancellationToken.None);

                    Assert.True(result.IsSuccess);
                    Assert.Equal(1, stock.Released);
                    Assert.Equal(heldBefore, stock.Stock);
                    if (heldBefore.Length == 0)
                    {
                        Assert.True(result.Value.IsCanceled);
                        Assert.Equal(EventStatus.Canceled, Assert.Single(events.StatusChanges).Record.Status);
                    }
                    else
                    {
                        Assert.False(result.Value.IsCanceled);
                        Assert.Empty(events.StatusChanges);
                        Assert.Equal(
                            heldBefore.Select(line => (line.VariantId, line.Quantity)),
                            result.Value.StockToReturn.Select(line => (line.VariantId, line.Quantity)));
                    }
                },
                iter: Iterations);
    }

    [Fact]
    public async Task CancelAsync_AnyFinalEvent_ReleasesNothingAndChangesNothingAsync()
    {
        await Gen.OneOfConst(EventStatus.Closed, EventStatus.Canceled).SampleAsync(
            async status =>
            {
                var events = new FakeEventStatusStore();
                var stock = new FakeEventStockStore
                {
                    Context = new EventStockContext(status, s_version, s_eventLocation, s_workshop),
                };
                var useCase = new CancelEventUseCase(
                    events,
                    stock,
                    new RollbackRecordingRunner(),
                    new IdempotencyPipeline(new StockTestIdempotencyStore()),
                    new StockTestClock(s_now));

                Result<EventCancellationOutcome> result = await useCase.CancelAsync(
                    new CancelEventRequest(s_eventId),
                    "key-1",
                    s_owner,
                    CancellationToken.None);

                Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
                Assert.Equal(0, stock.Released);
                Assert.Empty(events.StatusChanges);
            },
            iter: Iterations);
    }

    private static PackFacts Facts(
        int planned,
        int packed,
        int workshop,
        TrackingMode trackingMode,
        IReadOnlyList<PackableAllocation> reserved) =>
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
            Variant = new PackVariantFacts(true, trackingMode),
            WorkshopQuantity = workshop,
            ReservedAllocations = reserved,
        };

    private static void AssertNothingWritten(PackHarness harness)
    {
        Assert.Empty(harness.Stock.Transfers);
        Assert.Empty(harness.Store.Packs);
    }

    private static void AssertDrawsWithinRemaining(IReadOnlyCollection<PackableAllocation> reserved, IReadOnlyList<AllocationDraw> draws)
    {
        Assert.All(draws, draw =>
        {
            PackableAllocation source = Assert.Single(reserved, allocation => allocation.AllocationId == draw.AllocationId);
            Assert.InRange(draw.Quantity, 1, source.RemainingQuantity);
        });
    }

    private sealed class PackHarness
    {
        public PackHarness(PackFacts facts)
        {
            Store = new FakePackingStore { Facts = facts };
            UseCase = new PackEventItemUseCase(
                Store,
                Stock,
                new RollbackRecordingRunner(),
                new IdempotencyPipeline(new StockTestIdempotencyStore()),
                new StockTestClock(s_now));
        }

        public FakePackingStore Store { get; }

        public RecordingStockCommandService Stock { get; } = new();

        public PackEventItemUseCase UseCase { get; }

        public Task<Result<Guid>> PackAsync(int quantity, string key, IReadOnlyList<Guid> pieceIds) =>
            UseCase.PackAsync(new PackItemRequest(s_itemId, quantity, pieceIds), key, s_staff, CancellationToken.None);
    }
}
