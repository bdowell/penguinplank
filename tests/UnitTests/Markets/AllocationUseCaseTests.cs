using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="CreateAllocationUseCase"/> and <see cref="ReleaseAllocationUseCase"/> with a
/// hand-written store and an in-memory <see cref="IIdempotencyStore"/> (requirements 7.1 to 7.9).
/// </summary>
public sealed class AllocationUseCaseTests
{
    private const string Key = "key-1";

    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_eventId = Guid.NewGuid();
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_pieceId = Guid.NewGuid();

    private static CreateAllocationRequest Request(int quantity = 3, Guid? pieceId = null) =>
        new(s_eventId, s_variantId, pieceId, quantity);

    [Fact]
    public async Task CreateAsync_WithinAvailableStock_StoresAReservedAllocationAndLocksFirstAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.Create.CreateAsync(Request(3), Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        NewAllocationRecord record = Assert.Single(harness.Store.Added);
        Assert.Equal(result.Value, record.AllocationId);
        Assert.Equal(s_eventId, record.EventId);
        Assert.Equal(s_variantId, record.VariantId);
        Assert.Null(record.PieceId);
        Assert.Equal(3, record.Quantity);
        Assert.Equal(s_now, record.CreatedAtUtc);
        Assert.Equal(1, harness.Store.LockCount);
    }

