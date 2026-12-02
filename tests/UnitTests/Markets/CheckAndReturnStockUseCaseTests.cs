using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="CheckPackingItemUseCase"/> and <see cref="ReturnEventStockUseCase"/>: a checklist command
/// records line state only, and a return moves stock back under a key, refusing more than the Event Location holds
/// (requirements 8.1, 8.5 to 8.8).
/// </summary>
public sealed class CheckAndReturnStockUseCaseTests
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] s_version = [1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_eventId = Guid.NewGuid();
    private static readonly Guid s_workshop = Guid.NewGuid();
    private static readonly Guid s_eventLocation = Guid.NewGuid();

    [Fact]
    public async Task CheckAsync_ProductLine_RecordsTheStateAndNothingElseAsync()
    {
        var store = new FakePackingStore { Snapshot = new PackingItemSnapshot(PackingItemKind.Product, s_version) };
        var useCase = new CheckPackingItemUseCase(store, new StockTestClock(s_now));

        Result<byte[]> result = await useCase.CheckAsync(
            new CheckPackingItemRequest(Guid.NewGuid(), ETag.Encode(s_version), true, null),
            s_staff,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        (PackingCheckRecord record, byte[] expected) = Assert.Single(store.Checks);
        Assert.True(record.IsChecked);
        Assert.Null(record.PackedQuantity);
        Assert.Equal(s_version, expected);
        Assert.Empty(store.Packs);
    }

    [Fact]
    public async Task CheckAsync_ConsumableLine_RecordsThePackedQuantityOnTheItemAsync()
    {
        var store = new FakePackingStore { Snapshot = new PackingItemSnapshot(PackingItemKind.Consumable, s_version) };
        var useCase = new CheckPackingItemUseCase(store, new StockTestClock(s_now));

        Result<byte[]> result = await useCase.CheckAsync(
            new CheckPackingItemRequest(Guid.NewGuid(), ETag.Encode(s_version), true, 7),
            s_staff,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(7, Assert.Single(store.Checks).Record.PackedQuantity);
    }

    [Theory]
    [InlineData(PackingItemKind.Product)]
    [InlineData(PackingItemKind.Equipment)]
    public async Task CheckAsync_PackedQuantityOnAProductOrEquipmentLine_IsRejectedAsync(PackingItemKind kind)
    {
        var store = new FakePackingStore { Snapshot = new PackingItemSnapshot(kind, s_version) };
        var useCase = new CheckPackingItemUseCase(store, new StockTestClock(s_now));

        Result<byte[]> result = await useCase.CheckAsync(
            new CheckPackingItemRequest(Guid.NewGuid(), ETag.Encode(s_version), true, 3),
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(store.Checks);
    }

    [Fact]
    public async Task CheckAsync_StaleOrUnreadableVersionOrUnknownItem_IsRefusedAsync()
    {
        var store = new FakePackingStore { Snapshot = new PackingItemSnapshot(PackingItemKind.Equipment, s_version) };
        var useCase = new CheckPackingItemUseCase(store, new StockTestClock(s_now));

        Result<byte[]> stale = await useCase.CheckAsync(
            new CheckPackingItemRequest(Guid.NewGuid(), ETag.Encode([9, 9, 9, 9, 9, 9, 9, 9]), true, null),
            s_staff,
            CancellationToken.None);
        Result<byte[]> unreadable = await useCase.CheckAsync(
            new CheckPackingItemRequest(Guid.NewGuid(), "not-a-token", true, null),
            s_staff,
            CancellationToken.None);
        store.Snapshot = null;
        Result<byte[]> missing = await useCase.CheckAsync(
            new CheckPackingItemRequest(Guid.NewGuid(), ETag.Encode(s_version), true, null),
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
        Assert.Equal(ErrorCode.StaleVersion, unreadable.Error.Code);
        Assert.Equal(ErrorCode.NotFound, missing.Error.Code);
        Assert.Empty(store.Checks);
    }

    [Fact]
    public async Task ReturnAsync_PartialQuantity_TransfersFromTheEventLocationToTheWorkshopAsync()
    {
        ReturnHarness harness = ReturnHarness.WithEvent();

        Result<Guid> result = await harness.ReturnAsync("k1", quantity: 2);

        Assert.True(result.IsSuccess);
        TransferStockRequest transfer = Assert.Single(harness.Stock.Transfers);
        Assert.Equal(s_eventLocation, transfer.SourceLocationId);
        Assert.Equal(s_workshop, transfer.DestinationLocationId);
        Assert.Equal(2, Assert.Single(transfer.Lines).Quantity);
    }

    [Fact]
    public async Task ReturnAsync_MoreThanTheEventLocationHolds_IsRejectedAndRepliedOnRetryAsync()
    {
        ReturnHarness harness = ReturnHarness.WithEvent();
        harness.Stock.TransferFailure = ErrorCode.InsufficientStock;

        Result<Guid> first = await harness.ReturnAsync("k1", quantity: 50);
        harness.Stock.TransferFailure = null;
        Result<Guid> retry = await harness.ReturnAsync("k1", quantity: 50);

        Assert.Equal(ErrorCode.InsufficientStock, first.Error.Code);
        Assert.Equal(ErrorCode.InsufficientStock, retry.Error.Code);
        Assert.Empty(harness.Stock.Transfers);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task ReturnAsync_RetryWithTheSameKeyAndPayload_ReplaysWithoutASecondTransferAsync()
    {
        ReturnHarness harness = ReturnHarness.WithEvent();

        Result<Guid> first = await harness.ReturnAsync("k1", quantity: 2);
        Result<Guid> retry = await harness.ReturnAsync("k1", quantity: 2);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Stock.Transfers);
    }

    [Fact]
    public async Task ReturnAsync_InvalidRequestsAndUnknownEvent_AreRefusedAsync()
    {
        ReturnHarness harness = ReturnHarness.WithEvent();

        Result<Guid> noKey = await harness.ReturnAsync(null, quantity: 1);
        Result<Guid> zero = await harness.ReturnAsync("k1", quantity: 0);
        Result<Guid> noLines = await harness.UseCase.ReturnAsync(
            new ReturnEventStockRequest(Guid.NewGuid(), []),
            "k2",
            s_staff,
            CancellationToken.None);
        harness.Store.Context = null;
        Result<Guid> unknown = await harness.ReturnAsync("k3", quantity: 1);

        Assert.Equal(ErrorCode.Validation, noKey.Error.Code);
        Assert.Equal(ErrorCode.Validation, zero.Error.Code);
        Assert.Equal(ErrorCode.Validation, noLines.Error.Code);
        Assert.Equal(ErrorCode.NotFound, unknown.Error.Code);
        Assert.Empty(harness.Stock.Transfers);
    }

    private sealed class ReturnHarness
    {
        private ReturnHarness()
        {
            UseCase = new ReturnEventStockUseCase(Store, Stock, Runner, new IdempotencyPipeline(new StockTestIdempotencyStore()));
        }

        public FakeEventStockStore Store { get; } = new();

        public RecordingStockCommandService Stock { get; } = new();

        public RollbackRecordingRunner Runner { get; } = new();

        public ReturnEventStockUseCase UseCase { get; }

        public static ReturnHarness WithEvent()
        {
            var harness = new ReturnHarness();
            harness.Store.Context = new EventStockContext(EventStatus.InProgress, s_version, s_eventLocation, s_workshop);
            return harness;
        }

        public Task<Result<Guid>> ReturnAsync(string? key, int quantity) =>
            UseCase.ReturnAsync(
                new ReturnEventStockRequest(
                    s_eventId,
                    [new StockLineRequest { VariantId = s_variantId, Quantity = quantity }]),
                key,
                s_staff,
                CancellationToken.None);
    }
}
