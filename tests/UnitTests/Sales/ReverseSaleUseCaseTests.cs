using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using UnitTests.Markets;

namespace UnitTests.Sales;

/// <summary>
/// Unit tests for <see cref="ReverseSaleUseCase"/>: the Owner-only rule, validation before any write, reversing only
/// the unreturned quantity back to the Location the sale consumed from, serialized pieces, the second-reversal
/// rejection, idempotent replay and conflict, and rollback of a failed reversal (requirements 10.8 to 10.13).
/// </summary>
public sealed class ReverseSaleUseCaseTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly Guid s_saleId = Guid.NewGuid();
    private static readonly Guid s_source = Guid.NewGuid();
    private static readonly Guid s_variantA = Guid.NewGuid();
    private static readonly Guid s_variantB = Guid.NewGuid();
    private static readonly Guid s_pieceId = Guid.NewGuid();
    private static readonly DateTimeOffset s_now = new(2026, 6, 1, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReverseAsync_PartiallyReturnedSale_PutsBackOnlyTheUnreturnedQuantityAtTheSourceLocationAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 5, returned: 2), Line(s_variantB, sold: 3, returned: 3), Line(s_variantB, sold: 1, returned: 0));

        Result<Guid> result = await harness.ReverseAsync("k1", Request(reason: "  Duplicate entry "), s_owner);

        Assert.True(result.IsSuccess);
        ReturnMovementRequest movement = Assert.Single(harness.Stock.Returns);
        Assert.Equal(s_saleId, movement.SaleId);
        Assert.Equal(s_source, movement.DestinationLocationId);
        Assert.Equal("Duplicate entry", movement.Reason);
        Assert.Equal([(s_variantA, 3), (s_variantB, 1)], movement.Lines.Select(line => (line.VariantId, line.Quantity)));
        NewSaleReversalRecord saved = Assert.Single(harness.Store.Saved);
        Assert.Equal(s_saleId, saved.OriginalSaleId);
        Assert.Equal(harness.Stock.MovementId, saved.CompensatingMovementId);
        Assert.Equal("Market", saved.Channel);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7)), saved.ReversalDate);
        Assert.Equal(1, harness.Runner.Committed);
    }

    [Fact]
    public async Task ReverseAsync_RefundsAlreadyPaid_TakesBackOnlyTheRestOfTheMoneyAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 4, returned: 1)) with { GrandTotal = 40m, RefundedTotal = 10.01m };

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.True(result.IsSuccess);
        Assert.Equal(-29.99m, Assert.Single(harness.Store.Saved).Amount);
    }

    [Fact]
    public async Task ReverseAsync_EveryLineAlreadyReturned_RecordsTheReversalWithoutAMovementAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 2, returned: 2));

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Stock.Returns);
        Assert.Null(Assert.Single(harness.Store.Saved).CompensatingMovementId);
    }

    [Fact]
    public async Task ReverseAsync_UnreturnedSerializedPiece_EndsItsSoldDispositionBeforeTheMovementAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 1, returned: 0, pieceId: s_pieceId));

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.True(result.IsSuccess);
        Assert.Equal([s_pieceId], harness.Store.EndedPieces);
        Assert.Equal(s_pieceId, Assert.Single(Assert.Single(harness.Stock.Returns).Lines).PieceId);
        Assert.Equal(["end-sold", "movement"], harness.Order);
    }

    [Fact]
    public async Task ReverseAsync_ReturnedSerializedPiece_KeepsTheDispositionItsReturnGaveItAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 1, returned: 1, pieceId: s_pieceId));

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Store.EndedPieces);
        Assert.Empty(harness.Stock.Returns);
    }

    [Fact]
    public async Task ReverseAsync_Staff_IsForbiddenBeforeAnyWorkAsync()
    {
        Harness harness = new();

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_staff);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(0, harness.Store.Reads);
        Assert.Equal(0, harness.Runner.Committed + harness.Runner.RolledBack);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task ReverseAsync_AlreadyReversedSale_ReturnsSaleAlreadyReversedAndWritesNothingAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 2, returned: 0)) with { AlreadyReversed = true };

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.Equal(ErrorCode.SaleAlreadyReversed, result.Error.Code);
        Assert.Empty(harness.Stock.Returns);
        Assert.Empty(harness.Store.Saved);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task ReverseAsync_ReversalSale_IsRefusedAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 1, returned: 0)) with { IsReversal = true };

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task ReverseAsync_UnknownSale_ReturnsNotFoundAsync()
    {
        Harness harness = new();
        harness.Store.Facts = null;

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task ReverseAsync_NoRecordedSourceLocation_IsRefusedWithoutWritingAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 1, returned: 0)) with { SourceLocationId = null };

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Stock.Returns);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task ReverseAsync_StockCommandFails_RollsBackAndWritesNoReversalAsync()
    {
        Harness harness = new();
        harness.Stock.Failure = ErrorCode.ArchivedRecord;

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task ReverseAsync_PieceNoLongerSoldAtTheConditionalUpdate_IsRefusedWithoutAMovementAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 1, returned: 0, pieceId: s_pieceId));
        harness.Store.EndSoldFails = true;

        Result<Guid> result = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
        Assert.Empty(harness.Stock.Returns);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task ReverseAsync_RetryWithTheSameKeyAndPayload_ReplaysTheSameReversalWithoutASecondWriteAsync()
    {
        Harness harness = new();

        Result<Guid> first = await harness.ReverseAsync("k1", Request(reason: "dup"), s_owner);
        harness.Store.Facts = Sale(Line(s_variantA, sold: 2, returned: 0)) with { AlreadyReversed = true };
        Result<Guid> retry = await harness.ReverseAsync("k1", Request(reason: "dup"), s_owner);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Stock.Returns);
        Assert.Single(harness.Store.Saved);
    }

    [Fact]
    public async Task ReverseAsync_RejectedReversal_IsRepliedOnRetryAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Sale(Line(s_variantA, sold: 2, returned: 0)) with { AlreadyReversed = true };

        Result<Guid> first = await harness.ReverseAsync("k1", Request(), s_owner);
        harness.Store.Facts = Sale(Line(s_variantA, sold: 2, returned: 0));
        Result<Guid> retry = await harness.ReverseAsync("k1", Request(), s_owner);

        Assert.Equal(ErrorCode.SaleAlreadyReversed, first.Error.Code);
        Assert.Equal(ErrorCode.SaleAlreadyReversed, retry.Error.Code);
        Assert.Equal(1, harness.Store.Reads);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task ReverseAsync_SameKeyWithChangedReason_ReturnsIdempotencyConflictAsync()
    {
        Harness harness = new();
        await harness.ReverseAsync("k1", Request(reason: "one"), s_owner);

        Result<Guid> changed = await harness.ReverseAsync("k1", Request(reason: "two"), s_owner);

        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Single(harness.Store.Saved);
    }

    [Fact]
    public async Task ReverseAsync_InvalidKeyOrRequest_IsRefusedBeforeTheStoreAsync()
    {
        Harness harness = new();

        Result<Guid> none = await harness.ReverseAsync(null, Request(), s_owner);
        Result<Guid> blank = await harness.ReverseAsync("  ", Request(), s_owner);
        Result<Guid> tooLong = await harness.ReverseAsync(new string('k', IdempotencyKey.MaxLength + 1), Request(), s_owner);
        Result<Guid> noSale = await harness.ReverseAsync("k1", new ReverseSaleRequest { SaleId = Guid.Empty }, s_owner);
        Result<Guid> longReason = await harness.ReverseAsync("k1", Request(reason: new string('r', StockCommandValidator.MaximumReasonLength + 1)), s_owner);

        Assert.All([none, blank, tooLong, noSale, longReason], result => Assert.Equal(ErrorCode.Validation, result.Error.Code));
        Assert.Equal(0, harness.Store.Reads);
        Assert.Equal(0, harness.Runner.Committed + harness.Runner.RolledBack);

        // No key was consumed, so the same key still records a valid reversal.
        Assert.True((await harness.ReverseAsync("k1", Request(), s_owner)).IsSuccess);
    }

    private static ReverseSaleRequest Request(string? reason = null) => new() { SaleId = s_saleId, Reason = reason };

    private static ReversalLineFacts Line(Guid variantId, int sold, int returned, Guid? pieceId = null) =>
        new(Guid.NewGuid(), variantId, pieceId, sold, returned);

    private static ReversalSaleFacts Sale(params ReversalLineFacts[] lines) =>
        new(s_saleId, false, false, "Market", null, null, s_source, 20m, 0m, lines);

    internal sealed class Harness
    {
        public Harness()
        {
            Store = new FakeReversalStore(Order);
            Stock = new FakeReversalStock(Order);
            UseCase = new ReverseSaleUseCase(
                Store,
                Stock,
                Runner,
                new IdempotencyPipeline(new StockTestIdempotencyStore()),
                new StockTestClock(s_now),
                TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId));
        }

        public List<string> Order { get; } = [];

        public FakeReversalStore Store { get; }

        public FakeReversalStock Stock { get; }

        public RollbackRecordingRunner Runner { get; } = new();

        public ReverseSaleUseCase UseCase { get; }

        public Task<Result<Guid>> ReverseAsync(string? key, ReverseSaleRequest request, ActorContext actor) =>
            UseCase.ReverseAsync(request, key, actor, CancellationToken.None);
    }

    internal sealed class FakeReversalStore : ISaleReversalStore
    {
        private readonly List<string> _order;

        public FakeReversalStore(List<string> order)
        {
            _order = order;
        }

        public ReversalSaleFacts? Facts { get; set; } = Sale(Line(s_variantA, sold: 2, returned: 0));

        public bool EndSoldFails { get; set; }

        public int Reads { get; private set; }

        public List<Guid> EndedPieces { get; } = [];

        public List<NewSaleReversalRecord> Saved { get; } = [];

        public Task<ReversalSaleFacts?> LockAndReadFactsAsync(Guid saleId, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Facts);
        }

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

        public Task<Guid> SaveReversalAsync(NewSaleReversalRecord record, CancellationToken cancellationToken)
        {
            Saved.Add(record);
            return Task.FromResult(Guid.NewGuid());
        }
    }

    internal sealed class FakeReversalStock : IStockCommandService
    {
        private readonly List<string> _order;

        public FakeReversalStock(List<string> order)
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