    [Theory]
    [InlineData(10, 4, 6, true)]
    [InlineData(10, 4, 7, false)]
    [InlineData(0, 0, 1, false)]
    public async Task CreateAsync_AgainstAvailableStock_AcceptsExactlyUpToTheUnreservedQuantityAsync(
        int workshopQuantity,
        int activeAllocated,
        int requested,
        bool accepted)
    {
        var harness = new Harness();
        harness.Store.Facts = harness.Store.Facts with { WorkshopQuantity = workshopQuantity, ActiveAllocatedQuantity = activeAllocated };

        Result<Guid> result = await harness.Create.CreateAsync(Request(requested), Key, s_owner, CancellationToken.None);

        Assert.Equal(accepted, result.IsSuccess);
        Assert.Equal(accepted ? 1 : 0, harness.Store.Added.Count);
        if (!accepted)
        {
            Assert.Equal(ErrorCode.AllocationExceedsAvailability, result.Error.Code);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task CreateAsync_MissingKey_ReturnsValidationAndTouchesNothingAsync(string? key)
    {
        var harness = new Harness();

        Result<Guid> result = await harness.Create.CreateAsync(Request(), key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Store.LockCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public async Task CreateAsync_NonPositiveQuantity_ReturnsValidationAndTouchesNothingAsync(int quantity)
    {
        var harness = new Harness();

        Result<Guid> result = await harness.Create.CreateAsync(Request(quantity), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Store.LockCount);
    }

    [Fact]
    public async Task CreateAsync_EmptyVariant_ReturnsValidationAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.Create.CreateAsync(
            new CreateAllocationRequest(s_eventId, Guid.Empty, null, 1),
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(null, ErrorCode.NotFound)]
    [InlineData(EventStatus.Closed, ErrorCode.EventClosed)]
    [InlineData(EventStatus.Canceled, ErrorCode.IllegalStateTransition)]
    public async Task CreateAsync_EventCannotReceiveAllocations_ReturnsFailureAndWritesNothingAsync(EventStatus? status, ErrorCode expected)
    {
        var harness = new Harness();
        harness.Store.Facts = harness.Store.Facts with { EventStatus = status };

        Result<Guid> result = await harness.Create.CreateAsync(Request(), Key, s_owner, CancellationToken.None);

        Assert.Equal(expected, result.Error.Code);
        Assert.Empty(harness.Store.Added);
    }

    [Theory]
    [InlineData(EventStatus.Planned)]
    [InlineData(EventStatus.Applied)]
    [InlineData(EventStatus.Accepted)]
    [InlineData(EventStatus.InProgress)]
    public async Task CreateAsync_OpenEvent_AcceptsTheAllocationAsync(EventStatus status)
    {
        var harness = new Harness();
        harness.Store.Facts = harness.Store.Facts with { EventStatus = status };

        Result<Guid> result = await harness.Create.CreateAsync(Request(), Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task CreateAsync_UnknownVariant_ReturnsNotFoundAsync()
    {
        var harness = new Harness();
        harness.Store.Facts = harness.Store.Facts with { Variant = null };

        Result<Guid> result = await harness.Create.CreateAsync(Request(), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Empty(harness.Store.Added);
    }

    [Fact]
    public async Task CreateAsync_ArchivedVariant_ReturnsArchivedRecordAsync()
    {
        var harness = new Harness();
        harness.Store.Facts = harness.Store.Facts with { Variant = new AllocationVariantFacts(false, TrackingMode.Quantity) };

        Result<Guid> result = await harness.Create.CreateAsync(Request(), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Empty(harness.Store.Added);
    }

    [Fact]
    public async Task CreateAsync_FreePieceOfSerializedVariant_StoresThePieceAllocationAsync()
    {
        var harness = new Harness();
        harness.UsePiece(isSold: false, hasActiveAllocation: false);

        Result<Guid> result = await harness.Create.CreateAsync(Request(1, s_pieceId), Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(s_pieceId, Assert.Single(harness.Store.Added).PieceId);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CreateAsync_SoldOrAlreadyAllocatedPiece_ReturnsSerializedPieceUnavailableAsync(bool isSold, bool hasActiveAllocation)
    {
        var harness = new Harness();
        harness.UsePiece(isSold, hasActiveAllocation);

        Result<Guid> result = await harness.Create.CreateAsync(Request(1, s_pieceId), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
        Assert.Empty(harness.Store.Added);
    }

    [Fact]
    public async Task CreateAsync_PieceQuantityAboveOne_ReturnsValidationAsync()
    {
        var harness = new Harness();
        harness.UsePiece(isSold: false, hasActiveAllocation: false);

        Result<Guid> result = await harness.Create.CreateAsync(Request(2, s_pieceId), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task CreateAsync_PieceOfAnotherVariantOrMissing_ReturnsFailureAsync()
    {
        var harness = new Harness();
        harness.UsePiece(isSold: false, hasActiveAllocation: false);
        harness.Store.Facts = harness.Store.Facts with { Piece = new AllocationPieceFacts(Guid.NewGuid(), true, false, false) };

        Result<Guid> mismatch = await harness.Create.CreateAsync(Request(1, s_pieceId), "k-mismatch", s_owner, CancellationToken.None);
        harness.Store.Facts = harness.Store.Facts with { Piece = null };
        Result<Guid> missing = await harness.Create.CreateAsync(Request(1, s_pieceId), "k-missing", s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, mismatch.Error.Code);
        Assert.Equal(ErrorCode.NotFound, missing.Error.Code);
    }

    [Fact]
    public async Task CreateAsync_PieceForQuantityTrackedVariant_ReturnsValidationAsync()
    {
        var harness = new Harness();
        harness.Store.Facts = harness.Store.Facts with { Piece = new AllocationPieceFacts(s_variantId, true, false, false) };

        Result<Guid> result = await harness.Create.CreateAsync(Request(1, s_pieceId), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task CreateAsync_RetryWithSameKeyAndPayload_ReturnsSameIdAndStoresOneAsync()
    {
        var harness = new Harness();

        Result<Guid> first = await harness.Create.CreateAsync(Request(), Key, s_owner, CancellationToken.None);
        Result<Guid> retry = await harness.Create.CreateAsync(Request(), Key, s_owner, CancellationToken.None);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Store.Added);
        Assert.Equal(1, harness.Store.LockCount);
    }

    [Fact]
    public async Task CreateAsync_SameKeyDifferentQuantity_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness();
        await harness.Create.CreateAsync(Request(3), Key, s_owner, CancellationToken.None);

        Result<Guid> result = await harness.Create.CreateAsync(Request(4), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.IdempotencyConflict, result.Error.Code);
        Assert.Single(harness.Store.Added);
    }

    [Fact]
    public async Task CreateAsync_RefusedRequest_ReplaysTheRefusalOnRetryAsync()
    {
        var harness = new Harness();
        harness.Store.Facts = harness.Store.Facts with { WorkshopQuantity = 1 };

        Result<Guid> first = await harness.Create.CreateAsync(Request(3), Key, s_owner, CancellationToken.None);
        harness.Store.Facts = harness.Store.Facts with { WorkshopQuantity = 100 };
        Result<Guid> retry = await harness.Create.CreateAsync(Request(3), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.AllocationExceedsAvailability, first.Error.Code);
        Assert.Equal(ErrorCode.AllocationExceedsAvailability, retry.Error.Code);
        Assert.Empty(harness.Store.Added);
    }

    [Fact]
    public async Task ReleaseAsync_ReservedAllocationWithCurrentVersion_ReleasesItAsync()
    {
        var harness = new Harness();
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];
        harness.Store.Snapshot = new AllocationSnapshot(AllocationState.Reserved, version);
        var allocationId = Guid.NewGuid();

        Result<byte[]> result = await harness.Release.ReleaseAsync(
            new ReleaseAllocationRequest(allocationId, ETag.Encode(version)),
            s_owner,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        AllocationReleaseRecord record = Assert.Single(harness.Store.Released);
        Assert.Equal(allocationId, record.AllocationId);
        Assert.Equal(s_now, record.UpdatedAtUtc);
        Assert.Equal(0, harness.Store.LockCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-base64!!")]
    [InlineData("*")]
    public async Task ReleaseAsync_UnreadableVersion_ReturnsStaleVersionAndWritesNothingAsync(string? ifMatch)
    {
        var harness = new Harness();
        harness.Store.Snapshot = new AllocationSnapshot(AllocationState.Reserved, [1, 2, 3, 4, 5, 6, 7, 8]);

        Result<byte[]> result = await harness.Release.ReleaseAsync(
            new ReleaseAllocationRequest(Guid.NewGuid(), ifMatch),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(harness.Store.Released);
    }

    [Fact]
    public async Task ReleaseAsync_StaleVersion_ReturnsStaleVersionEvenWhenTheStateIsNoLongerReservedAsync()
    {
        var harness = new Harness();
        harness.Store.Snapshot = new AllocationSnapshot(AllocationState.Released, [9, 9, 9, 9, 9, 9, 9, 9]);

        Result<byte[]> result = await harness.Release.ReleaseAsync(
            new ReleaseAllocationRequest(Guid.NewGuid(), ETag.Encode([1, 2, 3, 4, 5, 6, 7, 8])),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(harness.Store.Released);
    }

    [Fact]
    public async Task ReleaseAsync_UnknownAllocation_ReturnsNotFoundAsync()
    {
        var harness = new Harness();

        Result<byte[]> result = await harness.Release.ReleaseAsync(
            new ReleaseAllocationRequest(Guid.NewGuid(), ETag.Encode([1, 2, 3, 4, 5, 6, 7, 8])),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Theory]
    [InlineData(AllocationState.Released)]
    [InlineData(AllocationState.Fulfilled)]
    public async Task ReleaseAsync_NotReserved_ReturnsIllegalStateTransitionAsync(AllocationState state)
    {
        var harness = new Harness();
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];
        harness.Store.Snapshot = new AllocationSnapshot(state, version);

        Result<byte[]> result = await harness.Release.ReleaseAsync(
            new ReleaseAllocationRequest(Guid.NewGuid(), ETag.Encode(version)),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
        Assert.Empty(harness.Store.Released);
    }

    [Fact]
    public async Task ReleaseAsync_StoreReportsAConcurrentChange_ReturnsStaleVersionAsync()
    {
        var harness = new Harness();
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];
        harness.Store.Snapshot = new AllocationSnapshot(AllocationState.Reserved, version);
        harness.Store.ReleaseFailure = ErrorCode.StaleVersion;

        Result<byte[]> result = await harness.Release.ReleaseAsync(
            new ReleaseAllocationRequest(Guid.NewGuid(), ETag.Encode(version)),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
    }

    private sealed class Harness
    {
        public Harness()
        {
            var timeProvider = new FixedTimeProvider(s_now);
            var pipeline = new IdempotencyPipeline(new InMemoryIdempotencyStore());
            Create = new CreateAllocationUseCase(Store, new PassThroughRunner(), pipeline, new GuidIdentifierGenerator(), timeProvider);
            Release = new ReleaseAllocationUseCase(Store, timeProvider);
        }

        public FakeAllocationStore Store { get; } = new();

        public CreateAllocationUseCase Create { get; }

        public ReleaseAllocationUseCase Release { get; }

        public void UsePiece(bool isSold, bool hasActiveAllocation) =>
            Store.Facts = Store.Facts with
            {
                Variant = new AllocationVariantFacts(true, TrackingMode.Serialized),
                Piece = new AllocationPieceFacts(s_variantId, true, isSold, hasActiveAllocation),
            };
    }

    private sealed class FakeAllocationStore : IAllocationStore
    {
        public AllocationFacts Facts { get; set; } = new()
        {
            EventStatus = EventStatus.Planned,
            Variant = new AllocationVariantFacts(true, TrackingMode.Quantity),
            WorkshopQuantity = 10,
            ActiveAllocatedQuantity = 0,
        };

        public AllocationSnapshot? Snapshot { get; set; }

        public ErrorCode? ReleaseFailure { get; set; }

        public List<NewAllocationRecord> Added { get; } = [];

        public List<AllocationReleaseRecord> Released { get; } = [];

        public int LockCount { get; private set; }

        public Task<AllocationFacts> LockAndReadFactsAsync(
            Guid eventId,
            Guid variantId,
            Guid? pieceId,
            CancellationToken cancellationToken)
        {
            LockCount++;
            return Task.FromResult(Facts);
        }

        public Task AddAsync(NewAllocationRecord record, CancellationToken cancellationToken)
        {
            Added.Add(record);
            return Task.CompletedTask;
        }

        public Task<AllocationSnapshot?> GetSnapshotAsync(Guid allocationId, CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot);

        public Task<Result<byte[]>> SaveReleaseAsync(
            AllocationReleaseRecord record,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            if (ReleaseFailure is { } code)
            {
                return Task.FromResult(Result.Failure<byte[]>(code, "refused"));
            }

            Released.Add(record);
            return Task.FromResult(Result.Success<byte[]>([8, 7, 6, 5, 4, 3, 2, 1]));
        }
    }

    private sealed class PassThroughRunner : ITransactionRunner
    {
        public Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken) =>
            work(cancellationToken);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now)
        {
            _now = now;
        }

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<string, (PayloadHash Hash, ResultRef? Result)> _records = new(StringComparer.Ordinal);

        public Task<IdempotencyOutcome> BeginAsync(
            IdempotencyKey key,
            Caller caller,
            Operation operation,
            PayloadHash payloadHash,
            CancellationToken cancellationToken)
        {
            if (_records.TryGetValue(key.Value, out (PayloadHash Hash, ResultRef? Result) existing))
            {
                return Task.FromResult(IdempotencyDecision.ForExisting(existing.Hash, payloadHash, existing.Result));
            }

            _records[key.Value] = (payloadHash, null);
            return Task.FromResult(IdempotencyOutcome.New);
        }

        public Task CompleteAsync(IdempotencyKey key, ResultRef result, CancellationToken cancellationToken)
        {
            _records[key.Value] = (_records[key.Value].Hash, result);
            return Task.CompletedTask;
        }
    }
}
