using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;

namespace UnitTests.Markets;

/// <summary>Hand-written doubles shared by the pack, check, return-stock and cancel use case tests.</summary>
internal sealed class RecordingStockCommandService : IStockCommandService
{
    public List<TransferStockRequest> Transfers { get; } = [];

    public ErrorCode? TransferFailure { get; set; }

    public Guid MovementId { get; } = Guid.NewGuid();

    public Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        if (TransferFailure is { } code)
        {
            return Task.FromResult(Result.Failure<Guid>(code, "refused"));
        }

        Transfers.Add(request);
        return Task.FromResult(Result.Success(MovementId));
    }

    public Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

/// <summary>Runs the work and records whether a failed result would have rolled the transaction back.</summary>
internal sealed class RollbackRecordingRunner : ITransactionRunner
{
    public int Committed { get; private set; }

    public int RolledBack { get; private set; }

    public async Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        Result<T> result = await work(cancellationToken);
        if (result.IsSuccess)
        {
            Committed++;
        }
        else
        {
            RolledBack++;
        }

        return result;
    }
}

internal sealed class StockTestClock : TimeProvider
{
    private readonly DateTimeOffset _now;

    public StockTestClock(DateTimeOffset now)
    {
        _now = now;
    }

    public override DateTimeOffset GetUtcNow() => _now;
}

internal sealed class StockTestIdempotencyStore : IIdempotencyStore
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

internal sealed class FakePackingStore : IPackingStore
{
    public PackFacts? Facts { get; set; }

    public PackingItemSnapshot? Snapshot { get; set; }

    public ErrorCode? SavePackFailure { get; set; }

    public ErrorCode? SaveCheckFailure { get; set; }

    public int LockCount { get; private set; }

    public List<PackRecord> Packs { get; } = [];

    public List<(PackingCheckRecord Record, byte[] Expected)> Checks { get; } = [];

    public Task<PackFacts?> LockAndReadFactsAsync(Guid itemId, CancellationToken cancellationToken)
    {
        LockCount++;
        return Task.FromResult(Facts);
    }

    public Task<Result> SavePackAsync(PackRecord record, CancellationToken cancellationToken)
    {
        if (SavePackFailure is { } code)
        {
            return Task.FromResult(Result.Failure(code, "save failed"));
        }

        Packs.Add(record);
        return Task.FromResult(Result.Success());
    }

    public Task<PackingItemSnapshot?> GetItemSnapshotAsync(Guid itemId, CancellationToken cancellationToken) =>
        Task.FromResult(Snapshot);

    public Task<Result<byte[]>> SaveCheckAsync(PackingCheckRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken)
    {
        if (SaveCheckFailure is { } code)
        {
            return Task.FromResult(Result.Failure<byte[]>(code, "save failed"));
        }

        Checks.Add((record, expectedRowVersion));
        return Task.FromResult(Result.Success<byte[]>([8, 7, 6, 5, 4, 3, 2, 1]));
    }
}

internal sealed class FakeEventStockStore : IEventStockStore
{
    public EventStockContext? Context { get; set; }

    public List<EventStockLine> Stock { get; } = [];

    public ErrorCode? ReleaseFailure { get; set; }

    public int Released { get; private set; }

    public Task<EventStockContext?> GetContextAsync(Guid eventId, CancellationToken cancellationToken) =>
        Task.FromResult(Context);

    public Task<IReadOnlyList<EventStockLine>> ListStockAsync(Guid eventLocationId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EventStockLine>>([.. Stock]);

    public Task<Result<int>> ReleaseUnfulfilledAllocationsAsync(
        Guid eventId,
        DateTimeOffset releasedAtUtc,
        CancellationToken cancellationToken)
    {
        if (ReleaseFailure is { } code)
        {
            return Task.FromResult(Result.Failure<int>(code, "release failed"));
        }

        Released++;
        return Task.FromResult(Result.Success(1));
    }
}

internal sealed class FakeEventStatusStore : IEventStore
{
    public List<(EventStatusChangeRecord Record, byte[] Expected)> StatusChanges { get; } = [];

    public Task CreateEventAsync(NewEventRecord record, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<EventStatusSnapshot?> GetStatusSnapshotAsync(Guid eventId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<byte[]>> SaveEditAsync(EventEditRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<byte[]>> SaveStatusAsync(EventStatusChangeRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken)
    {
        StatusChanges.Add((record, expectedRowVersion));
        return Task.FromResult(Result.Success<byte[]>([8, 7, 6, 5, 4, 3, 2, 1]));
    }
}
