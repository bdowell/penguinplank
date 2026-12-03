using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Property 32 (requirements 7.1, 7.3, 7.4, 7.5): over any sequence of allocation requests for one variant, a request
/// is accepted if and only if the running total of active allocations stays within the available stock, and for a
/// serialized variant a piece is allocated at most once and never when sold. A refused request changes nothing.
/// Property 33 (requirement 7.8): releasing a Reserved allocation makes exactly its quantity available again.
/// Both drive <see cref="CreateAllocationUseCase"/> and <see cref="ReleaseAllocationUseCase"/> over a
/// <see cref="StatefulAllocationStore"/>. Neither use case has a stock command service dependency, so no allocation
/// or release can write a ledger entry; the store's Workshop quantity is read-only and the tests assert it is unchanged.
/// </summary>
public class AllocationPropertyTests
{
    private const int Iterations = 1000;
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] s_rowVersion = [1, 2, 3, 4, 5, 6, 7, 8];

    private static readonly Gen<List<int>> s_genQuantities = Gen.Int[1, 12].List[1, 10];

    [Fact]
    public async Task CreateAsync_AnySequenceOfRequests_AcceptsExactlyWhileTheRunningTotalFitsTheAvailableStockAsync()
    {
        await Gen.Select(Gen.Int[0, 30], s_genQuantities, Gen.Int[1, 3]).SampleAsync(
            async sample =>
            {
                (int workshopQuantity, List<int> quantities, int eventCount) = sample;
                var store = new StatefulAllocationStore(workshopQuantity, TrackingMode.Quantity);
                CreateAllocationUseCase useCase = CreateUseCase(store);
                Guid[] events = [.. Enumerable.Range(0, eventCount).Select(_ => Guid.NewGuid())];
                var variantId = Guid.NewGuid();

                for (int index = 0; index < quantities.Count; index++)
                {
                    int quantity = quantities[index];
                    int availableBefore = store.AvailableQuantity;
                    int allocationsBefore = store.Allocations.Count;
                    var request = new CreateAllocationRequest(events[index % eventCount], variantId, null, quantity);

                    Result<Guid> result = await useCase.CreateAsync(request, "key-" + index, s_owner, CancellationToken.None);

                    if (quantity <= availableBefore)
                    {
                        Assert.True(result.IsSuccess);
                        Assert.Equal(allocationsBefore + 1, store.Allocations.Count);
                        Assert.Equal(AllocationState.Reserved, store.Allocations[^1].State);
                        Assert.Equal(availableBefore - quantity, store.AvailableQuantity);
                    }
                    else
                    {
                        Assert.Equal(ErrorCode.AllocationExceedsAvailability, result.Error.Code);
                        Assert.Equal(allocationsBefore, store.Allocations.Count);
                        Assert.Equal(availableBefore, store.AvailableQuantity);
                    }

                    Assert.InRange(store.ReservedQuantity, 0, workshopQuantity);
                }

                Assert.Equal(workshopQuantity, store.WorkshopQuantity);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CreateAsync_AnySequenceOfPieceRequests_AllocatesEachUnsoldPieceAtMostOnceAsync()
    {
        await Gen.Select(Gen.Bool.List[1, 5], Gen.Int[0, 4].List[1, 12]).SampleAsync(
            async sample =>
            {
                (List<bool> soldFlags, List<int> pieceChoices) = sample;
                var variantId = Guid.NewGuid();
                var store = new StatefulAllocationStore(soldFlags.Count, TrackingMode.Serialized);
                Guid[] pieceIds = [.. soldFlags.Select(_ => Guid.NewGuid())];
                for (int index = 0; index < pieceIds.Length; index++)
                {
                    store.AddPiece(pieceIds[index], variantId, soldFlags[index]);
                }

                CreateAllocationUseCase useCase = CreateUseCase(store);

                for (int attempt = 0; attempt < pieceChoices.Count; attempt++)
                {
                    int pieceIndex = pieceChoices[attempt] % pieceIds.Length;
                    Guid pieceId = pieceIds[pieceIndex];
                    bool alreadyAllocated = store.Allocations.Any(allocation => allocation.PieceId == pieceId);
                    int allocationsBefore = store.Allocations.Count;

                    Result<Guid> result = await useCase.CreateAsync(
                        new CreateAllocationRequest(Guid.NewGuid(), variantId, pieceId, 1),
                        "key-" + attempt,
                        s_owner,
                        CancellationToken.None);

                    if (soldFlags[pieceIndex] || alreadyAllocated)
                    {
                        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
                        Assert.Equal(allocationsBefore, store.Allocations.Count);
                    }
                    else
                    {
                        Assert.True(result.IsSuccess);
                        Assert.Equal(allocationsBefore + 1, store.Allocations.Count);
                    }
                }

                Assert.All(
                    pieceIds,
                    pieceId => Assert.True(store.Allocations.Count(allocation => allocation.PieceId == pieceId) <= 1));
                Assert.DoesNotContain(
                    store.Allocations,
                    allocation => soldFlags[Array.IndexOf(pieceIds, allocation.PieceId!.Value)]);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CreateAsync_AnyRequestWithANonPositiveQuantity_IsRefusedAndStoresNothingAsync()
    {
        await Gen.Select(Gen.Int[0, 30], Gen.Int[-50, 0]).SampleAsync(
            async sample =>
            {
                (int workshopQuantity, int quantity) = sample;
                var store = new StatefulAllocationStore(workshopQuantity, TrackingMode.Quantity);

                Result<Guid> result = await CreateUseCase(store).CreateAsync(
                    new CreateAllocationRequest(Guid.NewGuid(), Guid.NewGuid(), null, quantity),
                    "key-1",
                    s_owner,
                    CancellationToken.None);

                Assert.Equal(ErrorCode.Validation, result.Error.Code);
                Assert.Empty(store.Allocations);
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateWithinAvailableStock_AnyQuantities_AcceptsExactlyWhenTheTotalFits()
    {
        Gen.Select(Gen.Int[-5, 100], Gen.Int[0, 100], Gen.Int[0, 100]).Sample(
            sample =>
            {
                (int requested, int available, int alreadyAllocated) = sample;

                Result result = AllocationAvailabilityPolicy.ValidateWithinAvailableStock(requested, available, alreadyAllocated);

                if (requested <= 0)
                {
                    return result.Error.Code == ErrorCode.Validation;
                }

                return result.IsSuccess == (requested + alreadyAllocated <= available)
                    && (result.IsSuccess || result.Error.Code == ErrorCode.AllocationExceedsAvailability);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task ReleaseAsync_AnyReservedAllocation_RestoresExactlyItsQuantityToAvailableStockAsync()
    {
        await Gen.Select(Gen.Int[1, 40], s_genQuantities, Gen.Int[0, 9]).SampleAsync(
            async sample =>
            {
                (int extraStock, List<int> quantities, int releaseChoice) = sample;
                int workshopQuantity = quantities.Sum() + extraStock;
                var store = new StatefulAllocationStore(workshopQuantity, TrackingMode.Quantity);
                CreateAllocationUseCase create = CreateUseCase(store);
                var release = new ReleaseAllocationUseCase(store, new StockTestClock(s_now));
                var variantId = Guid.NewGuid();
                for (int index = 0; index < quantities.Count; index++)
                {
                    Result<Guid> created = await create.CreateAsync(
                        new CreateAllocationRequest(Guid.NewGuid(), variantId, null, quantities[index]),
                        "key-" + index,
                        s_owner,
                        CancellationToken.None);
                    Assert.True(created.IsSuccess);
                }

                StatefulAllocationStore.StoredAllocation target = store.Allocations[releaseChoice % store.Allocations.Count];
                int availableBefore = store.AvailableQuantity;
                int othersReserved = store.ReservedQuantity - target.Quantity;

                Result<byte[]> released = await release.ReleaseAsync(
                    new ReleaseAllocationRequest(target.AllocationId, ETag.Encode(s_rowVersion)),
                    s_owner,
                    CancellationToken.None);

                Assert.True(released.IsSuccess);
                Assert.Equal(AllocationState.Released, target.State);
                Assert.Equal(availableBefore + target.Quantity, store.AvailableQuantity);
                Assert.Equal(othersReserved, store.ReservedQuantity);
                Assert.Equal(workshopQuantity, store.WorkshopQuantity);

                // The released quantity can be reserved again, and nothing more than it.
                Result<Guid> reserveAgain = await create.CreateAsync(
                    new CreateAllocationRequest(Guid.NewGuid(), variantId, null, store.AvailableQuantity + 1),
                    "key-again",
                    s_owner,
                    CancellationToken.None);
                Assert.Equal(ErrorCode.AllocationExceedsAvailability, reserveAgain.Error.Code);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task ReleaseAsync_AnyAllocationReleasedTwice_RefusesTheSecondReleaseAndChangesNothingAsync()
    {
        await Gen.Int[1, 20].SampleAsync(
            async quantity =>
            {
                var store = new StatefulAllocationStore(quantity + 5, TrackingMode.Quantity);
                var release = new ReleaseAllocationUseCase(store, new StockTestClock(s_now));
                Result<Guid> created = await CreateUseCase(store).CreateAsync(
                    new CreateAllocationRequest(Guid.NewGuid(), Guid.NewGuid(), null, quantity),
                    "key-1",
                    s_owner,
                    CancellationToken.None);
                var request = new ReleaseAllocationRequest(created.Value, ETag.Encode(s_rowVersion));
                await release.ReleaseAsync(request, s_owner, CancellationToken.None);
                int availableAfterFirst = store.AvailableQuantity;

                Result<byte[]> second = await release.ReleaseAsync(request, s_owner, CancellationToken.None);

                Assert.Equal(ErrorCode.IllegalStateTransition, second.Error.Code);
                Assert.Equal(availableAfterFirst, store.AvailableQuantity);
                Assert.Equal(quantity + 5, store.AvailableQuantity);
            },
            iter: Iterations);
    }

    private static CreateAllocationUseCase CreateUseCase(StatefulAllocationStore store) =>
        new(
            store,
            new RollbackRecordingRunner(),
            new IdempotencyPipeline(new StockTestIdempotencyStore()),
            new GuidIdentifierGenerator(),
            new StockTestClock(s_now));
}
