using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Markets;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using UnitTests.Markets;

namespace UnitTests.Sales;

/// <summary>
/// Unit tests for the Event reconciliation use cases: counting, the Owner-only variance resolution that records a
/// Correction movement, and the close gate with its Staff rule, idempotent replay, and refusal that leaves everything
/// unchanged (requirements 12.1 to 12.11, 12.14).
/// </summary>
public sealed class EventReconciliationUseCaseTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly Guid s_eventId = Guid.NewGuid();
    private static readonly Guid s_eventLocation = Guid.NewGuid();
    private static readonly Guid s_reconciliationId = Guid.NewGuid();
    private static readonly Guid s_variantA = Guid.NewGuid();
    private static readonly Guid s_variantB = Guid.NewGuid();
    private static readonly byte[] s_version = [1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly DateTimeOffset s_now = new(2026, 6, 1, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RecordAsync_CountDifferentFromExpected_StoresTheCountWithItsVarianceAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 10, sales: -4));

        Result<Guid> result = await harness.CountAsync("k1", s_variantA, 4, s_staff);

        Assert.True(result.IsSuccess);
        RecordedCount count = Assert.Single(harness.Store.Counts);
        Assert.Equal(6, count.Line.ExpectedEndingQuantity);
        Assert.Equal(4, count.Line.CountedQuantity);
        Assert.Equal(-2, count.Line.Variance);
        Assert.Equal(-4, count.Line.Totals.Sales);
        Assert.Equal(s_now, count.RecordedAtUtc);
        Assert.Equal(1, harness.Runner.Committed);
    }

    [Fact]
    public async Task RecordAsync_VariantWithNoLedgerActivity_ReportsASurplusAgainstZeroExpectedAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts();

        Result<Guid> result = await harness.CountAsync("k1", s_variantB, 3, s_staff);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, Assert.Single(harness.Store.Counts).Line.Variance);
    }

    [Theory]
    [InlineData(EventStatus.Closed, ErrorCode.EventClosed)]
    [InlineData(EventStatus.Canceled, ErrorCode.IllegalStateTransition)]
    public async Task RecordAsync_ClosedOrCanceledEvent_IsRefusedWithoutStoringAsync(EventStatus status, ErrorCode expected)
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 1)) with { Status = status };

        Result<Guid> result = await harness.CountAsync("k1", s_variantA, 1, s_staff);

        Assert.Equal(expected, result.Error.Code);
        Assert.Empty(harness.Store.Counts);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task RecordAsync_InvalidInput_IsRefusedBeforeTheStoreAsync()
    {
        Harness harness = new();

        Result<Guid> noKey = await harness.CountAsync(null, s_variantA, 1, s_staff);
        Result<Guid> negative = await harness.CountAsync("k1", s_variantA, -1, s_staff);
        Result<Guid> missing = await harness.CountAsync("k1", s_variantA, null, s_staff);
        Result<Guid> noVariant = await harness.CountAsync("k1", Guid.Empty, 1, s_staff);

        Assert.All([noKey, negative, missing, noVariant], result => Assert.Equal(ErrorCode.Validation, result.Error.Code));
        Assert.Equal(0, harness.Store.Reads);
    }

    [Fact]
    public async Task RecordAsync_RetryWithTheSameKey_StoresOnceAndConflictsOnAChangedCountAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 3));

        Result<Guid> first = await harness.CountAsync("k1", s_variantA, 3, s_staff);
        Result<Guid> retry = await harness.CountAsync("k1", s_variantA, 3, s_staff);
        Result<Guid> changed = await harness.CountAsync("k1", s_variantA, 2, s_staff);

        Assert.Equal(first.Value, retry.Value);
        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        Assert.Single(harness.Store.Counts);
    }

    [Fact]
    public async Task ResolveAsync_NonzeroVariance_RecordsACorrectionEqualToTheVarianceAndStoresTheApprovalAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 10, sales: -4, counted: 4));

        Result<Guid> result = await harness.ResolveAsync("k1", s_variantA, "  Two lost at the market ", s_owner);

        Assert.True(result.IsSuccess);
        CorrectionRequest correction = Assert.Single(harness.Stock.Corrections);
        Assert.Equal(s_eventLocation, correction.LocationId);
        Assert.Equal(s_variantA, correction.VariantId);
        Assert.Equal(-2, correction.SignedQuantity);
        Assert.Contains("Two lost at the market", correction.Reason, StringComparison.Ordinal);
        Assert.Contains(s_reconciliationId.ToString("D"), correction.Reason, StringComparison.Ordinal);
        VarianceResolutionRecord saved = Assert.Single(harness.Store.Resolutions);
        Assert.Equal(-2, saved.Variance);
        Assert.Equal("Two lost at the market", saved.Reason);
        Assert.Equal(s_owner.UserId, saved.ApprovedBy);
        Assert.Equal(harness.Stock.MovementId, result.Value);
    }

    [Fact]
    public async Task ResolveAsync_Staff_IsForbiddenBeforeAnyWorkAsync()
    {
        Harness harness = new();

        Result<Guid> result = await harness.ResolveAsync("k1", s_variantA, "reason", s_staff);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(0, harness.Store.Reads);
        Assert.Empty(harness.Stock.Corrections);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task ResolveAsync_BlankReason_IsRefusedBeforeAnyWorkAsync(string? reason)
    {
        Harness harness = new();

        Result<Guid> result = await harness.ResolveAsync("k1", s_variantA, reason, s_owner);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Store.Reads);
    }

    [Fact]
    public async Task ResolveAsync_ReasonLongerThanTheLimit_IsRefusedAsync()
    {
        Harness harness = new();

        Result<Guid> result = await harness.ResolveAsync(
            "k1",
            s_variantA,
            new string('r', ResolveEventVarianceUseCase.MaximumReasonLength + 1),
            s_owner);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task ResolveAsync_NotCountedZeroVarianceOrAlreadyResolved_IsRefusedWithoutACorrectionAsync()
    {
        Harness harness = new();

        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 3));
        Result<Guid> notCounted = await harness.ResolveAsync("k1", s_variantA, "why", s_owner);

        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 3, counted: 3));
        Result<Guid> zero = await harness.ResolveAsync("k2", s_variantA, "why", s_owner);

        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 3, corrections: -2, counted: 1, approved: -2, reason: "done"));
        Result<Guid> resolved = await harness.ResolveAsync("k3", s_variantA, "again", s_owner);

        Assert.All([notCounted, zero, resolved], result => Assert.Equal(ErrorCode.Validation, result.Error.Code));
        Assert.Empty(harness.Stock.Corrections);
        Assert.Empty(harness.Store.Resolutions);
    }

    [Fact]
    public async Task ResolveAsync_CorrectionFails_RollsBackAndStoresNoApprovalAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 3, counted: 1));
        harness.Stock.Failure = ErrorCode.InsufficientStock;

        Result<Guid> result = await harness.ResolveAsync("k1", s_variantA, "why", s_owner);

        Assert.Equal(ErrorCode.InsufficientStock, result.Error.Code);
        Assert.Empty(harness.Store.Resolutions);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task ResolveAsync_Retry_ReplaysWithoutASecondCorrectionAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 3, counted: 1));

        Result<Guid> first = await harness.ResolveAsync("k1", s_variantA, "why", s_owner);
        Result<Guid> retry = await harness.ResolveAsync("k1", s_variantA, "why", s_owner);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Stock.Corrections);
    }

    [Fact]
    public async Task CloseAsync_AllVariantsMatch_ClosesWithEveryVariantsFinalLineAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(
            Variant(s_variantA, transfersIn: 5, sales: -2, counted: 3),
            Variant(s_variantB, transfersIn: 2, transfersOut: -2));

        Result<Guid> result = await harness.CloseAsync("k1", s_staff);

        Assert.True(result.IsSuccess);
        (EventClosureRecord closure, byte[] expected) = Assert.Single(harness.Store.Closures);
        Assert.Equal(s_version, expected);
        Assert.Equal(2, closure.Lines.Count);
        ReconciliationLineSnapshot a = closure.Lines.Single(line => line.VariantId == s_variantA);
        Assert.Equal((3, 3, 0), (a.ExpectedEndingQuantity, a.CountedQuantity, a.Variance));
        ReconciliationLineSnapshot b = closure.Lines.Single(line => line.VariantId == s_variantB);
        Assert.Equal(0, b.ExpectedEndingQuantity);
        Assert.Null(b.CountedQuantity);
        Assert.Empty(harness.Stock.Corrections);
    }

    [Fact]
    public async Task CloseAsync_UnresolvedVariance_ReturnsVarianceUnresolvedAndStoresNothingAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 5, counted: 3));

        Result<Guid> result = await harness.CloseAsync("k1", s_owner);

        Assert.Equal(ErrorCode.VarianceUnresolved, result.Error.Code);
        Assert.Empty(harness.Store.Closures);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task CloseAsync_ExpectedStockNeverCounted_ReturnsVarianceUnresolvedAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 5));

        Result<Guid> result = await harness.CloseAsync("k1", s_owner);

        Assert.Equal(ErrorCode.VarianceUnresolved, result.Error.Code);
        Assert.Empty(harness.Store.Closures);
    }

    [Fact]
    public async Task CloseAsync_ResolvedVariance_OwnerClosesAndStaffIsForbiddenAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 5, corrections: -2, counted: 3, approved: -2, reason: "lost"));

        Result<Guid> staff = await harness.CloseAsync("k1", s_staff);
        Result<Guid> owner = await harness.CloseAsync("k2", s_owner);

        Assert.Equal(ErrorCode.Forbidden, staff.Error.Code);
        Assert.True(owner.IsSuccess);
        ReconciliationLineSnapshot line = Assert.Single(Assert.Single(harness.Store.Closures).Record.Lines);
        Assert.Equal(-2, line.Variance);
        Assert.Equal(3, line.ExpectedEndingQuantity);
    }

    [Fact]
    public async Task CloseAsync_StaffWithUnresolvedNonzeroVariance_IsForbiddenAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 5, counted: 3));

        Result<Guid> result = await harness.CloseAsync("k1", s_staff);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(harness.Store.Closures);
    }

    [Theory]
    [InlineData(EventStatus.Closed, ErrorCode.EventClosed)]
    [InlineData(EventStatus.Planned, ErrorCode.IllegalStateTransition)]
    [InlineData(EventStatus.Canceled, ErrorCode.IllegalStateTransition)]
    public async Task CloseAsync_StatusThatCannotClose_IsRefusedAsync(EventStatus status, ErrorCode expected)
    {
        Harness harness = new();
        harness.Store.Facts = Facts() with { Status = status };

        Result<Guid> result = await harness.CloseAsync("k1", s_owner);

        Assert.Equal(expected, result.Error.Code);
        Assert.Empty(harness.Store.Closures);
    }

    [Fact]
    public async Task CloseAsync_UnknownEvent_ReturnsNotFoundAsync()
    {
        Harness harness = new();
        harness.Store.Facts = null;

        Result<Guid> result = await harness.CloseAsync("k1", s_owner);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task CloseAsync_Retry_ReturnsTheOriginalResultWithoutASecondClosureAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 2, counted: 2));

        Result<Guid> first = await harness.CloseAsync("k1", s_owner);
        harness.Store.Facts = Facts(Variant(s_variantA, transfersIn: 2, counted: 2)) with { Status = EventStatus.Closed };
        Result<Guid> retry = await harness.CloseAsync("k1", s_owner);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Store.Closures);
    }

    [Fact]
    public async Task CloseAsync_MissingKey_IsRefusedBeforeTheStoreAsync()
    {
        Harness harness = new();

        Result<Guid> result = await harness.CloseAsync(null, s_owner);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Store.Reads);
    }

    [Fact]
    public async Task GetAsync_OpenEvent_BuildsLinesRemainingStockAndTheCloseFlagAsync()
    {
        Harness harness = new();
        harness.Store.Facts = Facts(
            Variant(s_variantA, transfersIn: 5, sales: -2, counted: 3),
            Variant(s_variantB, transfersIn: 4, counted: 1));
        harness.StockStore.Stock.Add(new EventStockLine
        {
            VariantId = s_variantA,
            TrackingMode = TrackingMode.Quantity,
            Quantity = 3,
            PieceIds = [],
        });

        Result<EventReconciliationView> result = await harness.Reader.GetAsync(s_eventId, CancellationToken.None);

        Assert.True(result.IsSuccess);
        EventReconciliationLineView b = result.Value.Lines.Single(line => line.VariantId == s_variantB);
        Assert.Equal((4, 1, -3), (b.ExpectedEndingQuantity, b.CountedQuantity, b.Variance));
        Assert.False(result.Value.CanClose);
        Assert.Equal(3, Assert.Single(result.Value.RemainingStock).Quantity);
    }

    [Fact]
    public async Task GetAsync_UnknownEvent_ReturnsNotFoundAsync()
    {
        Harness harness = new();
        harness.Store.Facts = null;

        Result<EventReconciliationView> result = await harness.Reader.GetAsync(s_eventId, CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    internal static EventReconciliationFacts Facts(params VariantReconciliationFacts[] variants) =>
        new(s_eventId, EventStatus.InProgress, s_version, s_eventLocation, s_reconciliationId, variants);

    internal static VariantReconciliationFacts Variant(
        Guid variantId,
        int transfersIn = 0,
        int sales = 0,
        int transfersOut = 0,
        int corrections = 0,
        int? counted = null,
        int? approved = null,
        string? reason = null) =>
        new(
            variantId,
            "Walnut tray",
            0,
            new SignedMovementTotals(0, transfersIn, 0, sales, transfersOut, 0, 0, corrections),
            counted,
            approved,
            reason,
            reason is null ? null : s_owner.UserId);

    internal sealed class Harness
    {
        public Harness()
        {
            IdempotencyPipeline pipeline = new(new StockTestIdempotencyStore());
            StockTestClock clock = new(s_now);
            Reader = new GetEventReconciliationUseCase(Store, StockStore);
            Counter = new RecordEventCountUseCase(Store, Runner, pipeline, clock);
            Resolver = new ResolveEventVarianceUseCase(Store, Stock, Runner, pipeline, clock);
            Closer = new CloseEventUseCase(Store, Runner, pipeline, clock);
        }

        public FakeReconciliationStore Store { get; } = new();

        public FakeCorrectionStock Stock { get; } = new();

        public FakeEventStockStore StockStore { get; } = new();

        public RollbackRecordingRunner Runner { get; } = new();

        public GetEventReconciliationUseCase Reader { get; }

        private RecordEventCountUseCase Counter { get; }

        private ResolveEventVarianceUseCase Resolver { get; }

        private CloseEventUseCase Closer { get; }

        public Task<Result<Guid>> CountAsync(string? key, Guid variantId, int? counted, ActorContext actor) =>
            Counter.RecordAsync(
                new RecordEventCountRequest { EventId = s_eventId, VariantId = variantId, CountedQuantity = counted },
                key,
                actor,
                CancellationToken.None);

        public Task<Result<Guid>> ResolveAsync(string? key, Guid variantId, string? reason, ActorContext actor) =>
            Resolver.ResolveAsync(
                new ResolveEventVarianceRequest { EventId = s_eventId, VariantId = variantId, Reason = reason },
                key,
                actor,
                CancellationToken.None);

        public Task<Result<Guid>> CloseAsync(string? key, ActorContext actor) =>
            Closer.CloseAsync(new CloseEventRequest(s_eventId), key, actor, CancellationToken.None);
    }

    internal sealed class FakeReconciliationStore : IEventReconciliationStore
    {
        public EventReconciliationFacts? Facts { get; set; } = EventReconciliationUseCaseTests.Facts();

        public int Reads { get; private set; }

        public List<RecordedCount> Counts { get; } = [];

        public List<VarianceResolutionRecord> Resolutions { get; } = [];

        public List<(EventClosureRecord Record, byte[] Expected)> Closures { get; } = [];

        public Task<EventReconciliationFacts?> PreviewAsync(Guid eventId, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Facts);
        }

        public Task<EventReconciliationFacts?> LockAndReadFactsAsync(Guid eventId, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Facts);
        }

        public Task<Result<Guid>> RecordCountAsync(RecordedCount count, CancellationToken cancellationToken)
        {
            Counts.Add(count);
            return Task.FromResult(Result.Success(s_reconciliationId));
        }

        public Task<Result> ApproveVarianceResolutionAsync(VarianceResolutionRecord resolution, CancellationToken cancellationToken)
        {
            Resolutions.Add(resolution);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<Guid>> CloseEventAsync(EventClosureRecord closure, byte[] expectedRowVersion, CancellationToken cancellationToken)
        {
            Closures.Add((closure, expectedRowVersion));
            return Task.FromResult(Result.Success(s_reconciliationId));
        }
    }

    internal sealed class FakeCorrectionStock : IStockCommandService
    {
        public Guid MovementId { get; } = Guid.NewGuid();

        public ErrorCode? Failure { get; set; }

        public List<CorrectionRequest> Corrections { get; } = [];

        public Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken)
        {
            if (Failure is { } code)
            {
                return Task.FromResult(Result.Failure<Guid>(code, "refused"));
            }

            Corrections.Add(request);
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

        public Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
