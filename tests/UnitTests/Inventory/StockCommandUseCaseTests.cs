using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.UnitTests.Inventory;

/// <summary>
/// Unit tests for <see cref="StockCommandUseCase"/> with a hand-written <see cref="IStockCommandService"/>
/// and an in-memory <see cref="IIdempotencyStore"/>: authorization and validation reject before any write,
/// a retry replays without a second effect, and a changed payload under a reused key is a conflict
/// (requirements 2.4, 2.5, 2.8, 2.9).
/// </summary>
public sealed class StockCommandUseCaseTests
{
    private const string Key = "key-1";

    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly Guid s_location = Guid.NewGuid();
    private static readonly Guid s_otherLocation = Guid.NewGuid();
    private static readonly Guid s_variant = Guid.NewGuid();

    [Fact]
    public async Task AdjustAsync_StaffActor_ReturnsForbiddenAndWritesNothingAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.AdjustAsync(Adjustment(2, "recount"), Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(0, harness.Service.CallCount);
        Assert.Equal(0, harness.Store.BeginCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task AdjustAsync_MissingReason_ReturnsValidationAndWritesNothingAsync(string? reason)
    {
        var harness = new Harness();
        AdjustStockRequest request = Adjustment(2, reason!);

        Result<Guid> result = await harness.UseCase.AdjustAsync(request, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Service.CallCount);
        Assert.Equal(0, harness.Store.BeginCount);
    }

    [Fact]
    public async Task AdjustAsync_ZeroQuantity_ReturnsValidationAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.AdjustAsync(Adjustment(0, "recount"), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Service.CallCount);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(-3)]
    public async Task AdjustAsync_OwnerSignedQuantity_PassesRequestAndActorToServiceAsync(int signedQuantity)
    {
        var harness = new Harness();
        AdjustStockRequest request = Adjustment(signedQuantity, "recount");

        Result<Guid> result = await harness.UseCase.AdjustAsync(request, Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(harness.Service.MovementId, result.Value);
        Assert.Same(request, harness.Service.LastRequest);
        Assert.Same(s_owner, harness.Service.LastActor);
    }

    [Fact]
    public async Task ReceiveAsync_SameKeyAndPayload_RunsOnceAndReplaysMovementIdAsync()
    {
        var harness = new Harness();
        ReceiveStockRequest request = Receipt(4);

        Result<Guid> first = await harness.UseCase.ReceiveAsync(request, Key, s_staff, CancellationToken.None);
        Result<Guid> retry = await harness.UseCase.ReceiveAsync(Receipt(4), Key, s_staff, CancellationToken.None);

        Assert.True(first.IsSuccess);
        Assert.Equal(first.Value, retry.Value);
        Assert.Equal(1, harness.Service.CallCount);
    }

    [Fact]
    public async Task ReceiveAsync_SameKeyChangedPayload_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness();
        await harness.UseCase.ReceiveAsync(Receipt(4), Key, s_staff, CancellationToken.None);

        Result<Guid> conflict = await harness.UseCase.ReceiveAsync(Receipt(5), Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.IdempotencyConflict, conflict.Error.Code);
        Assert.Equal(1, harness.Service.CallCount);
    }

    [Fact]
    public async Task ReceiveAsync_RejectedThenRetried_ReplaysOriginalFailureCodeAsync()
    {
        var harness = new Harness { Service = { Outcome = Result.Failure<Guid>(ErrorCode.InsufficientStock, "no stock") } };

        Result<Guid> first = await harness.UseCase.ReceiveAsync(Receipt(1), Key, s_staff, CancellationToken.None);
        Result<Guid> retry = await harness.UseCase.ReceiveAsync(Receipt(1), Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.InsufficientStock, first.Error.Code);
        Assert.Equal(ErrorCode.InsufficientStock, retry.Error.Code);
        Assert.Equal(1, harness.Service.CallCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task ReceiveAsync_MissingKey_ReturnsValidationAsync(string? key)
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.ReceiveAsync(Receipt(1), key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Service.CallCount);
    }

    [Fact]
    public async Task ReceiveAsync_NoLines_ReturnsValidationAsync()
    {
        var harness = new Harness();
        var request = new ReceiveStockRequest { LocationId = s_location, Lines = [] };

        Result<Guid> result = await harness.UseCase.ReceiveAsync(request, Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Service.CallCount);
    }

    [Fact]
    public async Task TransferAsync_SameSourceAndDestination_ReturnsValidationAsync()
    {
        var harness = new Harness();
        var request = new TransferStockRequest
        {
            SourceLocationId = s_location,
            DestinationLocationId = s_location,
            Lines = [Line(1)],
        };

        Result<Guid> result = await harness.UseCase.TransferAsync(request, Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Service.CallCount);
    }

    [Fact]
    public async Task TransferAsync_ValidRequest_CallsServiceOnceAsync()
    {
        var harness = new Harness();
        var request = new TransferStockRequest
        {
            SourceLocationId = s_location,
            DestinationLocationId = s_otherLocation,
            Lines = [Line(2)],
        };

        Result<Guid> result = await harness.UseCase.TransferAsync(request, Key, s_staff, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("TransferStock", harness.Store.LastOperation);
        Assert.Equal(1, harness.Service.CallCount);
    }

    [Theory]
    [InlineData(MovementType.Damage, "RecordDamage")]
    [InlineData(MovementType.Donation, "RecordDonation")]
    public async Task RecordRemovalAsync_DamageOrDonation_UsesMatchingOperationAsync(MovementType type, string operation)
    {
        var harness = new Harness();
        DamageOrDonationRequest request = Removal(type);

        Result<Guid> result = await harness.UseCase.RecordRemovalAsync(request, Key, s_staff, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(operation, harness.Store.LastOperation);
        Assert.Same(request, harness.Service.LastRequest);
    }

    [Fact]
    public async Task RecordRemovalAsync_SaleType_ReturnsValidationAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.RecordRemovalAsync(Removal(MovementType.Sale), Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.Service.CallCount);
    }

    [Fact]
    public void Build_ChangedReason_ProducesDifferentPayload()
    {
        Assert.NotEqual(
            StockCommandPayload.Build(Adjustment(1, "a")),
            StockCommandPayload.Build(Adjustment(1, "b")));
    }

    private static StockLineRequest Line(int quantity) => new() { VariantId = s_variant, Quantity = quantity };

    private static ReceiveStockRequest Receipt(int quantity) =>
        new() { LocationId = s_location, Lines = [Line(quantity)] };

    private static AdjustStockRequest Adjustment(int signedQuantity, string reason) =>
        new() { LocationId = s_location, VariantId = s_variant, SignedQuantity = signedQuantity, Reason = reason };

    private static DamageOrDonationRequest Removal(MovementType type) =>
        new() { MovementType = type, SourceLocationId = s_location, Lines = [Line(1)] };

    internal sealed class Harness
    {
        public Harness()
        {
            UseCase = new StockCommandUseCase(Service, new IdempotencyPipeline(Store));
        }

        public FakeStockCommandService Service { get; } = new();

        public InMemoryIdempotencyStore Store { get; } = new();

        public StockCommandUseCase UseCase { get; }
    }

    internal sealed class FakeStockCommandService : IStockCommandService
    {
        public int CallCount { get; private set; }

        public Guid MovementId { get; } = Guid.NewGuid();

        public Result<Guid>? Outcome { get; set; }

        public object? LastRequest { get; private set; }

        public ActorContext? LastActor { get; private set; }

        public Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            Record(request, actor);

        public Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            Record(request, actor);

        public Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            Record(request, actor);

        public Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            Record(request, actor);

        public Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private Task<Result<Guid>> Record(object request, ActorContext actor)
        {
            CallCount++;
            LastRequest = request;
            LastActor = actor;
            return Task.FromResult(Outcome ?? Result.Success(MovementId));
        }
    }

    internal sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<string, (PayloadHash Hash, ResultRef? Result)> _records = new(StringComparer.Ordinal);

        public int BeginCount { get; private set; }

        public string? LastOperation { get; private set; }

        public Task<IdempotencyOutcome> BeginAsync(
            IdempotencyKey key,
            Caller caller,
            Operation operation,
            PayloadHash payloadHash,
            CancellationToken cancellationToken)
        {
            BeginCount++;
            LastOperation = operation.Name;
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
