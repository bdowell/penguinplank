using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;
using UnitTests.Markets;

namespace UnitTests.Sales;

/// <summary>
/// Unit tests for <see cref="RecordSaleUseCase"/>: validation before any write, the source Location and closed Event
/// decision, idempotent replay and conflict, and rollback of a failed sale (requirements 9.1 to 9.5, 9.8 to 9.11,
/// 12.10).
/// </summary>
public sealed class RecordSaleUseCaseTests
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_saleDate = new(2026, 6, 1, 0, 0, 0, TimeSpan.FromHours(-7));
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_eventId = Guid.NewGuid();
    private static readonly Guid s_eventLocation = Guid.NewGuid();
    private static readonly Guid s_workshop = Guid.NewGuid();

    [Fact]
    public async Task RecordAsync_ValidSale_StoresRoundedAmountsFromTheStatedLocationAsync()
    {
        Harness harness = new();

        Result<Guid> result = await harness.RecordAsync("k1", Request(unitPrice: 10.005m, tax: 0.825m));

        Assert.True(result.IsSuccess);
        NewSaleRecord record = Assert.Single(harness.Store.Recorded);
        Assert.Equal(s_workshop, record.SourceLocationId);
        Assert.Equal("Market", record.Channel);
        NewSaleLine line = Assert.Single(record.Lines);
        Assert.Equal(10.01m, line.UnitPrice);
        Assert.Equal(0.83m, record.Totals.TaxTotal);
        Assert.Equal(10.84m, record.Totals.GrandTotal);
        Assert.Equal(1, harness.Runner.Committed);
    }

    [Fact]
    public async Task RecordAsync_NamedEvent_SellsFromTheEventLocationAsync()
    {
        Harness harness = new();
        harness.Store.EventFacts = new SaleEventFacts(EventStatus.InProgress, s_eventLocation);

        Result<Guid> result = await harness.RecordAsync("k1", Request(eventId: s_eventId));

        Assert.True(result.IsSuccess);
        NewSaleRecord record = Assert.Single(harness.Store.Recorded);
        Assert.Equal(s_eventLocation, record.SourceLocationId);
        Assert.Equal(s_eventId, record.EventId);
    }

    [Fact]
    public async Task RecordAsync_ClosedEvent_IsRefusedWithoutWritingAsync()
    {
        Harness harness = new();
        harness.Store.EventFacts = new SaleEventFacts(EventStatus.Closed, s_eventLocation);

        Result<Guid> result = await harness.RecordAsync("k1", Request(eventId: s_eventId));

        Assert.Equal(ErrorCode.EventClosed, result.Error.Code);
        Assert.Empty(harness.Store.Recorded);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task RecordAsync_StatedLocationOfAClosedEvent_IsRefusedAsync()
    {
        Harness harness = new();
        harness.Store.StatedLocationEventStatus = EventStatus.Closed;

        Result<Guid> result = await harness.RecordAsync("k1", Request());

        Assert.Equal(ErrorCode.EventClosed, result.Error.Code);
        Assert.Empty(harness.Store.Recorded);
    }

    [Fact]
    public async Task RecordAsync_UnknownEvent_ReturnsNotFoundAsync()
    {
        Harness harness = new();

        Result<Guid> result = await harness.RecordAsync("k1", Request(eventId: s_eventId));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Empty(harness.Store.Recorded);
    }

    [Fact]
    public async Task RecordAsync_InsufficientStockFromTheStore_IsRejectedAndRepliedOnRetryAsync()
    {
        Harness harness = new();
        harness.Store.RecordFailure = ErrorCode.InsufficientStock;

        Result<Guid> first = await harness.RecordAsync("k1", Request());
        harness.Store.RecordFailure = null;
        Result<Guid> retry = await harness.RecordAsync("k1", Request());

        Assert.Equal(ErrorCode.InsufficientStock, first.Error.Code);
        Assert.Equal(ErrorCode.InsufficientStock, retry.Error.Code);
        Assert.Empty(harness.Store.Recorded);
        Assert.Equal(1, harness.Runner.RolledBack);
        Assert.Equal(1, harness.Store.Calls.Records);
    }

    [Fact]
    public async Task RecordAsync_RetryWithTheSameKeyAndPayload_ReplaysTheSameSaleWithoutASecondWriteAsync()
    {
        Harness harness = new();

        Result<Guid> first = await harness.RecordAsync("k1", Request());
        Result<Guid> retry = await harness.RecordAsync("k1", Request());

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Store.Recorded);
    }

    [Fact]
    public async Task RecordAsync_SameKeyWithChangedPayload_ReturnsIdempotencyConflictAsync()
    {
        Harness harness = new();
        await harness.RecordAsync("k1", Request(quantity: 1));

        Result<Guid> changed = await harness.RecordAsync("k1", Request(quantity: 2));

        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Single(harness.Store.Recorded);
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
        RecordSaleRequest[] invalid =
        [
            Request(saleDate: default(DateTimeOffset)),
            Request(channel: " "),
            Request(paymentMethod: "4111111111111111"),
            Request(quantity: 0),
            Request(unitPrice: -1m),
            Request(discount: -1m),
            Request(tax: -0.01m),
            Request(unitPrice: 5m, discount: 5.01m),
            Request(unitPrice: null),
            Request(discount: null),
            Request(tax: null),
            Request(variantId: Guid.Empty),
            new RecordSaleRequest { SaleDate = s_saleDate, Channel = "Market", LocationId = s_workshop, Lines = [] },
        ];

        foreach (RecordSaleRequest request in invalid)
        {
            Result<Guid> result = await harness.RecordAsync("k1", request);
            Assert.Equal(ErrorCode.Validation, result.Error.Code);
        }

        Result<Guid> noLocation = await harness.RecordAsync("k1", Request() with { LocationId = null });
        Assert.Equal(ErrorCode.Validation, noLocation.Error.Code);
        Assert.Equal(0, harness.Store.Calls.Records);

        // The key was never consumed by a rejected request, so it can still record a valid sale.
        Assert.True((await harness.RecordAsync("k1", Request())).IsSuccess);
    }

    [Fact]
    public async Task RecordAsync_PaymentMethodCashOrCard_IsStoredAndNothingElseIsAsync()
    {
        Harness harness = new();

        await harness.RecordAsync("k1", Request(paymentMethod: "card"));
        await harness.RecordAsync("k2", Request(paymentMethod: null));
        Result<Guid> refused = await harness.RecordAsync("k3", Request(paymentMethod: "Card 4111 1111 1111 1111"));

        Assert.Equal([PaymentMethod.Card, null], harness.Store.Recorded.Select(record => record.PaymentMethod));
        Assert.Equal(ErrorCode.Validation, refused.Error.Code);
        Assert.DoesNotContain("4111", refused.Error.Message, StringComparison.Ordinal);
    }

    private static RecordSaleRequest Request(
        DateTimeOffset? saleDate = null,
        string? channel = "Market",
        Guid? eventId = null,
        Guid? locationId = null,
        string? paymentMethod = null,
        Guid? variantId = null,
        int quantity = 1,
        decimal? unitPrice = 10m,
        decimal? discount = 0m,
        decimal? tax = 0m) =>
        new()
        {
            SaleDate = saleDate ?? s_saleDate,
            Channel = channel,
            EventId = eventId,
            LocationId = eventId is null ? locationId ?? s_workshop : locationId,
            PaymentMethod = paymentMethod,
            Lines =
            [
                new SaleLineRequest
                {
                    VariantId = variantId ?? s_variantId,
                    Quantity = quantity,
                    UnitPrice = unitPrice,
                    LineDiscount = discount,
                    Tax = tax,
                },
            ],
        };

    internal sealed class Harness
    {
        public Harness()
        {
            UseCase = new RecordSaleUseCase(Store, Runner, new IdempotencyPipeline(new StockTestIdempotencyStore()));
        }

        public FakeSaleStore Store { get; } = new();

        public RollbackRecordingRunner Runner { get; } = new();

        public RecordSaleUseCase UseCase { get; }

        public Task<Result<Guid>> RecordAsync(string? key, RecordSaleRequest request) =>
            UseCase.RecordAsync(request, key, s_staff, CancellationToken.None);
    }

    internal sealed record SaleStoreCalls(int Records);

    internal sealed class FakeSaleStore : ISaleStore
    {
        private int _records;

        public SaleEventFacts? EventFacts { get; set; }

        public EventStatus? StatedLocationEventStatus { get; set; }

        public ErrorCode? RecordFailure { get; set; }

        public List<NewSaleRecord> Recorded { get; } = [];

        public SaleStoreCalls Calls => new(_records);

        public Task<SaleEventFacts?> GetEventAsync(Guid eventId, CancellationToken cancellationToken) =>
            Task.FromResult(EventFacts);

        public Task<EventStatus?> GetEventStatusAtLocationAsync(Guid locationId, CancellationToken cancellationToken) =>
            Task.FromResult(StatedLocationEventStatus);

        public Task<Result<Guid>> RecordAsync(NewSaleRecord record, ActorContext actor, CancellationToken cancellationToken)
        {
            _records++;
            if (RecordFailure is { } code)
            {
                return Task.FromResult(Result.Failure<Guid>(code, "refused"));
            }

            Recorded.Add(record);
            return Task.FromResult(Result.Success(Guid.NewGuid()));
        }
    }
}
