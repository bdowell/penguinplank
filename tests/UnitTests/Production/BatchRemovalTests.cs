using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>Tests for canceling and deleting production batches: the rules and the Owner-only use case.</summary>
public sealed class BatchRemovalTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string s_eTag = ETag.Encode([0, 0, 0, 0, 0, 0, 0, 7]);
    private static readonly BatchRemovalFacts s_untouched = new("Planned", false, false, false, false, false);

    [Fact]
    public void ValidateDelete_UntouchedBatch_Succeeds()
    {
        Assert.True(BatchRemovalPolicy.ValidateDelete(s_untouched).IsSuccess);
        Assert.True(BatchRemovalPolicy.CanDelete(s_untouched));
    }

    [Theory]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, false, false, true, false)]
    [InlineData(false, false, false, false, true)]
    public void ValidateDelete_AnyRecordedWork_ReturnsValidation(bool completed, bool history, bool sublots, bool dispositioned, bool children)
    {
        var facts = new BatchRemovalFacts("Planned", completed, history, sublots, dispositioned, children);

        Result result = BatchRemovalPolicy.ValidateDelete(facts);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.False(BatchRemovalPolicy.CanDelete(facts));
    }

    [Fact]
    public void ValidateDelete_CanceledBatch_ReturnsValidation()
    {
        Assert.False(BatchRemovalPolicy.CanDelete(s_untouched with { Status = BatchRemovalPolicy.CanceledBatchStatus }));
    }

    [Fact]
    public void ValidateCancel_BatchWithProgressAndReason_Succeeds()
    {
        var facts = s_untouched with { HasStageHistory = true, HasSublots = true };

        Assert.True(BatchRemovalPolicy.ValidateCancel(facts, "Order canceled").IsSuccess);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateCancel_BlankReason_ReturnsValidation(string? reason)
    {
        Assert.Equal(ErrorCode.Validation, BatchRemovalPolicy.ValidateCancel(s_untouched, reason).Error.Code);
    }

    [Fact]
    public void ValidateCancel_TooLongReason_ReturnsValidation()
    {
        string reason = new('x', BatchRemovalPolicy.MaximumReasonLength + 1);

        Assert.Equal(ErrorCode.Validation, BatchRemovalPolicy.ValidateCancel(s_untouched, reason).Error.Code);
    }

    [Fact]
    public void ValidateCancel_CompletedOrAlreadyCanceled_ReturnsValidation()
    {
        Assert.Equal(ErrorCode.Validation, BatchRemovalPolicy.ValidateCancel(s_untouched with { IsCompleted = true }, "x").Error.Code);
        Assert.Equal(
            ErrorCode.Validation,
            BatchRemovalPolicy.ValidateCancel(s_untouched with { Status = BatchRemovalPolicy.CanceledBatchStatus }, "x").Error.Code);
    }

    [Fact]
    public async Task CancelAsync_Owner_RecordsTrimmedReasonActorAndTimeAsync()
    {
        var harness = new Harness(s_untouched with { HasStageHistory = true });

        Result result = await harness.UseCase.CancelAsync(harness.BatchId, s_eTag, "  Order canceled ", s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        BatchCancellationRecord record = Assert.Single(harness.Store.Cancellations);
        Assert.Equal(new BatchCancellationRecord(harness.BatchId, "Order canceled", s_owner.UserId, s_now), record);
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 7], harness.Store.LastRowVersion);
        Assert.Equal(1, harness.Transactions.Runs);
    }

    [Fact]
    public async Task CancelAsync_Staff_ReturnsForbiddenAndTouchesNothingAsync()
    {
        var harness = new Harness(s_untouched);

        Result result = await harness.UseCase.CancelAsync(harness.BatchId, s_eTag, "Reason", s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(0, harness.Transactions.Runs);
    }

    [Fact]
    public async Task CancelAsync_UnreadableVersion_ReturnsStaleVersionAsync()
    {
        var harness = new Harness(s_untouched);

        Result result = await harness.UseCase.CancelAsync(harness.BatchId, "not-an-etag", "Reason", s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(harness.Store.Cancellations);
    }

    [Fact]
    public async Task DeleteAsync_UntouchedBatch_DeletesItAsync()
    {
        var harness = new Harness(s_untouched);

        Result result = await harness.UseCase.DeleteAsync(harness.BatchId, s_eTag, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal([harness.BatchId], harness.Store.Deletions);
    }

    [Fact]
    public async Task DeleteAsync_BatchWithStageHistory_ReturnsValidationAndDeletesNothingAsync()
    {
        var harness = new Harness(s_untouched with { HasStageHistory = true });

        Result result = await harness.UseCase.DeleteAsync(harness.BatchId, s_eTag, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Contains("Cancel it instead", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(harness.Store.Deletions);
    }

    [Fact]
    public async Task DeleteAsync_UnknownBatch_ReturnsNotFoundAsync()
    {
        var harness = new Harness(facts: null);

        Result result = await harness.UseCase.DeleteAsync(harness.BatchId, s_eTag, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task DeleteAsync_StoreReportsStaleVersion_ReturnsStaleVersionAsync()
    {
        var harness = new Harness(s_untouched);
        harness.Store.WriteResult = Result.Failure(ErrorCode.StaleVersion, "changed");

        Result result = await harness.UseCase.DeleteAsync(harness.BatchId, s_eTag, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
    }

    private sealed class Harness
    {
        public Harness(BatchRemovalFacts? facts)
        {
            Store = new FakeRemovalStore(facts);
            UseCase = new BatchRemovalUseCase(Store, Transactions, new FixedTimeProvider(s_now));
        }

        public Guid BatchId { get; } = Guid.NewGuid();

        public FakeRemovalStore Store { get; }

        public CountingTransactionRunner Transactions { get; } = new();

        public BatchRemovalUseCase UseCase { get; }
    }

    private sealed class FakeRemovalStore : IBatchRemovalStore
    {
        private readonly BatchRemovalFacts? _facts;

        public FakeRemovalStore(BatchRemovalFacts? facts)
        {
            _facts = facts;
        }

        public List<BatchCancellationRecord> Cancellations { get; } = [];

        public List<Guid> Deletions { get; } = [];

        public byte[]? LastRowVersion { get; private set; }

        public Result WriteResult { get; set; } = Result.Success();

        public Task<BatchRemovalFacts?> LockAndReadFactsAsync(Guid batchId, CancellationToken cancellationToken) =>
            Task.FromResult(_facts);

        public Task<Result> CancelAsync(BatchCancellationRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken)
        {
            LastRowVersion = expectedRowVersion;
            if (WriteResult.IsSuccess)
            {
                Cancellations.Add(record);
            }

            return Task.FromResult(WriteResult);
        }

        public Task<Result> DeleteAsync(Guid batchId, byte[] expectedRowVersion, CancellationToken cancellationToken)
        {
            LastRowVersion = expectedRowVersion;
            if (WriteResult.IsSuccess)
            {
                Deletions.Add(batchId);
            }

            return Task.FromResult(WriteResult);
        }
    }

    private sealed class CountingTransactionRunner : ITransactionRunner
    {
        public int Runs { get; private set; }

        public Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken)
        {
            Runs++;
            return work(cancellationToken);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
