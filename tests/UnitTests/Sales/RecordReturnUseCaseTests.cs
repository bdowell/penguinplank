using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;
using UnitTests.Markets;

namespace UnitTests.Sales;

/// <summary>
/// Unit tests for <see cref="RecordReturnUseCase"/>: validation before any write, the cumulative quantity decision,
/// where each disposition sends the stock, the serialized piece change, idempotent replay and conflict, and rollback of
/// a failed return (requirements 10.1 to 10.7, 10.13).
/// </summary>
public sealed class RecordReturnUseCaseTests
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly Guid s_saleId = Guid.NewGuid();
    private static readonly Guid s_saleLineId = Guid.NewGuid();
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_pieceId = Guid.NewGuid();
    private static readonly Guid s_workshop = Guid.NewGuid();
    private static readonly Guid s_quarantine = Guid.NewGuid();
    private static readonly DateTimeOffset s_now = new(2026, 6, 1, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RecordAsync_Restock_AddsTheQuantityToTheSelectedLocationAsync()
    {
        Harness harness = new();

        Result<Guid> result = await harness.RecordAsync("k1", Request(quantity: 2, refund: 20.005m));

        Assert.True(result.IsSuccess);
        ReturnMovementRequest movement = Assert.Single(harness.Stock.Returns);
        Assert.Equal(s_saleId, movement.SaleId);
        Assert.Equal(s_workshop, movement.DestinationLocationId);
        StockLineRequest line = Assert.Single(movement.Lines);
        Assert.Equal((s_variantId, 2), (line.VariantId, line.Quantity));
        NewSaleReturnRecord saved = Assert.Single(harness.Store.Saved);
        Assert.Equal(ReturnDisposition.Restock, saved.Disposition);
        Assert.Equal(20.01m, saved.RefundAmount);
        Assert.Equal(harness.Stock.MovementId, saved.CompensatingMovementId);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7)), saved.ReturnDate);
        Assert.Equal(1, harness.Runner.Committed);
        Assert.Empty(harness.Store.EndedPieces);
    }

    [Fact]
    public async Task RecordAsync_Quarantine_AddsTheQuantityToTheQuarantineLocationOnlyAsync()
    {
        Harness harness = new();

        Result<Guid> result = await harness.RecordAsync("k1", Request(disposition: "Quarantine", locationId: null));

        Assert.True(result.IsSuccess);
        Assert.Equal(s_quarantine, Assert.Single(harness.Stock.Returns).DestinationLocationId);
        Assert.Equal(ReturnDisposition.Quarantine, Assert.Single(harness.Store.Saved).Disposition);
    }

    [Fact]
    public async Task RecordAsync_ScrapWithAReason_RecordsTheReturnAndMovesNoStockAsync()
    {
        Harness harness = new();

        Result<Guid> result = await harness.RecordAsync(
            "k1",
            Request(disposition: "Scrap", locationId: null, reason: "  Cracked in transit "));

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Stock.Returns);
        NewSaleReturnRecord saved = Assert.Single(harness.Store.Saved);
        Assert.Equal(ReturnDisposition.Scrap, saved.Disposition);
        Assert.Equal("Cracked in transit", saved.Reason);
        Assert.Null(saved.CompensatingMovementId);
    }

    [Fact]
    public async Task RecordAsync_RestockedSerializedPiece_EndsItsSoldDispositionBeforeTheMovementAsync()
    {
        Harness harness = new();
        harness.Store.Line = Line(sold: 1, returned: 0, pieceId: s_pieceId, pieceDisposition: SaleDisposition.Sold);

        Result<Guid> result = await harness.RecordAsync("k1", Request(quantity: 1));

        Assert.True(result.IsSuccess);
        Assert.Equal([s_pieceId], harness.Store.EndedPieces);
        Assert.Equal(s_pieceId, Assert.Single(Assert.Single(harness.Stock.Returns).Lines).PieceId);
        Assert.Equal(["end-sold", "movement"], harness.Order);
    }

    [Theory]
    [InlineData("Quarantine")]
    [InlineData("Scrap")]
    public async Task RecordAsync_QuarantinedOrScrappedSerializedPiece_StaysSoldAsync(string disposition)
    {
        Harness harness = new();
        harness.Store.Line = Line(sold: 1, returned: 0, pieceId: s_pieceId, pieceDisposition: SaleDisposition.Sold);

        Result<Guid> result = await harness.RecordAsync(
            "k1",
            Request(quantity: 1, disposition: disposition, locationId: null, reason: "damaged"));

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Store.EndedPieces);
    }

    [Fact]
    public async Task RecordAsync_SerializedPieceNotSold_IsRefusedAsync()
    {
        Harness harness = new();
        harness.Store.Line = Line(sold: 1, returned: 0, pieceId: s_pieceId, pieceDisposition: SaleDisposition.Returned);

        Result<Guid> result = await harness.RecordAsync("k1", Request(quantity: 1));

        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
        Assert.Empty(harness.Stock.Returns);
        Assert.Empty(harness.Store.Saved);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Theory]
    [InlineData(3, 0, 4)]
    [InlineData(3, 2, 2)]
    [InlineData(3, 3, 1)]
    public async Task RecordAsync_CumulativeReturnsAboveTheSoldQuantity_AreRefusedWithoutWritingAsync(int sold, int returned, int requested)
    {
        Harness harness = new();
        harness.Store.Line = Line(sold, returned);

        Result<Guid> result = await harness.RecordAsync("k1", Request(quantity: requested));

        Assert.Equal(ErrorCode.ReturnExceedsSoldQuantity, result.Error.Code);
        Assert.Empty(harness.Stock.Returns);
        Assert.Empty(harness.Store.Saved);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task RecordAsync_SaleAlreadyReversed_IsRefusedWithoutWritingAsync()
    {
        Harness harness = new();
        harness.Store.Line = Line(sold: 5, returned: 0) with { SaleIsReversed = true };

        Result<Guid> result = await harness.RecordAsync("k1", Request(quantity: 1));

        Assert.Equal(ErrorCode.SaleAlreadyReversed, result.Error.Code);
        Assert.Empty(harness.Stock.Returns);
        Assert.Empty(harness.Store.Saved);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task RecordAsync_ReturnUpToTheRemainingQuantity_SucceedsAsync()
    {
        Harness harness = new();
        harness.Store.Line = Line(sold: 5, returned: 3);

        Result<Guid> result = await harness.RecordAsync("k1", Request(quantity: 2));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task RecordAsync_UnknownSaleLine_ReturnsNotFoundAsync()
    {
        Harness harness = new();
        harness.Store.Line = null;

        Result<Guid> result = await harness.RecordAsync("k1", Request());

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task RecordAsync_RestockToUnknownOrQuarantineLocation_IsRefusedAsync()
    {
        Harness harness = new();
        harness.Store.Locations[s_quarantine] = new ReturnLocationFacts(LocationType.Quarantine);

        Result<Guid> unknown = await harness.RecordAsync("k1", Request(locationId: Guid.NewGuid()));
        Result<Guid> quarantine = await harness.RecordAsync("k2", Request(locationId: s_quarantine));

        Assert.Equal(ErrorCode.NotFound, unknown.Error.Code);
        Assert.Equal(ErrorCode.Validation, quarantine.Error.Code);
        Assert.Empty(harness.Stock.Returns);
    }

    [Fact]
    public async Task RecordAsync_NoQuarantineLocation_ReturnsNotFoundAsync()
    {
        Harness harness = new();
        harness.Store.QuarantineLocationId = null;

        Result<Guid> result = await harness.RecordAsync("k1", Request(disposition: "Quarantine", locationId: null));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Empty(harness.Stock.Returns);
    }

    [Fact]
    public async Task RecordAsync_StockCommandFails_RollsBackAndWritesNoReturnAsync()
    {
        Harness harness = new();
        harness.Stock.Failure = ErrorCode.ArchivedRecord;

        Result<Guid> result = await harness.RecordAsync("k1", Request());

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task RecordAsync_PieceNoLongerSoldAtTheConditionalUpdate_IsRefusedWithoutAMovementAsync()
    {
        Harness harness = new();
        harness.Store.Line = Line(sold: 1, returned: 0, pieceId: s_pieceId, pieceDisposition: SaleDisposition.Sold);
        harness.Store.EndSoldFails = true;

        Result<Guid> result = await harness.RecordAsync("k1", Request(quantity: 1));

        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
        Assert.Empty(harness.Stock.Returns);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task RecordAsync_RetryWithTheSameKeyAndPayload_ReplaysTheSameReturnWithoutASecondWriteAsync()
    {
        Harness harness = new();

        Result<Guid> first = await harness.RecordAsync("k1", Request());
        Result<Guid> retry = await harness.RecordAsync("k1", Request());

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Stock.Returns);
        Assert.Single(harness.Store.Saved);
    }

    [Fact]
    public async Task RecordAsync_RejectedReturn_IsRepliedOnRetryAsync()
    {
        Harness harness = new();
        harness.Store.Line = Line(sold: 1, returned: 1);

        Result<Guid> first = await harness.RecordAsync("k1", Request(quantity: 1));
        harness.Store.Line = Line(sold: 5, returned: 0);
        Result<Guid> retry = await harness.RecordAsync("k1", Request(quantity: 1));

        Assert.Equal(ErrorCode.ReturnExceedsSoldQuantity, first.Error.Code);
        Assert.Equal(ErrorCode.ReturnExceedsSoldQuantity, retry.Error.Code);
        Assert.Empty(harness.Store.Saved);
        Assert.Equal(1, harness.Store.Reads);
    }

    [Fact]
    public async Task RecordAsync_SameKeyWithChangedPayload_ReturnsIdempotencyConflictAsync()
    {
        Harness harness = new();
        await harness.RecordAsync("k1", Request(quantity: 1));

        Result<Guid> changed = await harness.RecordAsync("k1", Request(quantity: 2));

        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Single(harness.Store.Saved);
    }

    [Fact]
    public async Task RecordAsync_MissingKey_IsRefusedBeforeAnyWorkAsync()
    {
        Harness harness = new();

        Result<Guid> none = await harness.RecordAsync(null, Request());
        Result<Guid> blank = await harness.RecordAsync("  ", Request());
        Result<Guid> tooLong = await harness.RecordAsync(new string('k', IdempotencyKey.MaxLength + 1), Request());

        Assert.Equal(ErrorCode.Validation, none.Error.Code);
        Assert.Equal(ErrorCode.Validation, blank.Error.Code);
        Assert.Equal(ErrorCode.Validation, tooLong.Error.Code);
        Assert.Equal(0, harness.Runner.Committed + harness.Runner.RolledBack);
    }

    [Fact]
    public async Task RecordAsync_InvalidRequests_AreRefusedBeforeTheStoreAndConsumeNoKeyAsync()
    {
        Harness harness = new();
        RecordReturnRequest[] invalid =
        [
            Request() with { SaleId = Guid.Empty },
            Request() with { SaleLineId = null },
            Request() with { SaleLineId = Guid.Empty },
            Request() with { Quantity = null },
            Request(quantity: 0),
            Request(quantity: -1),
            Request(refund: null),
            Request(refund: -0.01m),
            Request(disposition: null),
            Request(disposition: "Discard"),
            Request(noLocation: true),
            Request(disposition: "Quarantine", locationId: s_workshop),
            Request(disposition: "Scrap", locationId: null, reason: " "),
            Request(disposition: "Scrap", locationId: s_workshop, reason: "x"),
        ];

        foreach (RecordReturnRequest request in invalid)
        {
            Result<Guid> result = await harness.RecordAsync("k1", request);
            Assert.Equal(ErrorCode.Validation, result.Error.Code);
        }

        Assert.Equal(0, harness.Store.Reads);
        Assert.Equal(0, harness.Runner.Committed + harness.Runner.RolledBack);

        // The key was never consumed by a rejected request, so it can still record a valid return.
        Assert.True((await harness.RecordAsync("k1", Request())).IsSuccess);
    }

    private static RecordReturnRequest Request(
        int? quantity = 1,
        decimal? refund = 10m,
        string? disposition = "Restock",
        Guid? locationId = null,
        string? reason = null,
        bool noLocation = false) =>
        new()
        {
            SaleId = s_saleId,
            SaleLineId = s_saleLineId,
            Quantity = quantity,
            RefundAmount = refund,
            Disposition = disposition,
            LocationId = noLocation
                ? null
                : locationId ?? (string.Equals(disposition, "Restock", StringComparison.Ordinal) ? s_workshop : null),
            Reason = reason,
        };

    private static ReturnLineFacts Line(int sold, int returned, Guid? pieceId = null, SaleDisposition? pieceDisposition = null) =>
        new(s_saleLineId, s_variantId, pieceId, sold, returned, pieceDisposition);

    internal sealed class Harness
    {
        public Harness()
        {
            Store = new FakeReturnStore(Order);
            Stock = new FakeReturnStock(Order);
            Store.Locations[s_workshop] = new ReturnLocationFacts(LocationType.Workshop);
            UseCase = new RecordReturnUseCase(
                Store,
                Stock,
                Runner,
                new IdempotencyPipeline(new StockTestIdempotencyStore()),
                new StockTestClock(s_now),
                TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId));
        }

        public List<string> Order { get; } = [];

        public FakeReturnStore Store { get; }

        public FakeReturnStock Stock { get; }

        public RollbackRecordingRunner Runner { get; } = new();

        public RecordReturnUseCase UseCase { get; }

        public Task<Result<Guid>> RecordAsync(string? key, RecordReturnRequest request) =>
            UseCase.RecordAsync(request, key, s_staff, CancellationToken.None);
    }

    internal sealed class FakeReturnStore : ISaleReturnStore
    {
        private readonly List<string> _order;

        public FakeReturnStore(List<string> order)
        {
            _order = order;
        }

        public ReturnLineFacts? Line { get; set; } = RecordReturnUseCaseTests.Line(sold: 5, returned: 0);

        public Dictionary<Guid, ReturnLocationFacts> Locations { get; } = [];

        public Guid? QuarantineLocationId { get; set; } = s_quarantine;

        public bool EndSoldFails { get; set; }

        public int Reads { get; private set; }

        public List<Guid> EndedPieces { get; } = [];

        public List<NewSaleReturnRecord> Saved { get; } = [];

        public Task<ReturnLineFacts?> LockAndReadFactsAsync(Guid saleId, Guid saleLineId, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Line);
        }

        public Task<ReturnLocationFacts?> GetLocationAsync(Guid locationId, CancellationToken cancellationToken) =>
            Task.FromResult(Locations.TryGetValue(locationId, out ReturnLocationFacts? facts) ? facts : null);

        public Task<Guid?> GetQuarantineLocationIdAsync(CancellationToken cancellationToken) =>
            Task.FromResult(QuarantineLocationId);

        public Task<Result> EndSoldDispositionAsync(Guid pieceId, CancellationToken cancellationToken)
        {
            if (EndSoldFails)
            {
                return Task.FromResult(Result.Failure(ErrorCode.SerializedPieceUnavailable, "not sold"));
            }

            _order.Add("end-sold");
            EndedPieces.Add(pieceId);
            return Task.FromResult(Result.Success());
        }

        public Task<Guid> SaveReturnAsync(NewSaleReturnRecord record, CancellationToken cancellationToken)
        {
            Saved.Add(record);
            return Task.FromResult(Guid.NewGuid());
        }
    }

    internal sealed class FakeReturnStock : IStockCommandService
    {
        private readonly List<string> _order;

        public FakeReturnStock(List<string> order)
        {
            _order = order;
        }

        public Guid MovementId { get; } = Guid.NewGuid();

        public ErrorCode? Failure { get; set; }

        public List<ReturnMovementRequest> Returns { get; } = [];

        public Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken)
        {
            if (Failure is { } code)
            {
                return Task.FromResult(Result.Failure<Guid>(code, "refused"));
            }

            _order.Add("movement");
            Returns.Add(request);
            return Task.FromResult(Result.Success(MovementId));
        }

        public Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
